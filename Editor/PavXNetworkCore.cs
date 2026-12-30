#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;
using LiteNetLib;
using LiteNetLib.Utils;
using System.Collections.Generic;
using System;
using Object = UnityEngine.Object;

[InitializeOnLoad]
// Session state is cleared together in Stop before Play Mode or assembly reload.
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static partial class PavXNetworkCore
{
    static readonly Dictionary<Animator,(GlobalObjectId id, RuntimeAnimatorController previous, double until)> pendingControllers=new();
    static double nextControllerCheck;

    static bool DeferController(Component component, SerializedProperty prop, string value)
    {
        if(component is not Animator animator || prop.propertyPath!="m_Controller")return false;
        pendingControllers.Remove(animator);
        if(!PavXTeam.Enabled || !GlobalObjectId.TryParse(value,out var id) ||
            (int)id.identifierType is not (1 or 3) || GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id))return false;
        // The scene channel can deliver the assignment before TCP finishes importing the asset.
        pendingControllers[animator]=(id,animator.runtimeAnimatorController,EditorApplication.timeSinceStartup+120);
        return true;
    }

    static void RetryControllers(double now)
    {
        if(pendingControllers.Count==0 || now<nextControllerCheck || EditorApplication.isUpdating || EditorApplication.isCompiling)return;
        nextControllerCheck=now+.25;
        foreach(var animator in new List<Animator>(pendingControllers.Keys))
        {
            if(!pendingControllers.TryGetValue(animator,out var pending))continue;
            if(!animator || !PavXContexts.Contains(animator.gameObject) || animator.runtimeAnimatorController!=pending.previous)
            {
                pendingControllers.Remove(animator);
                continue;
            }
            if(GlobalObjectId.GlobalObjectIdentifierToObjectSlow(pending.id) is not RuntimeAnimatorController controller)
            {
                if(now<pending.until)continue;
                pendingControllers.Remove(animator);
                Debug.LogWarning("[PavX] Animator controller unavailable. Check project transfers and exclusions. "+pending.id,animator);
                continue;
            }
            pendingControllers.Remove(animator);
            IsApplyingRemoteChange=IsInternalHierarchyChange=true;
            try
            {
                using var so=new SerializedObject(animator);
                var prop=so.FindProperty("m_Controller");
                if(!PavXGuard.Field(prop))continue;
                prop.objectReferenceValue=controller;
                CommitRemoteField(so,animator);
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
            finally{IsApplyingRemoteChange=IsInternalHierarchyChange=false;}
        }
    }

    static void CommitRemoteField(SerializedObject so,Component comp)
    {
        bool changed=so.ApplyModifiedPropertiesWithoutUndo();
        if(PrefabUtility.IsPartOfPrefabInstance(comp))PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
        EditorUtility.SetDirty(comp);
        if(changed)PavXUndo.Remote(comp);
    }

    public static NetManager Manager;
    private static EventBasedNetListener _listener;
    private static NetPacketProcessor _processor;
    private static NetDataWriter _writer;
    public static bool IsApplyingRemoteChange = false;
    
    public static Dictionary<int, PavXPeerData> Peers = new Dictionary<int, PavXPeerData>();

    public static int MaxPeers = 10;
    public static int SyncIntervalMs {get;private set;} = 15;
    static bool promptOnJoin,approvedTeam,declined;
    public static bool IsInternalHierarchyChange = false;
    private static bool _lastActiveState = true;
    public static bool IsServer = false;
    public static int FollowId = -2;
    static PavXWire wire;
    static double nextCamera,nextSweep;
    static bool stopping;
    internal static bool LocalOnly=>loopback;
    internal static string MigrationPassword=>SessionPassword;
    private static string SessionPassword = "";

    public static UserInfoMessage LocalUser = new UserInfoMessage
        { Nick = "User", R = 1f, G = 1f, B = 1f, IsActive = true };


    public const float LerpSpeed = 0.15f;

    static PavXNetworkCore()
    {
        EditorApplication.quitting += Stop;
        AssemblyReloadEvents.beforeAssemblyReload += SuspendForReload;
        EditorApplication.playModeStateChanged += state => { if(state==PlayModeStateChange.ExitingEditMode)Stop(); };
        EditorApplication.update += EditorUpdate;
        SceneView.duringSceneGui += OnSceneGUI;
        EditorApplication.hierarchyWindowItemByEntityIdOnGUI += OnHierarchyGUI;
        Selection.selectionChanged += PavXSelectionHandler.HandleSelectionChange;
        ObjectChangeEvents.changesPublished += PavXHierarchyManager.Track;
        Undo.postprocessModifications += PavXComponentManager.OnUndoRedoPerformed;
        Undo.undoRedoEvent += PavXUndo.Performed;
        ObjectChangeEvents.changesPublished += PavXSession.Changed;
        ObjectChangeEvents.changesPublished += PavXAssets.AssetChanged;
        
        _writer = new NetDataWriter();
    }

    [InitializeOnLoadMethod]
    private static void Cleanup(){Stop();ResumeAfterReload();}

    public static void StartHost(int port, string password, string nick, Color col, int maxPlayers, int interval, bool localOnly=false)
    {
        if(PavXProject.Active || !Credentials(password,nick))return;
        Stop();
        loopback=localOnly;
        PavXTeam.Begin(PavXTeam.Enabled);
        if(PavXTeam.Ignored(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path))
        {
            PavXLogManager.Log("Choose a non-ignored active scene",NetLogType.Error);
            return;
        }
        PavXRecovery.Begin();
        IsServer = true;
        SessionPassword = password;
        MaxPeers = Mathf.Clamp(maxPlayers,1,32);
        SyncIntervalMs = Mathf.Clamp(interval,localOnly?1:5,100);
        LocalUser = new UserInfoMessage { Nick = nick, R = col.r, G = col.g, B = col.b, IsActive = true };
        Init();
        // Reserve TCP first. An ephemeral UDP port may already be occupied on TCP.
        if(PavXTeam.Enabled)
        {
            if(!PavXAssetTcp.Listen(port,localOnly)){Stop();return;}
            port=PavXAssetTcp.Port;
        }
        if (StartTransport(port,localOnly))
        {
            PavXContexts.StartHost();
            PavXHierarchyManager.RefreshCache();
            PavXSelectionHandler.HandleSelectionChange();
            PavXLogManager.Log($"[SYS] Host started on {Manager.LocalPort}. Max: {MaxPeers}", NetLogType.Success);
        }
        else
        {
            Stop();
            PavXLogManager.Log($"Cannot host on UDP port {port}.",NetLogType.Error);
        }
    }

    public static void Connect(string ip, int port, string password, string nick, Color col)
    {
        if(PavXProject.Active || !Credentials(password,nick))return;

        
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (HasDirtyScenes())
        {
            EditorUtility.DisplayDialog("PavX", "Save changes before connecting.", "OK");
            return;
        }
        
        JoinSavedScene(ip,port,password,nick,col);
    }

    internal static void JoinSavedScene(string ip,int port,string password,string nick,Color col,bool localOnly=false,bool resume=false)
    {
        if((!resume && HasDirtyScenes()) || !Credentials(password,nick))return;
        Stop();
        loopback=localOnly;
        address=ip;
        connectPort=port;
        PavXRecovery.Begin(ip,port,resume);
        IsServer = false;
        SessionPassword = password;
        SyncIntervalMs=15;
        promptOnJoin=!resume && !localOnly && !Application.isBatchMode;
        approvedTeam=!promptOnJoin && PavXTeam.Enabled;
        PavXTeam.Configure(false);
        PavXGuard.GuestsReadOnly=false;

        string safeNick = nick.Length > 30 ? nick.Substring(0, 30) : nick;
        LocalUser = new UserInfoMessage { Nick = safeNick, R = col.r, G = col.g, B = col.b, IsActive = true };
        
        Init();

        if (StartTransport(0,localOnly))
        {
            Dial(ip,port);
        }
        else PavXLogManager.Log("Cannot start the UDP client.",NetLogType.Error);
    }

    static bool ApproveSession(byte[] settings)
    {
        int interval=settings[0],maximum=settings[1],flags=settings[2];
        if(interval<1 || interval>100 || maximum<1 || maximum>32 || (flags!=0 && flags!=15) || settings[3]>1)
            throw new FormatException("Invalid host settings");
        bool team=flags==15,viewers=settings[3]!=0;
        if(promptOnJoin || (team && !approvedTeam))
        {
            string summary=$"{(team?"Collaborative Project":"Scene Only")}   ·   {interval} ms   ·   {maximum} guest slots\n"+
                $"Initial role: {(viewers?"Viewer":"Editor")}\n"+
                (team?PavXTeam.Warning+"\n":"")+
                (team?"Live Asset Editing will auto-save changes to shared files in this project.\n":"")+
                (team?"Allow changes to installed MonoBehaviour fields.\n":"")+
                "Unity will replace your open scenes with the session workspace. Only join a trusted host.";
            if(Application.isBatchMode || !EditorUtility.DisplayDialog("Join PavX session?",summary,"Join","Cancel"))
            {
                declined=true;
                PavXLogManager.Log("Session settings declined. No scene loaded.",NetLogType.Warning);
                return false;
            }
            promptOnJoin=false;
            approvedTeam=team;
        }
        Manager.UpdateTime=SyncIntervalMs=interval;
        MaxPeers=maximum;
        PavXTeam.Begin();
        PavXTeam.Configure(team);
        PavXGuard.GuestsReadOnly=viewers;
        return true;
    }

    static bool StartTransport(int port,bool localOnly)
    {
        if (!localOnly) return Manager.Start(port);
        Manager.ReuseAddress=false;
        return Manager.Start(System.Net.IPAddress.Loopback,System.Net.IPAddress.IPv6Loopback,port);
    }

    static bool Credentials(string password,string nick)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length<12 || string.IsNullOrWhiteSpace(nick) ||
            nick.Length>30 || PrefabStageUtility.GetCurrentPrefabStage()!=null || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            PavXLogManager.Log("Use Edit Mode outside Prefab Mode, a nickname (1-30) and a session secret of 12+ characters.",NetLogType.Error);
            return false;
        }
        return true;
    }

    public static void Dial(string ip,int port)
    {
        Manager.Connect(ip,port,"PavX-21");
        PavXLogManager.Log($"[SYS] Connecting to {ip}:{port}...");
    }

    public static void Stop()
    {
        stopping=true;
        PavXMigration.Reset();
        declined=false;
        PavXLocalTest.EndSession();
        PavXLivePreview.Clear();
        PavXPresence.Reset();
        PavXVoice.Reset();
        PavXUndo.Clear();
        PavXChat.Reset();
        PavXContexts.Reset();
        PavXRecovery.Stop();
        pendingControllers.Clear();
        nextControllerCheck=0;
        PavXAssets.ClearLive();
        PavXSnapshotTcp.Reset();
        PavXAssetTcp.Reset();
        PavXTeam.Stop();
        PavXEnvironment.Reset();
        PavXSceneDelta.Clear();
        PavXCollab.Clear();
        PavXHealth.Reset(); PavXGuard.Reset(); rejectionLogs.Clear();
        SessionPassword="";
        wire=null;
        if (Manager != null && Manager.IsRunning)
        {
            Manager.Stop();
            PavXLogManager.Log("[SYS] Network manager stopped.", NetLogType.Warning);
        }

        Manager = null;
        _listener = null;
        _processor = null;
        _lastActiveState = true;
        IsApplyingRemoteChange = IsInternalHierarchyChange = false;
        nextSweep = nextCamera = 0;
        IsServer = false;
        FollowId = -2;

        foreach (var peer in Peers.Values)
        {
            peer.DestroyAvatar();
        }

        Peers.Clear();

        PavXSelectionHandler.Clear();
        PavXSession.Reset();
        PavXAvatarManager.ActivePings.Clear();
        PavXHierarchyManager.Clear();
        if(!PavXMigration.Promoting)GlobalIdManager.Reset();
    }

    public static void KickPeer(int id)
    {
        if (Manager == null || !IsServer) return;

        var peer = Manager.GetPeerById(id);
        if (peer != null)
        {
            string nick = Peers.TryGetValue(id, out var data) ? data.Info.Nick : id.ToString();
            PavXLogManager.Log($"[SYS] Kicking peer: {nick}", NetLogType.Warning);
            Manager.DisconnectPeer(peer,new byte[]{1});
        }
    }

    private static bool HasDirtyScenes()
    {
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) return true;
        return false;
    }

    public static bool Ready => Manager != null && Manager.IsRunning && (IsServer || (Peers.Count > 0 && PavXSession.Loaded));

    private static void Relay<T>(T msg, NetPeer source) where T : class, INetSerializable, new()
    {
        var scene=PavXContexts.SceneFor(PavXContexts.ContextOf(msg));
        if(scene.IsValid() && scene.isLoaded)
        {
            PavXContexts.Modified(scene);
            if(!scene.isDirty)EditorSceneManager.MarkSceneDirty(scene);
        }
        if (!IsServer) return;
        PavXGuard.Commit(source.Id,msg);
        foreach (var id in Peers.Keys)
        {
            if (id == source.Id) continue;
            var target = Manager.GetPeerById(id) as NetPeer;
            if (target != null) SendToPeer(target, msg);
        }
    }

    internal static string SnapshotSecret(NetPeer peer,string token)=>wire.SnapshotSecret(peer,token);
    internal static void Receive(NetPeer peer,NetDataReader reader)
    {
        if(!Peers.ContainsKey(peer.Id) || PavXSnapshotTcp.Defer(peer,reader))return;
        long revision=reader.GetLong();
        if(revision<0) throw new FormatException("Invalid revision");
        PavXGuard.Received=revision;
        if(!IsServer) PavXGuard.Revision=Math.Max(PavXGuard.Revision,revision);
        string context=reader.GetString();
        if(!PavXContexts.CanReceive(peer,context))return;
        PavXContexts.Receiving=context;
        try {_processor.ReadPacket(reader,peer);}
        finally {PavXContexts.Receiving=null;}
        if(reader.AvailableBytes!=0)throw new FormatException("Unexpected trailing data");
    }

    static readonly Dictionary<(int,string,System.Type),double> rejectionLogs = new Dictionary<(int,string,System.Type),double>();
    static bool AcceptEdit<T>(NetPeer peer,T msg) where T:class,INetSerializable,new()
    {
        if(IsServer && PavXContexts.ForwardDetached(peer,msg))return false;
        if(!PavXContexts.ValidEdit(msg))return false;
        var reason = PavXGuard.Rejection(peer.Id,msg,out bool valid);
        if(reason==null){if(!IsServer)PavXRecovery.Progress();return true;}
        var key = (peer.Id,reason,msg.GetType());
        double now = EditorApplication.timeSinceStartup;
        if(!rejectionLogs.TryGetValue(key,out var last) || now-last>=2)
        {
            rejectionLogs[key]=now;
            string source = IsServer ? $"peer {peer.Id}" : "host";
            string id = Guid.TryParseExact(PavXGuard.Key(msg),"D",out var guid) ? guid.ToString() : "invalid";
            PavXLogManager.Log($"[EDIT] {msg.GetType().Name} from {source} rejected: {reason} (object {id})",NetLogType.Warning);
        }
        if(IsServer && valid)
        {
            PavXSession.Publish();
            if(msg is ObjectDestroyMessage || msg is ObjectSpawnMessage)Resync(peer);
            else PavXSession.Correct(peer,msg);
        }
        return false;
    }

    private static void Init()
    {
        if (Manager != null && Manager.IsRunning) return;
        stopping=false;
        _listener = new EventBasedNetListener();
        Manager = new NetManager(_listener)
        {
            IPv6Enabled = false,
            ChannelsCount = 3,
            UpdateTime = SyncIntervalMs,
            ReuseAddress = true
        };
        _processor = new NetPacketProcessor(96000);

        _processor.RegisterNestedType(() => new CameraMessage());
        _processor.RegisterNestedType(() => new SelectionMessage());
        _processor.RegisterNestedType(() => new UserInfoMessage());
        _processor.RegisterNestedType(() => new TeleportMessage());
        _processor.RegisterNestedType(() => new PingMessage());
        _processor.RegisterNestedType(() => new HierarchyMoveObjectMessage());
        _processor.RegisterNestedType(() => new ObjectDestroyMessage());
        _processor.RegisterNestedType(() => new ObjectStateMessage());
        _processor.RegisterNestedType(() => new ObjectSpawnMessage());
        _processor.RegisterNestedType(() => new ComponentUpdateMessage());
        _processor.RegisterNestedType(() => new ComponentActionMessage());
        
        _listener.ConnectionRequestEvent += request =>
        {
            if(!IsServer || PavXMigration.Pending || Manager.ConnectedPeersCount>=MaxPeers) {request.Reject();return;}
            request.AcceptIfKey("PavX-21");
        };
        wire=new PavXWire(IsServer,SessionPassword,peer =>
        {
            if(IsServer)PavXMigration.RosterChanged(peer.Id);
            if(PavXTeam.Enabled)PavXAssetTcp.Register(peer,IsServer,wire);
            if(PavXTeam.Enabled)PavXTeam.Start(peer,IsServer,Finish);
            else Finish();
            void Finish(string preferred="")
            {
                if(!IsServer)
                {
                    if(!PavXRecovery.StartIncoming())
                    {
                        Manager.DisconnectPeer(peer);
                        PavXLogManager.Log("Cannot safely open incoming scene",NetLogType.Error);
                        return;
                    }
                    GlobalIdManager.Reset();
                    PavXHierarchyManager.Clear();
                    PavXSession.Reset();
                    PavXHealth.Reset(); PavXGuard.Reset(); rejectionLogs.Clear();
                }
                Peers[peer.Id]=new PavXPeerData(peer.Id,new UserInfoMessage{Nick="Connecting..."});
                if(IsServer || !PavXTeam.Enabled)SendToPeer(peer,LocalUser);
                if(!IsServer)return;
                if(PavXGuard.GuestsReadOnly && !PavXGuard.ReadOnly.Contains(peer.Id))
                    SendToPeer(peer,new PavXContextMessage{Op="role",Actor=0});
                _writer.Reset();
                SyncSceneToPeer(peer,PavXTeam.Enabled,preferred);
                PavXChat.History(peer);
                PavXSession.Publish();
            }
        },Receive,new byte[]{(byte)SyncIntervalMs,(byte)MaxPeers,
            (byte)(PavXTeam.Enabled?15:0),(byte)(PavXGuard.GuestsReadOnly?1:0)},ApproveSession);
        wire.ResumeTicket=PavXMigration.Ticket;
        wire.Accepted=(peer,token)=>{
            if(!PavXMigration.EditorTicket(token) && PavXGuard.GuestsReadOnly)PavXGuard.ReadOnly.Add(peer.Id);
        };
        _listener.PeerConnectedEvent += peer=>wire.Open(peer,EditorApplication.timeSinceStartup);
        _processor.SubscribeReusable<PavXChat.Line,NetPeer>(PavXChat.Receive);
        _processor.SubscribeReusable<PavXContextMessage,NetPeer>(PavXContexts.Receive);
        _processor.SubscribeNetSerializable<PavXTerrainPacket,NetPeer>(PavXTerrain.Receive);
        _processor.SubscribeReusable<PavXPrefab,NetPeer>((msg,peer)=>PavXPrefabs.Receive(msg,peer));

        _listener.PeerDisconnectedEvent += (peer, info) =>
        {
            if(stopping)return;
            if(IsServer)PavXLivePreview.Left(peer.Id);else PavXLivePreview.Clear();
            PavXPresence.Disconnected(peer.Id);
            PavXVoice.Close(peer.Id);
            PavXChat.Close(peer.Id);
            wire.Close(peer);
            PavXContexts.Close(peer.Id);
            PavXSnapshotTcp.Close(peer);
            PavXAssetTcp.Close(peer);
            PavXTerrain.Close(peer);
            PavXGuard.Disconnect(peer.Id);
            PavXCollab.Close(peer.Id);
            PavXTeam.Close(peer);
            PavXSceneDelta.Close(peer);
            PavXHealth.Close(peer.Id);
            if(IsServer)PavXMigration.Departed(peer.Id,info.Reason==DisconnectReason.Timeout || info.Reason==DisconnectReason.PeerNotFound || info.Reason==DisconnectReason.HostUnreachable);
            else
            {
                bool closed=info.Reason==DisconnectReason.RemoteConnectionClose;
                if(!PavXMigration.Lost(!closed))
                    PavXRecovery.Lost(closed && info.AdditionalData!=null && info.AdditionalData.AvailableBytes>0);
            }
            if (Peers.TryGetValue(peer.Id, out var data))
            {
                data.DestroyAvatar();
                Peers.Remove(peer.Id);
                PavXSelectionHandler.UpdateRemoteSelection(peer.Id,Array.Empty<string>());
                if (IsServer) PavXSession.Select(peer.Id,Array.Empty<string>());
                else { PavXSelectionHandler.Clear(); PavXSession.Reset(); }
            }

            if (FollowId == peer.Id) FollowId = -2;
            EditorApplication.RepaintHierarchyWindow();
        };

        _processor.SubscribeReusable<PavXStructure,NetPeer>((msg,peer) =>
        {
            if (IsServer) return;
            var target = GlobalIdManager.GetObject(msg.Id);
            if (!target || msg.Types == null) return;
            IsApplyingRemoteChange = true;
            try
            {
                PavXSession.Trim(target,msg.Types);
                PavXSession.Remember(target);
            }
            finally { IsApplyingRemoteChange = false; }
        });

        _processor.SubscribeReusable<PavXHealthMessage,NetPeer>(PavXHealth.Receive);
        _processor.SubscribeReusable<PavXLoaded,NetPeer>((msg,peer) =>
        {
            if (IsServer || PavXSession.Loaded) return;
            if(!PavXRecovery.Complete(msg.Count)) throw new InvalidOperationException($"Snapshot failed: expected {msg.Count} objects, registered {PavXHierarchyManager.Count}");
            PavXSession.Loaded = true;
            PavXMigration.Joined();
            PavXLogManager.Log($"[SYNC] Host snapshot received ({msg.Count} objects)", NetLogType.Success);
        });

        _processor.SubscribeReusable<UserInfoMessage, NetPeer>((msg, peer) =>
        {
            if (!Peers.TryGetValue(peer.Id, out var peerData)) return;

            if (!string.IsNullOrEmpty(msg.Nick) && msg.Nick.Length > 30)
            {
                msg.Nick = msg.Nick.Substring(0, 30);
            }

            if(string.IsNullOrWhiteSpace(msg.Nick)||!PavXGuard.Finite(msg.R,msg.G,msg.B))return;
            if(PavXTeam.Enabled && !IsServer && peerData.Info.Nick=="Connecting...")SendToPeer(peer,LocalUser);
            peerData.Info = new UserInfoMessage { Nick = msg.Nick, R = msg.R, G = msg.G, B = msg.B, IsActive = msg.IsActive };
            PavXPresence.Connected(peer.Id,msg.Nick);
            EditorApplication.RepaintHierarchyWindow();
        });

        _processor.SubscribeReusable<CameraMessage, NetPeer>((msg, peer) =>
        {
            if (Peers.TryGetValue(peer.Id, out var data))
            {
                if(!PavXGuard.Finite(msg.PX,msg.PY,msg.PZ,msg.RX,msg.RY,msg.RZ,msg.RW))return;
                var copy = new CameraMessage { PX = msg.PX, PY = msg.PY, PZ = msg.PZ, RX = msg.RX, RY = msg.RY, RZ = msg.RZ, RW = msg.RW };
                if(PavXContexts.SameView(peer.Id))PavXAvatarManager.UpdateAvatar(peer.Id, copy);
            }
        });

        _processor.SubscribeReusable<SelectionMessage, NetPeer>((msg, peer) =>
        {
            if (!Peers.TryGetValue(peer.Id, out var data)) return;

            if(msg.GlobalIds==null||msg.GlobalIds.Length>4096||PavXGuard.ReadOnly.Contains(peer.Id))return;
            if (IsServer) PavXSession.Select(peer.Id, msg.GlobalIds);
            else PavXSelectionHandler.FromHost(msg);

            var currentLocalObjects = Selection.objects;
            var nextLocalSelection = new List<UnityEngine.Object>();
            bool changed = false;

            foreach (var obj in currentLocalObjects)
            {
                if (obj is GameObject go && PavXSelectionHandler.IsObjectLocked(go.GetEntityId(), out _))
                {
                    changed = true;
                    continue;
                }
                nextLocalSelection.Add(obj);
            }
            if (changed)
            {
                IsInternalHierarchyChange = true;
                Selection.objects = nextLocalSelection.ToArray();
                IsInternalHierarchyChange = false;
            }
            EditorApplication.RepaintHierarchyWindow();
        });
        _processor.SubscribeReusable<PingMessage, NetPeer>((msg, peer) =>
        {
            if(!PavXContexts.SameView(peer.Id)||!PavXGuard.Finite(msg.X,msg.Y,msg.Z)||PavXAvatarManager.ActivePings.Count>128)return;
            PavXAvatarManager.ActivePings.Add(new PavXPingData
            {
                position = new Vector3(msg.X, msg.Y, msg.Z), peerId = peer.Id,
                endTime = (float)EditorApplication.timeSinceStartup + 5f
            });
        });

        _processor.SubscribeReusable<TeleportMessage, NetPeer>((msg, peer) =>
        {
            if (IsServer || !PavXGuard.Finite(msg.X,msg.Y,msg.Z))
            {
                PavXLogManager.Log($"[WARN] Client {peer.Id} tried to send Teleport command! Blocked.",
                    NetLogType.Warning);
                return;
            }

            if (SceneView.lastActiveSceneView != null)
            {
                SceneView.lastActiveSceneView.pivot = new Vector3(msg.X, msg.Y, msg.Z);
                SceneView.lastActiveSceneView.Repaint();
            }
        });

        _processor.SubscribeReusable<HierarchyMoveObjectMessage, NetPeer>((msg, peer) =>
        {
            if(!AcceptEdit(peer,msg))return;
            if (string.IsNullOrEmpty(msg.ObjId)) return;

            GameObject obj = GlobalIdManager.GetObject(msg.ObjId);
            if (obj == null) return;

            IsInternalHierarchyChange = true;
            try
            {
                Transform targetParent = null;
                if (!string.IsNullOrEmpty(msg.ParentId))
                {
                    GameObject pObj = GlobalIdManager.GetObject(msg.ParentId);
                    if (pObj != null) targetParent = pObj.transform;
                }

                if (obj.transform.parent != targetParent)
                {
                    obj.transform.SetParent(targetParent, true);
                }

                PavXContexts.Place(obj,msg.Context);
                obj.transform.SetSiblingIndex(msg.SiblingIndex);
                PavXHierarchyManager.UpdatePosition(obj,msg.ObjId);
                PavXUndo.Remote(obj.transform);
            }
            finally
            {
                IsInternalHierarchyChange = false;
                EditorApplication.RepaintHierarchyWindow();
            }
            Relay(msg, peer);
        });

        _processor.SubscribeReusable<ObjectDestroyMessage, NetPeer>((msg, peer) =>
        {
            if(!AcceptEdit(peer,msg))return;
            if (string.IsNullOrEmpty(msg.GlobalId)) return;

            IsInternalHierarchyChange = true;
            try
            {
                PavXHierarchyManager.RemoveObject(msg.GlobalId);
                PavXSession.Forget(msg.GlobalId); 
            }
            finally
            {
                IsInternalHierarchyChange = false;
                EditorApplication.RepaintHierarchyWindow();
            }
            Relay(msg, peer);
        });

        _processor.SubscribeReusable<TransformMessage, NetPeer>((msg, peer) =>
        {
            if(!AcceptEdit(peer,msg))return;
            GameObject go = GlobalIdManager.GetObject(msg.Id);
            if (go == null) return;

            

            var previousPosition=go.transform.position;
            var previousRotation=go.transform.rotation;
            var previousScale=go.transform.localScale;
            if(!PavXEnvironment.ApplyRect(go,msg.Layout))
                go.transform.position = new Vector3(msg.PX, msg.PY, msg.PZ);
            go.transform.rotation = new Quaternion(msg.RX, msg.RY, msg.RZ, msg.RW);
            go.transform.localScale = new Vector3(msg.SX, msg.SY, msg.SZ);
            if(!string.IsNullOrEmpty(msg.Layout) || !previousPosition.Equals(go.transform.position) ||
               !previousRotation.Equals(go.transform.rotation) || !previousScale.Equals(go.transform.localScale))
                PavXUndo.Remote(go.transform);
            Relay(msg, peer);
        });

        _processor.SubscribeReusable<ObjectStateMessage, NetPeer>((msg, peer) =>
            {
            if(!AcceptEdit(peer,msg))return;
                GameObject go = GlobalIdManager.GetObject(msg.Id);
                if (go == null) return;

                IsApplyingRemoteChange = true;
                IsInternalHierarchyChange = true;
                try
                {
                    bool changed=go.name!=msg.Name || go.tag!=msg.Tag || go.layer!=msg.Layer ||
                        go.activeSelf!=msg.IsActive || (int)GameObjectUtility.GetStaticEditorFlags(go)!=msg.StaticFlags;
                    go.name = msg.Name;
                    PavXGuard.ApplyTag(go,msg);
                    go.layer = msg.Layer;
                    if (go.activeSelf != msg.IsActive) go.SetActive(msg.IsActive);
                    GameObjectUtility.SetStaticEditorFlags(go, (StaticEditorFlags)msg.StaticFlags);
                    if(changed)PavXUndo.Remote(go);
                }
                catch { return; }
                finally
                {
                    IsInternalHierarchyChange = false;
                    IsApplyingRemoteChange = false;
                    EditorApplication.RepaintHierarchyWindow();
                }
                Relay(msg, peer);
        });
        

        _processor.SubscribeReusable<ObjectSpawnMessage, NetPeer>((msg, peer) =>
        {
            if(!AcceptEdit(peer,msg))return;
            IsInternalHierarchyChange = true;
            try
            {
                if (string.IsNullOrEmpty(msg.GlobalId) || GlobalIdManager.GetObject(msg.GlobalId)) return;
                var spawned = PavXHierarchyManager.ResolveSpawn(msg);
                PavXContexts.Place(spawned,msg.Context);
                spawned.transform.position = new Vector3(msg.PX, msg.PY, msg.PZ);
                spawned.transform.rotation = new Quaternion(msg.RX, msg.RY, msg.RZ, msg.RW);

                GlobalIdManager.RegisterCustomId(msg.GlobalId, spawned, msg.OwnerNick);
    
                if (!string.IsNullOrEmpty(msg.ParentId))
                {
                    GameObject parentObj = GlobalIdManager.GetObject(msg.ParentId);
                    if (parentObj != null) spawned.transform.SetParent(parentObj.transform, true);
                }

                spawned.transform.SetSiblingIndex(msg.SiblingIndex);
                
                PavXHierarchyManager.RegisterObject(msg.GlobalId, spawned, msg.ParentId, msg.SiblingIndex);
                PavXSession.Remember(spawned);
                PavXUndo.Protect(spawned);
            }
            finally
            {
                IsInternalHierarchyChange = false;
                EditorApplication.RepaintHierarchyWindow();
            }
            Relay(msg, peer);
        });
        
        _processor.SubscribeNetSerializable<ComponentUpdateMessage, NetPeer>((msg, peer) =>
        {
            if(!AcceptEdit(peer,msg))return;
            GameObject go = GlobalIdManager.GetObject(msg.ObjectId);
            if (go == null) return;

            var type = PavXGuard.Resolve(msg.ComponentType);
            if (type == null || msg.PropertyPath == "m_Script") return;
            var matches = go.GetComponents(type);
            if (msg.Slot < 0 || msg.Slot >= matches.Length) return;
            Component comp = matches[msg.Slot];
            if (comp == null) return;
            
            IsApplyingRemoteChange = true; 
            IsInternalHierarchyChange = true;
            try
            {
                using var so = new SerializedObject(comp);
                SerializedProperty prop = so.FindProperty(msg.PropertyPath);
                if(!PavXGuard.Field(prop))return;
                if(!DeferController(comp,prop,msg.Value))
                {
                    PavXPropertyMapper.Apply(prop, msg.Value);
                    CommitRemoteField(so,comp);
                }
            }
            catch (Exception e) { PavXLogManager.Log($"[FIELD] {msg.PropertyPath} skipped. {e.Message}",NetLogType.Warning); return; }
            finally
            {
                IsInternalHierarchyChange = false;
                IsApplyingRemoteChange = false;
            }
            Relay(msg, peer);
        });

        _processor.SubscribeReusable<ComponentActionMessage, NetPeer>((msg, peer) =>
        {
            if(!AcceptEdit(peer,msg))return;
            GameObject go = GlobalIdManager.GetObject(msg.ObjectId);
            if (go == null) return;

            var type = PavXGuard.Resolve(msg.ComponentType);
            if (type == null || msg.Slot < 0) return;
            var matches = go.GetComponents(type);
            if (msg.Slot > matches.Length) return;

            IsApplyingRemoteChange = true; 
            IsInternalHierarchyChange = true;
            try
            {
                if (msg.Action == ComponentActionMessage.ComponentAction.Add)
                {
                    if (matches.Length == msg.Slot){go.AddComponent(type);PavXUndo.Protect(go);}
                }
                else
                {
                    Component comp = msg.Slot < matches.Length ? matches[msg.Slot] : null;
                    if (msg.Action != ComponentActionMessage.ComponentAction.Remove || !comp) return;
                    PavXUndo.Protect(go);
                    Object.DestroyImmediate(comp);
                    if (comp) return;
                }
            }
            finally
            {
                IsInternalHierarchyChange = false;
                IsApplyingRemoteChange = false; 
            }
            PavXSession.Remember(go);
            Relay(msg, peer);
        });
        
        _listener.NetworkReceiveEvent +=
            (peer, reader, channel, deliveryMethod) =>
            {
                try { wire.Read(peer,reader,EditorApplication.timeSinceStartup,channel); }
                catch(Exception e)
                {
                    PavXLogManager.Log("Session rejected: "+e.Message,NetLogType.Error);
                    Debug.LogWarning("[PavX] "+e);
                    peer.Disconnect();
                }
                finally { reader.Recycle(); }
            };
    }

    private static void SyncSceneToPeer(NetPeer peer,bool initial=false,string preferred="")
    {
        var opened=PavXContexts.Describe(peer,initial,preferred,out var deferred);
        GameObject[] all = deferred ? Array.Empty<GameObject>() : PavXHierarchyManager.SceneObjects();
        if(PavXTeam.Enabled)all=Array.FindAll(all,go=>PavXContexts.Subscribed(peer,PavXContexts.Id(go)));
        int expected=all.Length;
        if(opened.Count>0)all=System.Array.FindAll(all,go=>!opened.Contains(go.scene));
        PavXHierarchyManager.Order(all);
        var snapshot = new List<GameObject>();
        foreach (GameObject go in all)
        {
            if (go == null || go.name.StartsWith(PavXTags.RemoteCameraPrefix) || go.hideFlags != HideFlags.None || !go.scene.IsValid())
                continue;

            string id = GlobalIdManager.GetId(go, LocalUser.Nick);
            Transform t = go.transform;
            string path = PavXHierarchyManager.PrefabKey(go);

            ObjectSpawnMessage spawnMsg = new ObjectSpawnMessage
            {
                Context=PavXContexts.Id(go),
                GlobalId = id,
                AssetPath = path,
                ParentId = t.parent ? GlobalIdManager.GetId(t.parent.gameObject, LocalUser.Nick) : string.Empty,
                SiblingIndex = t.GetSiblingIndex(),
                OwnerNick = LocalUser.Nick,
                PX = t.position.x, PY = t.position.y, PZ = t.position.z,
                RX = t.rotation.x, RY = t.rotation.y, RZ = t.rotation.z, RW = t.rotation.w
            };

            SendToPeer(peer,spawnMsg);

            ObjectStateMessage stateMsg = new ObjectStateMessage
            {
                Id = id,
                Name = go.name,
                Tag = go.tag,
                Layer = go.layer,
                IsActive = go.activeSelf,
                StaticFlags = (int)GameObjectUtility.GetStaticEditorFlags(go)
            };

            SendToPeer(peer,stateMsg);

            SendToPeer(peer, new TransformMessage {
                Id = id, PX = t.position.x, PY = t.position.y, PZ = t.position.z,
                RX = t.rotation.x, RY = t.rotation.y, RZ = t.rotation.z, RW = t.rotation.w,
                SX = t.localScale.x, SY = t.localScale.y, SZ = t.localScale.z
            });
            // Resolve references only after all objects and component slots exist.
            PavXComponentManager.SyncAllComponents(go, peer, true);
            PavXSession.SendStructure(go,peer);
            snapshot.Add(go);
        }
        foreach (var item in snapshot)
        {
            if (item) PavXComponentManager.SyncAllComponents(item, peer, false, true);
        }
        PavXEnvironment.Describe(peer);
        PavXCollab.Describe(peer);
        PavXAssets.DescribeLive(peer);
        if(!deferred)PavXTerrain.Snapshot(peer);
        if(!deferred)SendToPeer(peer, new PavXLoaded { Count = expected });
    }

    private static void OnHierarchyChanged()
    {
        if (!Ready || IsInternalHierarchyChange) return;

        PavXHierarchyManager.Schedule();
    }
    
    private static void OnHierarchyGUI(EntityId entityId, Rect selectionRect)
    {
        if (!Ready) return;

        if (PavXSelectionHandler.IsObjectLocked(entityId, out _))
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && selectionRect.Contains(e.mousePosition))
            {
                e.Use();
            }
        }

        PavXSelectionHandler.DrawHierarchyIcons(entityId, selectionRect);
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        if (!Ready) return;

        PavXChat.Draw();
        Event e = Event.current;

        if (e.type == EventType.MouseDrag && e.button == 0)
        {
            foreach (GameObject go in Selection.gameObjects)
            {
                if (!PavXContexts.Contains(go) || go.TryGetComponent<Terrain>(out _)) continue;

                EntityId instId = go.GetEntityId();
                if (PavXSelectionHandler.IsObjectLocked(instId, out _)) continue;

                var t = go.transform;
                string id = GlobalIdManager.GetId(go, LocalUser.Nick);

                SendMessage(new TransformMessage
                {
                    Id = id,
                    PX = t.position.x, PY = t.position.y, PZ = t.position.z,
                    RX = t.rotation.x, RY = t.rotation.y, RZ = t.rotation.z, RW = t.rotation.w,
                    SX = t.localScale.x, SY = t.localScale.y, SZ = t.localScale.z
                });
            }
        }

        if (e.type == EventType.MouseDown && e.button == 2 && e.control)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (Physics.Raycast(ray, out RaycastHit hit))
            {
                SendMessage(new PingMessage { X = hit.point.x, Y = hit.point.y, Z = hit.point.z, PeerId = -1 });
                PavXAvatarManager.ActivePings.Add(new PavXPingData
                    { position = hit.point, peerId = -1, endTime = (float)EditorApplication.timeSinceStartup + 5f });
                e.Use();
            }
        }

        PavXSharedGizmos.Capture(sceneView);
        PavXSelectionHandler.DrawSceneLocks(sceneView.camera);
        if(PrefabStageUtility.GetCurrentPrefabStage()==null)PavXTerrain.Draw();
        if(PavXPresence.Hidden)return;
        foreach (PavXPingData ping in PavXAvatarManager.ActivePings)
        {
            if(ping.peerId>=0 && PavXPresence.DirectHidden(ping.peerId))continue;
            Color c = Color.white;
            string n = LocalUser.Nick;
            if (ping.peerId != -1 && Peers.TryGetValue(ping.peerId, out var data))
            {
                c = new Color(data.Info.R, data.Info.G, data.Info.B);
                n = data.Info.Nick;
            }

            Handles.color = c;
            Handles.SphereHandleCap(0, ping.position, Quaternion.identity, 0.3f, EventType.Repaint);
            GUIStyle s = new GUIStyle { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            s.normal.textColor = c;
            Handles.Label(ping.position + Vector3.up * 0.5f, $"PING: {n}", s);
        }

        foreach (PavXPeerData data in Peers.Values)
        {
            if (data.Avatar == null || PavXPresence.DirectHidden(data.PeerId)) continue;
            var ui = data.Info;
            Color c = new Color(ui.R, ui.G, ui.B, ui.IsActive ? 0.15f : 0.05f);
            Handles.color = c;
            Handles.ArrowHandleCap(0, data.Avatar.transform.position, data.Avatar.transform.rotation, 0.25f,
                EventType.Repaint);
            GUIStyle nameStyle = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            nameStyle.normal.textColor = new Color(ui.R, ui.G, ui.B);
            Handles.Label(data.Avatar.transform.position + Vector3.up * 0.2f, ui.Nick.ToUpper(), nameStyle);
        }

    }

    internal static void SendTeleport(int peerId)
    {
        if (SceneView.lastActiveSceneView == null) return;
        var peer = Manager.GetPeerById(peerId) as NetPeer;
        if (peer == null) return;
        var pos = SceneView.lastActiveSceneView.camera.transform.position;
        var msg = new TeleportMessage { X = pos.x, Y = pos.y, Z = pos.z };
        SendToPeer(peer,msg);
    }

    private static void EditorUpdate()
    {
        if (Manager == null || !Manager.IsRunning) return;
        if(Ready){PavXVoice.Tick();PavXContexts.Tick();}
        if(Manager==null)return;
        Manager.PollEvents();
        if(declined){Stop();return;}
        double now=EditorApplication.timeSinceStartup;
        if(wire==null || PavXMigration.Tick(now))return;
        if(now>nextSweep){wire.Expire(now);nextSweep=now+1;}
        PavXRecovery.Tick(now);
        PavXAssetTcp.Poll(now);
        PavXSnapshotTcp.Poll();
        PavXTeam.Tick();
        if(Ready)PavXLivePreview.Tick(now);
        if(Ready)RetryControllers(now);
        if(Ready)PavXCollab.Tick(now);
        if(Ready)PavXAssets.TickLive(now);
        if(Ready && Peers.Count>0)PavXEnvironment.Tick(now);
        if(Ready && Peers.Count>0) PavXTerrain.Tick(now);
        if (!Ready) return;

        if(Peers.Count==0)return;
        if(!PavXLocalTest.LocalSession)
        {
            if(now<nextCamera)return;
            nextCamera=now+Math.Max(0.033,SyncIntervalMs/1000.0);
        }
        SceneView.RepaintAll();

        if (Selection.objects.Length > 0)
        {
            List<UnityEngine.Object> newSelection = new List<UnityEngine.Object>();
            bool changed = false;

            foreach (var obj in Selection.objects)
            {
                if (obj is GameObject go)
                {
                    if (PavXSelectionHandler.IsObjectLocked(go.GetEntityId(), out _))
                    {
                        changed = true;
                        continue;
                    }
                }

                newSelection.Add(obj);
            }

            if (changed)
            {
                Selection.objects = newSelection.ToArray();
                EditorApplication.RepaintHierarchyWindow();
            }
        }

        PavXAvatarManager.InterpolateAvatars();
        PavXAvatarManager.ClearPings();

        bool currentActive = UnityEditorInternal.InternalEditorUtility.isApplicationActive;
        if (currentActive != _lastActiveState)
        {
            _lastActiveState = currentActive;
            LocalUser.IsActive = currentActive;
            SendMessage(LocalUser);
        }

        if (SceneView.lastActiveSceneView != null)
        {
            if (FollowId >= 0 && PavXContexts.SameView(FollowId) && Peers.TryGetValue(FollowId, out var peerData) && peerData.LastCamera != null)
            {
                var data = peerData.LastCamera;
                var sv = SceneView.lastActiveSceneView;

                Quaternion targetRot = new Quaternion(data.RX, data.RY, data.RZ, data.RW);

                sv.rotation = targetRot;
                Vector3 camPos = new Vector3(data.PX, data.PY, data.PZ);
                sv.pivot = camPos + (targetRot * Vector3.forward * sv.cameraDistance);
                sv.Repaint();
            }

            var cam = SceneView.lastActiveSceneView.camera.transform;
            
            SendMessage(new CameraMessage
            {
                PX = cam.position.x, PY = cam.position.y, PZ = cam.position.z,
                RX = cam.rotation.x, RY = cam.rotation.y, RZ = cam.rotation.z, RW = cam.rotation.w
            });
        }

        PavXAvatarManager.ActivePings.RemoveAll(x => (float)EditorApplication.timeSinceStartup > x.endTime);
    }

    public static void SendMessage<T>(T msg) where T : class, INetSerializable, new() {
        if (!Ready || !PavXContexts.CanEdit(msg)) return;
        if (IsServer && msg is SelectionMessage selection)
        {
            PavXSession.Select(-1,selection.GlobalIds);
            return;
        }
        if (!PavXSession.AllowMessage(-1,msg)) return;
        if (msg is ObjectDestroyMessage deleted) PavXSession.Forget(deleted.GlobalId);
        if(PavXGuard.Key(msg)!=null)PavXContexts.InvalidateImage(PavXContexts.ContextOf(msg));
        PavXGuard.Commit(-1,msg);
        foreach(var id in Peers.Keys)
            if(Manager.GetPeerById(id) is NetPeer peer)SendToPeer(peer,msg);
    }

    static byte[] Encode<T>(T msg) where T:class,new()
    {
        _writer.Reset();
        _writer.Put(PavXGuard.Revision);
        _writer.Put(PavXContexts.ContextOf(msg));
        if(msg is ComponentUpdateMessage field)_processor.WriteNetSerializable(_writer,ref field);
        else if(msg is PavXTerrainPacket terrain)_processor.WriteNetSerializable(_writer,ref terrain);
        else _processor.Write(_writer,msg);
        return _writer.CopyData();
    }
    public static void SendToPeer<T>(NetPeer peer,T msg) where T:class,INetSerializable,new()
    {
        if(!PavXContexts.CanSend(peer,msg))return;
        if(msg is ObjectSpawnMessage spawn && GlobalIdManager.GetObject(spawn.GlobalId) is GameObject go && go)
            spawn.UI=go.transform is RectTransform;
        if(msg is TransformMessage transform && GlobalIdManager.GetObject(transform.Id) is GameObject target && target)
            transform.Layout=PavXEnvironment.Rect(target);
        if(msg is PavXTerrainPacket tile && tile.Channel!=PavXTerrainPacket.Header)
            PavXTerrain.Route(peer,tile);
        else wire.Send(peer,Encode(msg));
    }
    internal static void Audio(NetPeer peer,byte[] packet)=>wire.Send(peer,packet,2);
    internal static void SendTerrain(NetPeer peer,PavXTerrainPacket msg)=>wire.Send(peer,Encode(msg),1);
    public static void Resync(NetPeer peer)
    {
        if(!IsServer)return;
        SendToPeer(peer,new PavXPrefab{Op="reload"});
        SyncSceneToPeer(peer);
        PavXSession.Publish();
    }
}
#endif
