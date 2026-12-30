using System;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Core=PavXNetworkCore;
using SM=UnityEngine.SceneManagement.SceneManager;
using Msg=PavXContextMessage;

public sealed class PavXContextMessage : INetSerializable
{
    public string Op {get;set;}="";
    public string Key {get;set;}="";
    public string Text {get;set;}="";
    public int Actor {get;set;}
    public void Serialize(NetDataWriter w){w.Put(Op);w.Put(Key);w.Put(Text);w.Put(Actor);}
    public void Deserialize(NetDataReader r){Op=r.GetString();Key=r.GetString();Text=r.GetString();Actor=r.GetInt();}
}

// Project scenes and prefab content are sent to editors
// that joined its stage. Object IDs are unique across the entire connected workspace.
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static partial class PavXContexts
{
    sealed class Room
    {
        internal string key,title,path;
        internal Scene scene;
        internal GameObject root;
        internal bool modified;
        internal bool Dirty=>backgrounds.Contains(key)?modified:scene.isDirty;
        internal bool prefab=>key.StartsWith("p",StringComparison.Ordinal);
        internal bool loaded=>scene.IsValid() && scene.isLoaded;
        internal readonly HashSet<int> members=new();
    }
    static readonly Dictionary<string,Room> rooms=new();
    static readonly Dictionary<int,(string key,string nick)> people=new();
    internal static string Receiving;
    static string last="";
    static int revision;
    static double next;
    static readonly Dictionary<int,string> requests=new();
    static Scene retiring;
    static string wantedScene="";
    static readonly Dictionary<int,double> lastOpen=new();
    static bool SharedPath(string path)=>!string.IsNullOrEmpty(path) && path.StartsWith("Assets/") &&
        path.EndsWith(".unity",StringComparison.OrdinalIgnoreCase) && !PavXTeam.Generated(path) &&
        !PavXTeam.Ignored(path) && System.IO.File.Exists(path);

    [UnityEditor.Callbacks.OnOpenAsset(0)]
    static bool OpenProjectScene(EntityId id,int line)
    {
        if(!Core.Ready || !PavXTeam.Enabled || PavXRecovery.Receiving ||
            PrefabStageUtility.GetCurrentPrefabStage()!=null)return false;
        if(EditorUtility.EntityIdToObject(id) is not SceneAsset asset)return false;
        var path=AssetDatabase.GetAssetPath(asset);
        if(!SharedPath(path))return false;
        OpenWorkspace(path);
        return true;
    }

    internal static void OpenWorkspace(string path)
    {
        if(!Core.Ready || !SharedPath(path) || wantedScene!="")return;
        var existing=rooms.Values.FirstOrDefault(r=>r.title==path);
        wantedScene="";
        if(existing!=null && existing.loaded){Activate(existing.key);return;}
        if(Core.IsServer)
        {
            if(existing!=null){wantedScene=existing.key;Subscribe(existing,Local);return;}
            var scene=SM.GetSceneByPath(path);
            if(!scene.isLoaded)scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
            SwitchTo(Find(scene)??PublishScene(scene));
            return;
        }
        if(PavXGuard.GuestsReadOnly && existing==null)
        {
            Debug.LogWarning("[PavX] Viewers can switch between scenes already in Workspaces.");
            return;
        }
        var guid=AssetDatabase.AssetPathToGUID(path);
        if(!Guid.TryParseExact(guid,"N",out _))return;
        if(!PavXTeam.Enabled){All("request",guid);return;}
        wantedScene=guid;
        All("joinScene",guid);
    }

    static void JoinScene(NetPeer peer,string guid)
    {
        if(!Guid.TryParseExact(guid,"N",out _))return;
        var path=AssetDatabase.GUIDToAssetPath(guid);
        double now=EditorApplication.timeSinceStartup;
        if(!PavXTeam.Enabled || !SharedPath(path) ||
            (PavXGuard.ReadOnly.Contains(peer.Id) && !rooms.Values.Any(x=>x.title==path && (x.loaded || x.members.Count>0))) ||
            (lastOpen.TryGetValue(peer.Id,out var prior) && now-prior<.5))
        {
            Send(peer,"sceneUnavailable",guid);
            return;
        }
        lastOpen[peer.Id]=now;
        var room=rooms.Values.FirstOrDefault(x=>!x.prefab && x.title==path);
        if(room==null)
        {
            room=new Room{key="s"+Guid.NewGuid().ToString("N"),title=path};
            rooms.Add(room.key,room);
            Announce(room);revision++;
        }
        Subscribe(room,peer.Id);
    }
    static Room PublishScene(Scene scene)
    {
        var room=AddScene(scene);
        if(PavXTeam.Enabled)Announce(room);else All("scene",room.key,room.title);
        foreach(var root in scene.GetRootGameObjects())PavXHierarchyManager.Mark(root);
        PavXHierarchyManager.Schedule();
        return room;
    }
    internal static bool VisibleToLocal(GameObject go)
    {
        if(!go)return false;
        var stage=PrefabStageUtility.GetCurrentPrefabStage();
        return stage!=null?stage.scene==go.scene:!InPrefab(go);
    }
    internal static bool SameView(int id)
    {
        return people.TryGetValue(Core.IsServer?id:-1,out var who) && who.key==Current() && who.key!="";
    }
    internal static IEnumerable<Scene> Scenes=>rooms.Values.Where(r=>!r.prefab && r.loaded).Select(r=>r.scene);
    static IEnumerable<Scene> OpenScenes=>Enumerable.Range(0,SM.sceneCount).Select(SM.GetSceneAt)
        .Where(s=>s.isLoaded && !EditorSceneManager.IsPreviewScene(s));
    internal static bool HasDirtyScenes()=>OpenScenes.Any(s=>s.isDirty);
    static Room Find(Scene scene)
    {
        if(scene.IsValid())foreach(var r in rooms.Values)if(r.scene==scene)return r;
        return null;
    }
    internal static string SceneKey(Scene scene)=>Find(scene)?.key??"";
    internal static string Id(GameObject go)=>go?Find(go.scene)?.key??"":"";
    internal static bool CanSelect(int actor,GameObject go)
    {
        var r=Find(go.scene);
        return r!=null && (!r.prefab || actor<0 || r.members.Contains(actor));
    }
    internal static bool InPrefab(GameObject go)=>go && Find(go.scene)?.prefab==true;
    internal static bool Contains(GameObject go)
    {
        if(!go)return false;
        var r=Find(go.scene);
        return r!=null && (!r.prefab || (r.root && go.transform.IsChildOf(r.root.transform)));
    }
    internal static Scene SceneFor(string key)=>key!=null && rooms.TryGetValue(key,out var r)?r.scene:default;
    internal static void Modified(Scene scene)
    {
        if(cachedScene==scene)DropImage();
        if(Find(scene) is Room r && r.prefab && !r.modified){r.modified=true; revision++;}
    }
    internal static void Place(GameObject go,string context)
    {
        var scene=SceneFor(context);
        if(!go.transform.parent && scene.IsValid() && scene!=go.scene)SM.MoveGameObjectToScene(go,scene);
    }
    internal static string ContextOf(object m)
    {
        if(m is ObjectSpawnMessage add)return add.Context??"";
        if(m is HierarchyMoveObjectMessage move)return move.Context??"";
        string id=m is PavXStructure st?st.Id:m is PavXTerrainPacket tile?tile.Id:PavXGuard.Key(m);
        if(string.IsNullOrEmpty(id))return "";
        var go=GlobalIdManager.GetObject(id);
        if(go)return Id(go);
        string previous=PavXHierarchyManager.ContextOf(id);
        return previous!=""?previous:Receiving??"";
    }
    internal static bool CanEdit(object msg)=>PavXGuard.Key(msg)==null || ContextOf(msg)!="";
    internal static bool CanReceive(NetPeer peer,string key)=>key=="" ||
        (rooms.TryGetValue(key,out var r) && (r.loaded || Core.IsServer && Independent(r)) && (!Core.IsServer || (!r.prefab && !PavXTeam.Enabled) || r.members.Contains(peer.Id)));
    internal static bool CanSend(NetPeer peer,object msg)
    {
        var key=ContextOf(msg);
        if(msg is Msg control && (control.Op=="environment" || control.Op=="lighting"))
            return Subscribed(peer,control.Key);
        if(string.IsNullOrEmpty(key))return PavXGuard.Key(msg)==null;
        return rooms.TryGetValue(key,out var r) && (!Core.IsServer || (!r.prefab && !PavXTeam.Enabled) || r.members.Contains(peer.Id));
    }
    internal static bool ValidEdit(object msg)
    {
        if(string.IsNullOrEmpty(Receiving) || !rooms.TryGetValue(Receiving,out var room) || !room.loaded)return false;
        var go=GlobalIdManager.GetObject(PavXGuard.Key(msg));
        if(msg is ObjectSpawnMessage spawn)
        {
            if(go || spawn.Context!=Receiving)return false;
            return string.IsNullOrEmpty(spawn.ParentId)?!room.prefab:Id(GlobalIdManager.GetObject(spawn.ParentId))==Receiving;
        }
        if(!Contains(go))return false;
        if(msg is HierarchyMoveObjectMessage m)
        {
            if(m.Context!=Receiving || (Id(go)!=Receiving && (room.prefab || InPrefab(go))))return false;
            return string.IsNullOrEmpty(m.ParentId)?!room.prefab:Id(GlobalIdManager.GetObject(m.ParentId))==Receiving;
        }
        return Id(go)==Receiving && !(room.prefab && go==room.root && msg is ObjectDestroyMessage);
    }
    static IEnumerable<NetPeer> Peers()
    {
        foreach(int id in Core.Peers.Keys)if(Core.Manager?.GetPeerById(id) is NetPeer p)yield return p;
    }
    static void Send(NetPeer peer,string op,string key,string text="",int actor=-1)
        =>Core.SendToPeer(peer,new Msg{Op=op,Key=key,Text=text??"",Actor=actor});
    static void All(string op,string key,string text="",int actor=-1)
    {
        foreach(var p in Peers())Send(p,op,key,text,actor);
    }
    static string Title(Scene scene)=>string.IsNullOrEmpty(scene.path)?scene.name:scene.path;
    internal static bool InTransit=>transfers.Count>0 || entering.Count>0 || wantedScene!="" || SharedPrefab!=null;
    internal static string WorkspaceTitle(Scene scene)=>Find(scene)?.title??Title(scene);
    static Room AddScene(Scene scene)
    {
        var r=new Room{key="s"+Guid.NewGuid().ToString("N"),scene=scene,title=PavXMigration.Title(scene)??Title(scene)};
        rooms.Add(r.key,r);revision++;
        return r;
    }
    internal static string SharedPrefab=>rooms.Values.FirstOrDefault(r=>r.prefab)?.key;
    internal static string Current()
    {
        var stage=PrefabStageUtility.GetCurrentPrefabStage();
        return Find(stage!=null?stage.scene:SM.GetActiveScene())?.key??"";
    }
    static PavXContexts()
    {
        EditorSceneManager.sceneClosing+=(scene,remove)=>{
            PavXUndo.ReleaseScene(scene);
            if(cachedScene==scene)DropImage();
            if(!Core.Ready || PavXRecovery.Receiving)return;
            var r=Find(scene);
            if(r==null || r.prefab)return;
            // Detach before Unity reports destroyed objects on unload.
            bool keep=Independent(r) && Core.IsServer && r.members.Count>0;
            if(keep)foreach(var go in PavXSceneDelta.Objects(scene))
                remoteObjects[GlobalIdManager.GetId(go,Core.LocalUser.Nick)]=r.key;
            PavXHierarchyManager.Detach(r.key,keep);
            r.scene=default;
            if(Core.IsServer && !keep)Remove(r);
            else if(!Core.IsServer && Independent(r))All("leaveScene",r.key);
            revision++;
        };
        InitStages();
    }
    internal static void StartHost()
    {
        AddScene(SM.GetActiveScene());
        foreach(var scene in OpenScenes)if(!PavXTeam.Ignored(scene.path) && Find(scene)==null)AddScene(scene);
    }
    internal static HashSet<Scene> Describe(NetPeer peer,bool initial,string preferred,out bool deferred)
    {
        try{return DescribeRooms(peer,initial,preferred,out deferred);}
        finally{ReleaseDirtyImage();}
    }
    static HashSet<Scene> DescribeRooms(NetPeer peer,bool initial,string preferred,out bool deferred)
    {
        var opened=new HashSet<Scene>();
        uploads.Remove(peer.Id);
        var chosen=initial && SharedPath(preferred)?rooms.Values.FirstOrDefault(x=>x.title==preferred && !x.prefab):null;
        if(initial && chosen==null && !SharedPath(preferred))chosen=Find(SM.GetActiveScene());
        deferred=initial && chosen?.loaded!=true && SharedPath(preferred) && !PavXGuard.ReadOnly.Contains(peer.Id);
        if(deferred && chosen==null)
        {
            chosen=new Room{key="s"+Guid.NewGuid().ToString("N"),title=preferred};
            rooms.Add(chosen.key,chosen);
            Announce(chosen);revision++;
        }
        bool first=true;
        foreach(var r in rooms.Values.Where(x=>!x.prefab).OrderByDescending(x=>x==chosen?2:x.scene==SM.GetActiveScene()?1:0))
        {
            r.members.Remove(peer.Id);
            if(PavXTeam.Enabled && (deferred || !first || !r.loaded)){Send(peer,"catalog",r.key,r.title);continue;}
            if(!r.loaded)continue;
            r.members.Add(peer.Id);
            if(initial && PavXSceneDelta.Send(peer,r.scene,r.key,first))opened.Add(r.scene);
            else if(initial && first && r==chosen && SharedPath(r.title) && !PavXSceneDelta.ForceSnapshot)
            {
                r.members.Remove(peer.Id);
                deferred=true;
                Send(peer,"catalog",r.key,r.title);
            }
            else Send(peer,first?"primary":"scene",r.key,r.title);
            first=false;
        }
        foreach(var r in rooms.Values.Where(x=>x.prefab))
        {
            r.members.Remove(peer.Id);
            Send(peer,"prefab",r.key,r.title);
        }
        foreach(var p in people)Send(peer,"where",p.Value.key,p.Value.nick,p.Key);
        Send(peer,"where",Current(),Core.LocalUser.Nick);
        if(deferred)
        {
            entering.Add(peer.Id);
            Send(peer,"initialRoom",chosen.key);
            Subscribe(chosen,peer.Id);
        }
        return opened;
    }
    static void Remove(Room r)
    {
        if(!rooms.Remove(r.key))return;
        transfers.Remove(r.key);ClearRemote(r.key);
        PavXHierarchyManager.Detach(r.key);
        if(Core.IsServer){All("remove",r.key); PavXSession.Publish();}
        else if(r.loaded && !r.prefab)
        {
            if(SM.sceneCount==1)retiring=r.scene;
            else Retire(r.scene);
        }
        if(pending==r.key)ClearDownload();
        foreach(var x in uploads.Where(x=>x.Value.key==r.key).ToArray())uploads.Remove(x.Key);
        saved.Remove(r.key);
        revision++;
    }
    static void Retire(Scene s)
    {
        if(s.IsValid() && s.isLoaded && (!s.isDirty || PavXRecovery.Backup(s,"closed")))
            EditorSceneManager.CloseScene(s,true);
    }
    internal static void Close(int actor)
    {
        entering.Remove(actor);lastOpen.Remove(actor);people.Remove(actor);requests.Remove(actor);uploads.Remove(actor);
        foreach(var r in rooms.Values.ToArray())
            if(Core.IsServer && Independent(r))Leave(r,actor);else r.members.Remove(actor);
        if(Core.IsServer)All("left","",actor:actor);
        revision++;
    }
    internal static void Reset()
    {
        DropImage();
        ResetStages();
        entering.Clear();transfers.Clear();remoteObjects.Clear();lastOpen.Clear();wantedScene="";rooms.Clear();requests.Clear();retiring=default;people.Clear();last="";next=0;revision++;
    }
    internal static void CancelStaging(Scene incoming)
    {
        foreach(var s in Scenes.ToArray())if(s!=incoming && SM.sceneCount>1)EditorSceneManager.CloseScene(s,true);
        Reset();
    }
    internal static void Receive(Msg m,NetPeer peer)
    {
        if(m.Key==null || m.Key.Length>64 || m.Text==null)return;
        if(m.Op=="migration"){PavXMigration.Receive(m,peer);return;}
        if(m.Op=="preview"){PavXLivePreview.Receive(m,peer);return;}
        if(m.Op=="gizmo"){PavXSharedGizmos.Receive(m,peer);return;}
        if(m.Op=="presence"){PavXPresence.Receive(m.Text,m.Actor);return;}
        if(m.Op=="listenVoice"){if(Core.IsServer)PavXVoice.Listen(peer.Id,m.Actor==1);return;}
        if(SceneControl(m,peer))return;
        if(PavXCollab.Receive(m,peer))return;
        if(m.Op=="environment")
        {
            if(Core.IsServer && !Subscribed(peer,m.Key))return;
            if(Core.IsServer && rooms.TryGetValue(m.Key,out var room) && Independent(room) && !room.loaded)
            {
                if(m.Text.Length<=8192 && !PavXGuard.ReadOnly.Contains(peer.Id))
                    foreach(int actor in room.members)
                        if(actor!=peer.Id && Peer(actor) is NetPeer target)Core.SendToPeer(target,m);
                return;
            }
            PavXEnvironment.Receive(m,peer);return;
        }
        if(Core.IsServer)
        {
            if(m.Op=="joinScene"){JoinScene(peer,m.Key);return;}
            if(m.Op=="active" && CanReceive(peer,m.Key))
            {
                string nick=Core.Peers[peer.Id].Info.Nick;
                if(Core.Peers[peer.Id].Avatar && m.Key!=Current())Core.Peers[peer.Id].DestroyAvatar();
                people[peer.Id]=(m.Key,nick);
                All("where",m.Key,nick,peer.Id); revision++;
            }
            else if(m.Op=="request" && !PavXGuard.ReadOnly.Contains(peer.Id) && Guid.TryParseExact(m.Key,"N",out _))
            {
                string path=AssetDatabase.GUIDToAssetPath(m.Key);
                if(path.StartsWith("Assets/") && (path.EndsWith(".unity") || path.EndsWith(".prefab")))
                {
                    requests[peer.Id]=path; revision++;
                    PavXLogManager.Log("[Workspace] "+Core.Peers[peer.Id].Info.Nick+" requested "+path+". Review in People.");
                }
            }
            else if(m.Op=="refresh")Core.Resync(peer);
            else StageRequest(m,peer);
            return;
        }
        revision++;
        if(m.Op=="sceneUnavailable")
        {
            wantedScene="";
            PavXLogManager.Log("Scene unavailable. Check project sync and host Prefab Mode, then retry.",NetLogType.Warning);
            return;
        }
        if(m.Op=="sceneDelta"){PavXSceneDelta.Append(m);return;}
        if(m.Op=="openPrimary" || m.Op=="openScene")
        {
            if(m.Key.Length!=33 || !m.Key.StartsWith("s") || rooms.ContainsKey(m.Key))return;
            var old=SM.GetActiveScene();
            var scene=PavXSceneDelta.Open(peer,m,out string title);
            rooms.Add(m.Key,new Room{key=m.Key,title=title,scene=scene});
            if(m.Op=="openPrimary")PavXRecovery.UseScene(scene);
            else SM.SetActiveScene(old);
            PavXHierarchyManager.RefreshCache();
            return;
        }
        if(m.Op=="role"){PavXGuard.GuestsReadOnly=m.Actor==1;return;}
        if(m.Op=="lighting"){PavXAssets.SetLighting(m.Key,m.Text);return;}
        if(m.Op=="where"){if(m.Actor==-1 && m.Key!=Current())Core.Peers[peer.Id].DestroyAvatar();people[m.Actor]=(m.Key,m.Text);return;}
        if(m.Op=="left"){PavXLivePreview.Left(m.Actor);PavXPresence.Left(m.Actor);people.Remove(m.Actor);return;}
        if(m.Op=="remove"){if(rooms.TryGetValue(m.Key,out var old))Remove(old);return;}
        if(m.Op=="rename"){if(rooms.TryGetValue(m.Key,out var old))old.title=m.Text;return;}
        if(m.Op=="primary" || m.Op=="scene" || m.Op=="prefab")
        {
            if(rooms.ContainsKey(m.Key) || m.Key.Length!=33 || m.Text.Length>2048)return;
            var r=new Room{key=m.Key,title=m.Text};
            if(m.Op=="primary")r.scene=PavXRecovery.Live;
            if(m.Op=="scene")
            {
                var active=SM.GetActiveScene();
                r.scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
                SM.SetActiveScene(active);
            }
            if(!r.prefab)
            {
                string name=System.IO.Path.GetFileNameWithoutExtension(r.title);
                if(string.IsNullOrEmpty(name) || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0 || name.Length>90)name="Scene";
                string path=AssetDatabase.GenerateUniqueAssetPath("Assets/PavX-"+name+".unity");
                if(!EditorSceneManager.SaveScene(r.scene,path,false))throw new InvalidOperationException("Could not stage shared scene");
            }
            rooms.Add(m.Key,r);
            if(!r.prefab && retiring.IsValid())
            {
                SM.SetActiveScene(r.scene);
                Retire(retiring);retiring=default;
            }
            return;
        }
        StageReply(m,peer);
    }
    internal static void Tick()
    {
        foreach(var pair in transfers.ToArray())
            if(EditorApplication.timeSinceStartup>pair.Value.expires && rooms.TryGetValue(pair.Key,out var pendingRoom))
                Failed(pendingRoom,"Timed out");
        if(Core.IsServer)
        {
            foreach(var scene in OpenScenes)
            {
                if(PavXTeam.Ignored(scene.path))continue;
                var r=Find(scene);
                if(r==null)
                {
                    PublishScene(scene);
                }
                else if(!PavXTeam.Generated(scene.path) && r.title!=Title(scene)){r.title=Title(scene);All("rename",r.key,r.title);revision++;}
            }
            foreach(var r in rooms.Values.Where(r=>!r.prefab && !r.loaded && r.members.Count==0 && !transfers.ContainsKey(r.key)).ToArray())Remove(r);
        }
        var active=SM.GetActiveScene();
        if(Find(active)!=null)PavXRecovery.SetLive(active);
        TickStages();
        string key=Current();
        if(key==last && EditorApplication.timeSinceStartup<next)return;
        if(key!=last)
        {
            PavXAvatarManager.ActivePings.Clear();
            foreach(var p in Core.Peers.Values){p.DestroyAvatar();p.LastCamera=null;}
        }
        last=key; next=EditorApplication.timeSinceStartup+5;
        if(Core.IsServer)
        {
            people[-1]=(key,Core.LocalUser.Nick);
            All("where",key,Core.LocalUser.Nick);
        }
        else All("active",key);
        revision++;
    }
    internal static void Activate(string key)
    {
        wantedScene="";
        if(!rooms.TryGetValue(key,out var r))return;
        if(r.prefab){JoinStage(r);return;}
        if(PrefabStageUtility.GetCurrentPrefabStage()!=null)StageUtility.GoToMainStage();
        if(PrefabStageUtility.GetCurrentPrefabStage()!=null)return;
        if(!r.loaded)
        {
            if(Independent(r)){OpenWorkspace(r.title);return;}
            if(!Core.IsServer && EditorUtility.DisplayDialog("Restore shared scenes?","Back up changes and reload all shared scenes from the host.","Reload","Cancel"))
                All("refresh","");
            return;
        }
        SM.SetActiveScene(r.scene);
    }
    internal static void Render(VisualElement panel)
    {
        if(panel.userData is int version && version==revision)return;
        panel.userData=revision;panel.Clear();
        if(!Core.Ready)return;
        var activeScene=SM.GetActiveScene();
        if(Find(activeScene) is Room current && !current.prefab && PrefabStageUtility.GetCurrentPrefabStage()==null)
        {
            var visibility=SceneVisibilityManager.instance;
            var focus=new Button(()=>{
                if(visibility.IsCurrentStageIsolated())visibility.ExitIsolation();
                else if(activeScene.isLoaded && activeScene.rootCount>0)
                    visibility.Isolate(activeScene.GetRootGameObjects(),true);
                revision++;
            }){text=visibility.IsCurrentStageIsolated()?"Exit isolation":"Isolate active scene locally"};
            panel.Add(focus);
            var activeRoom=Find(activeScene);
            if(Independent(activeRoom) && SharedPath(activeRoom.title) && (Core.IsServer || !PavXGuard.GuestsReadOnly))
            {
                panel.Add(new Button(()=>{
                    if(!activeRoom.loaded || !SharedPath(activeRoom.title) || PavXCollab.Locked(activeRoom.title))return;
                    if(!EditorUtility.DisplayDialog("Save shared scene?",activeRoom.title+" will be replaced by this workspace.","Save","Cancel"))return;
                    if(!SaveWorkspace(activeRoom.scene))
                        Debug.LogWarning("[PavX] Scene save failed.");
                }){text="Save scene to project"});
            }
        }
        foreach(var request in requests.ToArray())
        {
            if(!Core.Peers.TryGetValue(request.Key,out var guest))continue;
            var text=new Label(guest.Info.Nick+" requests "+request.Value){enableRichText=false};
            text.AddToClassList("wrap");panel.Add(text);
            panel.Add(new Button(()=>{requests.Remove(request.Key);revision++;Share(request.Value);}){text="Open for team"});
            panel.Add(new Button(()=>{requests.Remove(request.Key);revision++;}){text="Dismiss"});
        }
        foreach(var r in rooms.Values)
        {
            var row=new VisualElement(); row.AddToClassList("card");
            string label=(r.prefab?"Prefab   ":"Scene   ")+r.title;
            var title=new Label(label){enableRichText=false};title.AddToClassList("wrap");row.Add(title);
            string names=string.Join(", ",people.Values.Where(x=>x.key==r.key).Select(x=>x.nick));
            var users=new Label(names==""?"No active editors":names){enableRichText=false};users.AddToClassList("hint");users.AddToClassList("wrap");row.Add(users);
            bool here=Current()==r.key;
            var button=new Button(()=>Activate(r.key)){text=here?"Active":r.prefab?"Join Prefab":r.loaded?"Set Active":Independent(r)?"Join scene":"Restore"};
            button.SetEnabled(!here);row.Add(button);
            StageButtons(r,row);
            panel.Add(row);
        }
        if(PavXTeam.Enabled && (Core.IsServer || !PavXGuard.GuestsReadOnly))
            panel.Add(new Button(OpenAdditive){text="Open & switch scene…"});
        else if(Core.IsServer)panel.Add(new Button(OpenAdditive){text="Open Scene Additively…"});
        panel.Add(new Button(Choose){text=Core.IsServer?"Share Prefab…":PavXTeam.Enabled?"Request Prefab…":"Request Scene or Prefab…"});
        var peers=new Label("Connected peers");peers.AddToClassList("section");panel.Add(peers);
    }
    static void Choose()
    {
        var path=EditorUtility.OpenFilePanelWithFilters("Choose a workspace",Application.dataPath,
            new[]{"Unity assets",Core.IsServer || PavXTeam.Enabled?"prefab":"unity,prefab"});
        if(string.IsNullOrEmpty(path))return;
        path=FileUtil.GetProjectRelativePath(path);
        if(!path.StartsWith("Assets/"))return;
        var shared=rooms.Values.FirstOrDefault(r=>r.title==path);
        if(shared!=null){Activate(shared.key);return;}
        if(Core.IsServer)Share(path);
        else All("request",AssetDatabase.AssetPathToGUID(path));
    }
    static void Share(string path)
    {
        if(PavXTeam.Ignored(path) || !Core.IsServer || !Core.Ready || !System.IO.File.Exists(path))return;
        if(rooms.Values.Any(r=>r.title==path))return;
        if(path.EndsWith(".unity"))EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
        if(path.EndsWith(".prefab"))ShareBackground(path);
    }
    static void OpenAdditive()
    {
        string path=EditorUtility.OpenFilePanel("Share another scene",Application.dataPath,"unity");
        if(string.IsNullOrEmpty(path))return;
        path=FileUtil.GetProjectRelativePath(path);
        if(PavXTeam.Enabled)OpenWorkspace(path);
        else if(SharedPath(path))Share(path);
    }
}
