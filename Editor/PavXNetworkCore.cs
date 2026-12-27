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
public static class PavXNetworkCore
{
    public static NetManager Manager;
    private static EventBasedNetListener _listener;
    private static NetPacketProcessor _processor;
    private static NetDataWriter _writer;
    public static bool IsApplyingRemoteChange = false;
    
    public static Dictionary<int, PavXPeerData> Peers = new Dictionary<int, PavXPeerData>();

    public static int MaxPeers = 10;
    public static int SyncIntervalMs = 15;
    public static bool IsInternalHierarchyChange = false;
    private static bool _lastActiveState = true;
    public static bool IsServer = false;
    public static int FollowId = -2;
    static PavXWire wire;
    static double nextCamera,nextSweep;
    static bool stopping;
    private static string SessionPassword = "";

    public static UserInfoMessage LocalUser = new UserInfoMessage
        { Nick = "User", R = 1f, G = 1f, B = 1f, IsActive = true };

    public static Vector2 UI_Position = new Vector2(10, 10);
    public const float LerpSpeed = 0.15f;

    static PavXNetworkCore()
    {
        EditorApplication.quitting += Stop;
        AssemblyReloadEvents.beforeAssemblyReload += Stop;
        EditorApplication.playModeStateChanged += state => { if(state==PlayModeStateChange.ExitingEditMode)Stop(); };
        EditorApplication.update += EditorUpdate;
        SceneView.duringSceneGui += OnSceneGUI;
        EditorApplication.hierarchyWindowItemOnGUI += OnHierarchyGUI;
        Selection.selectionChanged += PavXSelectionHandler.HandleSelectionChange;
        ObjectChangeEvents.changesPublished += PavXHierarchyManager.Track;
        Undo.postprocessModifications += PavXComponentManager.OnUndoRedoPerformed;
        Undo.undoRedoPerformed += OnUndoRedo;
        ObjectChangeEvents.changesPublished += PavXSession.Changed;
        
        _writer = new NetDataWriter();
    }

    [InitializeOnLoadMethod]
    private static void Cleanup() => Stop();

    public static void StartHost(int port, string password, string nick, Color col, int maxPlayers, int interval)
    {
        if(PavXProject.Active || !Credentials(password,nick))return;
        Stop();
        PavXRecovery.Begin();
        IsServer = true;
        SessionPassword = password;
        MaxPeers = Mathf.Clamp(maxPlayers,1,32);
        SyncIntervalMs = interval;
        LocalUser = new UserInfoMessage { Nick = nick, R = col.r, G = col.g, B = col.b, IsActive = true };
        Init();
        if (Manager.Start(port))
        {
            PavXHierarchyManager.RefreshCache();
            PavXSelectionHandler.HandleSelectionChange();
            PavXLogManager.Log($"[SYS] Host started on {port}. Max: {MaxPeers}", NetLogType.Success);
        }
        else PavXLogManager.Log($"Cannot host on UDP port {port}.",NetLogType.Error);
    }

    public static void Connect(string ip, int port, string password, string nick, Color col, int interval)
    {
        if(PavXProject.Active || !Credentials(password,nick))return;
        bool proceed = EditorUtility.DisplayDialog(
            "PavX Network Connection",
            "Unity will load the host scene and close your saved scene after receipt. Save your changes first.",
            "Continue",
            "Cancel"
        );

        if (!proceed) return;
        
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (HasDirtyScenes())
        {
            EditorUtility.DisplayDialog("PavX", "Save changes before connecting.", "OK");
            return;
        }
        
        JoinSavedScene(ip,port,password,nick,col,interval);
    }

    internal static void JoinSavedScene(string ip,int port,string password,string nick,Color col,int interval)
    {
        if(HasDirtyScenes() || !Credentials(password,nick))return;
        Stop();
        PavXRecovery.Begin(ip,port);
        IsServer = false;
        SessionPassword = password;
        SyncIntervalMs = interval;

        string safeNick = nick.Length > 30 ? nick.Substring(0, 30) : nick;
        LocalUser = new UserInfoMessage { Nick = safeNick, R = col.r, G = col.g, B = col.b, IsActive = true };
        
        Init();

        if (Manager.Start(0))
        {
            Dial(ip,port);
        }
        else PavXLogManager.Log("Cannot start the UDP client.",NetLogType.Error);
    }

    static bool Credentials(string password,string nick)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length<12 || string.IsNullOrWhiteSpace(nick) ||
            nick.Length>30 || UnityEngine.SceneManagement.SceneManager.sceneCount!=1 || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            PavXLogManager.Log("Use one scene in edit mode, a nickname (1-30) and a session secret of 12+ characters.",NetLogType.Error);
            return false;
        }
        return true;
    }

    public static void Dial(string ip,int port)
    {
        Manager.Connect(ip,port,"PavX-6");
        PavXLogManager.Log($"[SYS] Connecting to {ip}:{port}...");
    }

    public static void Stop()
    {
        stopping=true;
        PavXRecovery.Stop();
        PavXAssets.Reset();
        PavXGuard.Reset(); rejectionLogs.Clear();
        SessionPassword="";
        wire=null;
        if (Manager != null && Manager.IsRunning)
        {
            Manager.Stop();
            PavXLogManager.Log("[SYS] Network manager stopped.", NetLogType.Warning);
        }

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
        GlobalIdManager.Reset();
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
        var scene=PavXRecovery.Live;
        if(scene.IsValid() && scene.isLoaded && !scene.isDirty) EditorSceneManager.MarkSceneDirty(scene);
        if (!IsServer) return;
        PavXGuard.Commit(source.Id,msg);
        foreach (var id in Peers.Keys)
        {
            if (id == source.Id) continue;
            var target = Manager.GetPeerById(id) as NetPeer;
            if (target != null) SendToPeer(target, msg);
        }
    }

    static void Receive(NetPeer peer,NetDataReader reader)
    {
        if(!Peers.ContainsKey(peer.Id))return;
        long revision=reader.GetLong();
        if(revision<0) throw new FormatException("Invalid revision");
        PavXGuard.Received=revision;
        if(!IsServer) PavXGuard.Revision=Math.Max(PavXGuard.Revision,revision);
        _processor.ReadPacket(reader,peer);
        if(reader.AvailableBytes!=0)throw new FormatException("Unexpected trailing data");
    }

    static readonly Dictionary<(int,string,System.Type),double> rejectionLogs = new Dictionary<(int,string,System.Type),double>();
    static bool AcceptEdit(NetPeer peer,object msg)
    {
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
            UpdateTime = SyncIntervalMs,
            ReuseAddress = true
        };
        _processor = new NetPacketProcessor();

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
            if(!IsServer || Manager.ConnectedPeersCount>=MaxPeers) {request.Reject();return;}
            request.AcceptIfKey("PavX-6");
        };
        wire=new PavXWire(IsServer,SessionPassword,peer =>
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
                PavXGuard.Reset(); rejectionLogs.Clear();
            }
            else if(PavXGuard.GuestsReadOnly) PavXGuard.ReadOnly.Add(peer.Id);
            var initialData = new PavXPeerData(peer.Id, new UserInfoMessage { Nick = "Connecting..." });
            Peers[peer.Id] = initialData;

            SendToPeer(peer, LocalUser);

            if (IsServer)
            {
                _writer.Reset();
        
                SyncSceneToPeer(peer);
            }

            if (IsServer) PavXSession.Publish();
        },Receive);
        _listener.PeerConnectedEvent += peer=>wire.Open(peer,EditorApplication.timeSinceStartup);
        _processor.SubscribeReusable<PavXFile,NetPeer>((msg,peer)=>PavXAssets.Receive(msg,peer));
        _processor.SubscribeReusable<PavXPrefab,NetPeer>((msg,peer)=>PavXPrefabs.Receive(msg,peer));

        _listener.PeerDisconnectedEvent += (peer, info) =>
        {
            if(stopping)return;
            wire.Close(peer);
            PavXAssets.Close(peer);
            PavXGuard.Disconnect(peer.Id);
            if(!IsServer)PavXRecovery.Lost(info.Reason==DisconnectReason.RemoteConnectionClose && info.AdditionalData!=null && info.AdditionalData.AvailableBytes>0);
            if (Peers.TryGetValue(peer.Id, out var data))
            {
                data.DestroyAvatar();
                Peers.Remove(peer.Id);
                PavXSelectionHandler.UpdateRemoteSelection(peer.Id,Array.Empty<string>());
                if (IsServer) PavXSession.Select(peer.Id,Array.Empty<string>());
                else PavXSession.Reset();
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

        _processor.SubscribeReusable<PavXLoaded,NetPeer>((msg,peer) =>
        {
            if (IsServer || PavXSession.Loaded) return;
            if(!PavXRecovery.Complete(msg.Count)) throw new InvalidOperationException($"Snapshot failed: expected {msg.Count} objects, registered {PavXHierarchyManager.Count}");
            PavXSession.Loaded = true;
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
            peerData.Info = new UserInfoMessage { Nick = msg.Nick, R = msg.R, G = msg.G, B = msg.B, IsActive = msg.IsActive };
            EditorApplication.RepaintHierarchyWindow();
        });

        _processor.SubscribeReusable<CameraMessage, NetPeer>((msg, peer) =>
        {
            if (Peers.TryGetValue(peer.Id, out var data))
            {
                if(!PavXGuard.Finite(msg.PX,msg.PY,msg.PZ,msg.RX,msg.RY,msg.RZ,msg.RW))return;
                var copy = new CameraMessage { PX = msg.PX, PY = msg.PY, PZ = msg.PZ, RX = msg.RX, RY = msg.RY, RZ = msg.RZ, RW = msg.RW };
                PavXAvatarManager.UpdateAvatar(peer.Id, copy);
            }
        });

        _processor.SubscribeReusable<SelectionMessage, NetPeer>((msg, peer) =>
        {
            if (!Peers.TryGetValue(peer.Id, out var data)) return;

            if(msg.GlobalIds==null||(IsServer && msg.GlobalIds.Length>2048)||PavXGuard.ReadOnly.Contains(peer.Id))return;
            if (IsServer) PavXSession.Select(peer.Id, msg.GlobalIds);
            else PavXSelectionHandler.UpdateRemoteSelection(peer.Id, msg.GlobalIds);

            var currentLocalObjects = Selection.objects;
            var nextLocalSelection = new List<UnityEngine.Object>();
            bool changed = false;

            foreach (var obj in currentLocalObjects)
            {
                if (obj is GameObject go && PavXSelectionHandler.IsObjectLocked(go.GetInstanceID(), out _))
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
            if(!PavXGuard.Finite(msg.X,msg.Y,msg.Z)||PavXAvatarManager.ActivePings.Count>128)return;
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

                obj.transform.SetSiblingIndex(msg.SiblingIndex);
                PavXHierarchyManager.UpdatePosition(obj,msg.ObjId);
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

            

            go.transform.position = new Vector3(msg.PX, msg.PY, msg.PZ);
            go.transform.rotation = new Quaternion(msg.RX, msg.RY, msg.RZ, msg.RW);
            go.transform.localScale = new Vector3(msg.SX, msg.SY, msg.SZ);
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
                    go.name = msg.Name;
                    PavXGuard.ApplyTag(go,msg);
                    go.layer = msg.Layer;
                    if (go.activeSelf != msg.IsActive) go.SetActive(msg.IsActive);
                    GameObjectUtility.SetStaticEditorFlags(go, (StaticEditorFlags)msg.StaticFlags);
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
            }
            finally
            {
                IsInternalHierarchyChange = false;
                EditorApplication.RepaintHierarchyWindow();
            }
            Relay(msg, peer);
        });
        
        _processor.SubscribeReusable<ComponentUpdateMessage, NetPeer>((msg, peer) =>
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
                SerializedObject so = new SerializedObject(comp);
                SerializedProperty prop = so.FindProperty(msg.PropertyPath);
                if(!PavXGuard.Field(prop))return;
                {
                    PavXPropertyMapper.Apply(prop, msg.Value);
                    so.ApplyModifiedPropertiesWithoutUndo();
                    if (PrefabUtility.IsPartOfPrefabInstance(comp)) PrefabUtility.RecordPrefabInstancePropertyModifications(comp);
                    EditorUtility.SetDirty(comp);
                }
            }
            catch (Exception e) { Debug.LogWarning(e.Message); return; }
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
                    if (matches.Length == msg.Slot) Undo.AddComponent(go, type);
                }
                else
                {
                    Component comp = msg.Slot < matches.Length ? matches[msg.Slot] : null;
                    if (msg.Action != ComponentActionMessage.ComponentAction.Remove || !comp) return;
                    Undo.DestroyObjectImmediate(comp);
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
                try { wire.Read(peer,reader,EditorApplication.timeSinceStartup); }
                catch(Exception e)
                {
                    PavXLogManager.Log("Session rejected: "+e.Message,NetLogType.Error);
                    Debug.LogWarning("[PavX] "+e);
                    peer.Disconnect();
                }
                finally { reader.Recycle(); }
            };
    }

    private static void SyncSceneToPeer(NetPeer peer)
    {
        GameObject[] all = PavXHierarchyManager.SceneObjects();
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
        SendToPeer(peer, new PavXLoaded { Count = snapshot.Count });
    }

    private static void OnUndoRedo()
    {
        if (!Ready || IsInternalHierarchyChange || IsApplyingRemoteChange) return;
        
        EditorApplication.delayCall += () => 
        {
            foreach(var selected in Selection.gameObjects)PavXHierarchyManager.Mark(selected);
            PavXHierarchyManager.CheckHierarchyChanges();
            
            foreach (GameObject go in Selection.gameObjects)
            {
                if (go == null || go.scene!=PavXRecovery.Live || go.name.StartsWith(PavXTags.RemoteCameraPrefix)) continue;
                
                PavXHierarchyManager.SyncObjectState(go);
                PavXComponentManager.SyncAllComponents(go); 
            }
        
            EditorApplication.RepaintHierarchyWindow();
        };
    }
    
    private static void OnHierarchyChanged()
    {
        if (!Ready || IsInternalHierarchyChange) return;

        PavXHierarchyManager.Schedule();
    }
    
    private static void OnHierarchyGUI(int instanceID, Rect selectionRect)
    {
        if (!Ready) return;

        if (PavXSelectionHandler.IsObjectLocked(instanceID, out _))
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && selectionRect.Contains(e.mousePosition))
            {
                e.Use();
            }
        }

        PavXSelectionHandler.DrawHierarchyIcons(instanceID, selectionRect);
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        if (!Ready) return;

        Event e = Event.current;

        if (e.type == EventType.MouseDrag && e.button == 0)
        {
            foreach (GameObject go in Selection.gameObjects)
            {
                if (go == null) continue;

                int instId = go.GetInstanceID();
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

        Handles.BeginGUI();
        int userCount = Peers.Count + 1;
        float listHeight = 35 + (userCount * 22);
        GUI.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.7f);
        GUILayout.BeginArea(new Rect(UI_Position.x, UI_Position.y, 310, listHeight), EditorStyles.helpBox);
        GUILayout.Label("NETWORK USERS", EditorStyles.boldLabel);
        DrawUserRow(-1, LocalUser.Nick, 0, IsServer, LocalUser.IsActive);
        foreach (var peerKvp in Peers)
        {
            var peer = Manager.GetPeerById(peerKvp.Key);
            DrawUserRow(peerKvp.Key, peerKvp.Value.Info.Nick, peer != null ? peer.Ping : 0, false,
                peerKvp.Value.Info.IsActive);
        }

        GUILayout.EndArea();

        var camTransform = sceneView.camera.transform;
        GUILayout.BeginArea(new Rect(UI_Position.x, UI_Position.y + listHeight + 2, 310, 38), EditorStyles.helpBox);
        GUIStyle sStyle = new GUIStyle(EditorStyles.miniLabel) { fontSize = 9, richText = true };
        sStyle.normal.textColor = Color.cyan;
        EditorGUILayout.BeginVertical();
        GUILayout.Label(
            $"<b>POS:</b> {camTransform.position.x:F3}, {camTransform.position.y:F3}, {camTransform.position.z:F3}",
            sStyle);
        GUILayout.Label(
            $"<b>ROT:</b> {camTransform.rotation.eulerAngles.x:F2}, {camTransform.rotation.eulerAngles.y:F2}, {camTransform.rotation.eulerAngles.z:F2}",
            sStyle);
        EditorGUILayout.EndVertical();
        GUILayout.EndArea();
        GUI.backgroundColor = Color.white;
        Handles.EndGUI();

        foreach (PavXPingData ping in PavXAvatarManager.ActivePings)
        {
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
            if (data.Avatar == null) continue;
            var ui = data.Info;
            Color c = new Color(ui.R, ui.G, ui.B, ui.IsActive ? 0.15f : 0.05f);
            Handles.color = c;
            Handles.ArrowHandleCap(0, data.Avatar.transform.position, data.Avatar.transform.rotation, 0.25f,
                EventType.Repaint);
            GUIStyle nameStyle = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            nameStyle.normal.textColor = new Color(ui.R, ui.G, ui.B);
            Handles.Label(data.Avatar.transform.position + Vector3.up * 0.2f, ui.Nick.ToUpper(), nameStyle);
        }

        PavXSelectionHandler.DrawSceneLocks();
    }

    private static void DrawUserRow(int id, string nick, int ping, bool isHostRow, bool isActive)
    {
        if (Event.current.type == EventType.MouseDown &&
            GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
        {
            if (Event.current.clickCount == 2 && id != -1)
            {
                if (Peers.TryGetValue(id, out var data) && data.Avatar != null)
                {
                    SceneView.lastActiveSceneView.LookAt(data.Avatar.transform.position);
                }
            }
        }

        EditorGUILayout.BeginHorizontal();

        GUIStyle pStyle = new GUIStyle(EditorStyles.miniLabel);
        pStyle.normal.textColor = ping < 50 ? Color.green : (ping < 150 ? Color.yellow : Color.red);
        if (id == -1) pStyle.normal.textColor = Color.green;

        string role = (id == -1 && IsServer) || isHostRow ? "HOST" : "USER";
        string displayName = id == -1 ? $"[YOU] {nick}" : $"{nick}";
        if (!isActive) displayName += " [AFK]";

        GUILayout.Label(displayName, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
        GUILayout.Space(5);
        GUILayout.Label(id == -1 ? "0ms" : $"{ping}ms", pStyle, GUILayout.ExpandWidth(false));
        GUILayout.Space(10);
        GUILayout.Label($"[{role}]", EditorStyles.miniLabel, GUILayout.ExpandWidth(false));

        GUILayout.FlexibleSpace();

        if (id != -1)
        {
            GUI.color = FollowId == id ? Color.cyan : Color.white;
            if (GUILayout.Button("EYE", EditorStyles.miniButtonLeft, GUILayout.Width(35)))
                FollowId = (FollowId == id) ? -2 : id;
            GUI.color = Color.white;

            if (IsServer)
            {
                if (GUILayout.Button("MENU", EditorStyles.miniButtonRight, GUILayout.Width(45)))
                {
                    GenericMenu menu = new GenericMenu();
                    menu.AddItem(new GUIContent("Teleport Peer to Me"), false, () => SendTeleport(id));
                    menu.AddItem(new GUIContent("Look at Peer"), false, () =>
                    {
                        if (Peers.TryGetValue(id, out var data) && data.Avatar != null)
                            SceneView.lastActiveSceneView.LookAt(data.Avatar.transform.position);
                    });
                    menu.AddSeparator("");
                    menu.AddItem(new GUIContent("Kick Player"), false, () => KickPeer(id));
                    menu.ShowAsContext();
                }
            }
        }

        EditorGUILayout.EndHorizontal();
    }

    private static void SendTeleport(int peerId)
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
        if(Ready && (UnityEngine.SceneManagement.SceneManager.GetActiveScene()!=PavXRecovery.Live ||
            UnityEngine.SceneManagement.SceneManager.sceneCount!=1))
        {
            PavXLogManager.Log("Scene changed. Session stopped.",NetLogType.Warning);
            Stop();
            return;
        }
        Manager.PollEvents();
        double now=EditorApplication.timeSinceStartup;
        if(wire==null)return;
        if(now>nextSweep){wire.Expire(now);nextSweep=now+1;}
        PavXRecovery.Tick(now);
        PavXAssets.Tick(now);
        if (!Ready) return;

        if(Peers.Count==0||now<nextCamera)return;
        nextCamera=now+Math.Max(0.033,SyncIntervalMs/1000.0);
        SceneView.RepaintAll();

        if (Selection.objects.Length > 0)
        {
            List<UnityEngine.Object> newSelection = new List<UnityEngine.Object>();
            bool changed = false;

            foreach (var obj in Selection.objects)
            {
                if (obj is GameObject go)
                {
                    if (PavXSelectionHandler.IsObjectLocked(go.GetInstanceID(), out _))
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
            if (FollowId >= 0 && Peers.TryGetValue(FollowId, out var peerData) && peerData.LastCamera != null)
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
        if (!Ready) return;
        if (IsServer && msg is SelectionMessage selection)
        {
            PavXSession.Select(-1,selection.GlobalIds);
            return;
        }
        if (!PavXSession.AllowMessage(-1,msg)) return;
        if (msg is ObjectDestroyMessage deleted) PavXSession.Forget(deleted.GlobalId);
        PavXGuard.Commit(-1,msg);
        foreach(var id in Peers.Keys)
            if(Manager.GetPeerById(id) is NetPeer peer)SendToPeer(peer,msg);
    }

    static byte[] Encode<T>(T msg) where T:class,new()
    {
        _writer.Reset();
        _writer.Put(msg is PavXFile ? 0L : PavXGuard.Revision);
        _processor.Write(_writer,msg);
        return _writer.CopyData();
    }
    public static void Raw(NetPeer peer,byte[] packet) => wire.Send(peer,packet);
    public static void Control(NetPeer peer,PavXFile msg) => Raw(peer,Encode(msg));
    public static void SendToPeer<T>(NetPeer peer,T msg) where T:class,INetSerializable,new()
    {
        PavXAssets.Enqueue(peer,msg,Encode(msg));
    }
    public static void Resync(NetPeer peer)
    {
        if(!IsServer)return;
        SendToPeer(peer,new PavXPrefab{Op="reload"});
        SyncSceneToPeer(peer);
        PavXSession.Publish();
    }
}
#endif
