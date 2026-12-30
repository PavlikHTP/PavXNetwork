using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.UIElements;
using Core = PavXNetworkCore;

[InitializeOnLoad]
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXPresence
{
    const string Path = "PavX/Network";
    static double next;
    static string caption;
    internal static string Status => PavXMigration.Pending?"Migrating":PavXLocalTest.Copying ? "Copying" :
        PavXLocalTest.LocalSession ? (Core.IsServer ? "Local host" : Core.Ready ? "Local client" : "Joining") :
        PavXProject.Active ? "Project transfer" :
        Core.Manager?.IsRunning != true ? "Offline" : Core.IsServer ? "Hosting" : Core.Ready ? "Connected" : "Joining";

    static PavXPresence()
    {
        EditorApplication.update += () =>
        {
            if (EditorApplication.timeSinceStartup < next) return;
            next = EditorApplication.timeSinceStartup + 1;
            var text = "PavX  ·  " + Status;
            if (Core.Ready)
            {
                text += "  ·  " + Core.Peers.Count + (Core.IsServer ? " guests" : " host");
                if (Core.Peers.Count > 0) text += "  ·  " + Core.Peers.Keys.Max(Ping) + " ms";
            }
            if(Core.Ready && Core.IsServer && Core.Peers.Count>1) Publish();
            if (caption == text) return;
            caption = text;
            MainToolbar.Refresh(Path);
        };
    }

    [MainToolbarElement(Path, defaultDockPosition = MainToolbarDockPosition.Right)]
    public static MainToolbarElement Toolbar() => new MainToolbarButton(
        new MainToolbarContent(caption ?? "PavX", "Open session controls and profiles. Ping shows the slowest link."),
        PavXNetworkWindow.ShowWindow);

    static int Ping(int id) => Core.Manager?.GetPeerById(id)?.Ping ?? 0;
    internal static bool Hidden {get;private set;}
    // Local editor copies on the same machine must have independent preferences.
    internal static readonly string GizmosKey="PavX.HideSharedGizmos."+Hash128.Compute(Application.dataPath);
    internal static bool GizmosHidden {get;private set;}=EditorPrefs.GetBool(GizmosKey,false);
    static readonly Dictionary<int,string> remote=new();
    static readonly Dictionary<int,int> latency=new();
    static readonly HashSet<int> joined=new();
    internal static int Count=>Core.Peers.Count+remote.Count;
    static readonly HashSet<int> hiddenActors=new();
    internal static bool IsHidden(int actor)=>Hidden || hiddenActors.Contains(actor);
    internal static bool DirectHidden(int peerId)=>IsHidden(Core.IsServer?peerId:-1);
    internal static void HideActor(int actor,bool hide)
    {
        if(hide)hiddenActors.Add(actor);else hiddenActors.Remove(actor);
        RefreshVisibility();
    }
    internal static void Hide(bool hide)
    {
        Hidden=hide;
        RefreshVisibility();
    }
    static void RefreshVisibility()
    {
        foreach(var p in Core.Peers.Values)
        {
            bool hidden=DirectHidden(p.PeerId);
            if(p.AvatarRenderer)p.AvatarRenderer.enabled=!hidden;
            if(hidden && Core.FollowId==p.PeerId)Core.FollowId=-2;
        }
        SceneView.RepaintAll();
    }
    internal static void Reset()
    {
        hiddenActors.Clear();
        remote.Clear();
        joined.Clear();
        latency.Clear();
        Hidden=false;
    }
    static void Notice(string nick,bool enter)
    {
        var text=nick+(enter?" joined":" left");
        PavXLogManager.Log(text);
        if(!Application.isBatchMode)SceneView.lastActiveSceneView?.ShowNotification(new GUIContent(text),2);
    }
    internal static void Connected(int id,string nick)
    {
        if(!joined.Add(id))return;
        Notice(nick,true);
        if(Core.IsServer)Publish();
    }
    internal static void Disconnected(int id)
    {
        hiddenActors.Remove(Core.IsServer?id:-1);
        if(joined.Remove(id) && Core.Peers.TryGetValue(id,out var p))Notice(p.Info.Nick,false);
        if(!Core.IsServer)Reset();
    }
    internal static void Left(int actor)
    {
        hiddenActors.Remove(actor);
        if(remote.Remove(actor,out var name))Notice(name,false);
        latency.Remove(actor);
        PavXVoice.Forget(actor);
    }
    // One small host snapshot per second, independent of the number of open windows.
    [Serializable] sealed class Member {public int id,ms;public string nick;}
    [Serializable] sealed class ListData {public Member[] members;}
    static void Publish()
    {
        var data=new ListData{members=Core.Peers.Where(p=>joined.Contains(p.Key)).Select(p=>
            new Member{id=p.Key,ms=Ping(p.Key),nick=p.Value.Info.Nick}).ToArray()};
        string json=JsonUtility.ToJson(data);
        foreach(int id in Core.Peers.Keys)
            if(Core.Manager.GetPeerById(id) is LiteNetLib.NetPeer peer)
                Core.SendToPeer(peer,new PavXContextMessage{Op="presence",Key="",Text=json,Actor=id});
    }
    internal static void Receive(string json,int self)
    {
        if(Core.IsServer || json.Length>16384)return;
        ListData data;
        try{data=JsonUtility.FromJson<ListData>(json);}catch(ArgumentException){return;}
        if(data?.members==null || data.members.Length>32)return;
        foreach(var m in data.members)
        {
            if(m==null || m.id<0 || m.id==self || string.IsNullOrWhiteSpace(m.nick) || m.nick.Length>30)continue;
            if(!remote.ContainsKey(m.id))Notice(m.nick,true);
            remote[m.id]=m.nick;
            latency[m.id]=Math.Max(0,m.ms);
        }
    }
    internal static string Name(int actor)=>remote.TryGetValue(actor,out var name)?name:null;
    static void Focus(int actor)
    {
        var go=PavXSelectionHandler.Target(actor);
        var view=SceneView.lastActiveSceneView;
        if(!go || !view)return;
        Core.FollowId=-2;
        var bounds=new Bounds(go.transform.position,Vector3.one);
        foreach(var renderer in go.GetComponentsInChildren<Renderer>(true))
            if(renderer)bounds.Encapsulate(renderer.bounds);
        view.Frame(bounds,false);
        EditorGUIUtility.PingObject(go);
    }
    static void Follow(int id)
    {
        if (!DirectHidden(id) && Core.Peers.ContainsKey(id)) Core.FollowId = Core.FollowId == id ? -2 : id;
    }

    internal static void ToggleRole(int id)
    {
        if (!Core.IsServer || !Core.Peers.ContainsKey(id)) return;
        if(PavXMigration.Pending)return;
        PavXMigration.PermissionsChanged();
        bool viewer=!PavXGuard.ReadOnly.Remove(id);
        if(viewer)
        {
            PavXGuard.ReadOnly.Add(id);
            PavXSession.Select(id,Array.Empty<string>());
        }
        if(Core.Manager.GetPeerById(id) is LiteNetLib.NetPeer peer)
            Core.SendToPeer(peer,new PavXContextMessage{Op="role",Actor=viewer?1:0});
    }

    static void Kick(int id)
    {
        if (Core.IsServer && Core.Peers.TryGetValue(id, out var peer) &&
            EditorUtility.DisplayDialog("Disconnect guest?", peer.Info.Nick, "Kick", "Cancel")) Core.KickPeer(id);
    }

    internal static void Roster(VisualElement panel, bool compact = false)
    {
        var actors=Core.Peers.Keys.Select(id=>Core.IsServer?id:-1).Concat(remote.Keys).ToArray();
        var key = (Core.IsServer ? "H" : "G") + string.Join(",", actors);
        if (!Equals(panel.userData, key))
        {
            panel.userData = key;
            panel.Clear();
            if (Core.Peers.Count == 0) panel.Add(new Label("No connected peers"));
            if(!compact)
            {
                var settings=new VisualElement();
                var gizmos=new Toggle{text="Hide shared gizmos",name="hideSharedGizmos",value=GizmosHidden,
                    tooltip="Only hide other participants' tools in this editor. Keep names, outlines and locks."};
                gizmos.RegisterValueChangedCallback(e=>{
                    GizmosHidden=e.newValue;
                    EditorPrefs.SetBool(GizmosKey,GizmosHidden);
                    SceneView.RepaintAll();
                });
                settings.Add(gizmos);
                var hide=new Toggle{text="Hide participants in Scene View",name="hideParticipants",value=Hidden};
                hide.RegisterValueChangedCallback(e=>Hide(e.newValue));
                if(actors.Length>0)settings.Add(hide);
                var allow=new Toggle{name="allowMigration",text="Allow host migration",
                    tooltip="Trust the selected backup to host and synchronize this project. A backup editor opens a LAN listener."};
                allow.RegisterValueChangedCallback(e=>PavXMigration.Allow(e.newValue));
                settings.Add(allow);
                var status=new Label{name="migrationStatus",enableRichText=false};
                status.AddToClassList("wrap");
                settings.Add(status);
                var transfer=new Button(()=>{
                    if(EditorUtility.DisplayDialog("Transfer host?","Reconnect everyone to the backup. Finish saving project files first.","Transfer","Cancel"))
                        PavXMigration.Transfer();
                }){name="transferHost",text="Transfer host now"};
                settings.Add(transfer);
                panel.Add(settings);
            }
            foreach (int actor in actors)
            {
                int id=actor<0?Core.Peers.Keys.First():actor;
                bool direct=Core.IsServer || actor<0;
                var card = new VisualElement();
                if (!compact) card.AddToClassList("card");
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
                row.Add(new VisualElement { name = "swatch", style = { width = 4, height = 15, marginRight = 5 } });
                row.Add(new Label { name = "peer", enableRichText = false, style = { flexGrow = 1, maxWidth = 240, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis } });
                row.Add(new Label{name="ping",tooltip="Latency to host (ms)",style={flexShrink=0}});
                if(direct)row.Add(new Button(() => Follow(id)) { name = "follow" });
                if(!compact)row.Add(new Button(()=>HideActor(actor,!hiddenActors.Contains(actor))){name="visibility",tooltip="Hide or show this participant in your Scene view. Locks stay visible."});
                card.Add(row);
                if(!compact)
                {
                    var controls=new VisualElement{style={flexDirection=FlexDirection.Row,alignItems=Align.Center}};
                    controls.Add(new Button(()=>Focus(actor)){name="focus",text="Frame",tooltip="Frame the first selected object in a loaded workspace"});
#if UNITY_EDITOR_WIN
                    var volume=new SliderInt(0,200){name="volume",tooltip="Local voice volume",value=PavXVoice.Volume(actor),style={flexGrow=1}};
                    var percent=new Label{name="percent",style={minWidth=42}};
                    volume.RegisterValueChangedCallback(e=>{PavXVoice.SetVolume(actor,e.newValue);percent.text=e.newValue+"%";});
                    controls.Add(volume);
                    controls.Add(percent);
#endif
                    card.Add(controls);
                }
                if (Core.IsServer && !compact)
                {
                    var actions = new VisualElement { style = { flexDirection = FlexDirection.Row } };
                    actions.Add(new Button(() => ToggleRole(id)) { name = "role" });
                    actions.Add(new Button(() => Core.SendTeleport(id)) { text = "Share view" });
                    actions.Add(new Button(() => Kick(id)) { text = "Kick" });
                    card.Add(actions);
                    card.Add(new Button(()=>{
                        if(PavXMigration.Selected(id))PavXMigration.Disarm();
                        else PavXMigration.Choose(id);
                    }){name="backupHost"});
                }
                card.AddManipulator(new ContextualMenuManipulator(e =>
                {
                    e.menu.AppendAction("Frame selection",_=>Focus(actor));
                    e.menu.AppendAction(hiddenActors.Contains(actor)?"Show in Scene View":"Hide in Scene View",_=>HideActor(actor,!hiddenActors.Contains(actor)));
                    if(!direct)return;
                    e.menu.AppendAction(Core.FollowId == id ? "Stop following" : "Follow", _ => Follow(id));
                    if (!Core.IsServer) return;
                    e.menu.AppendAction("Share my view", _ => Core.SendTeleport(id));
                    e.menu.AppendAction(PavXGuard.ReadOnly.Contains(id) ? "Allow edits" : "Make viewer", _ => ToggleRole(id));
                    e.menu.AppendAction("Disconnect guest", _ => Kick(id));
                }));
                panel.Add(card);
            }
        }
        int index = compact?0:1;
        if(!compact)
        {
            var allow=panel.Q<Toggle>("allowMigration");
            allow.style.display=!Core.IsServer && Core.Ready?DisplayStyle.Flex:DisplayStyle.None;
            allow.SetValueWithoutNotify(PavXMigration.Allowed);
            allow.SetEnabled(!PavXMigration.Pending);
            var status=panel.Q<Label>("migrationStatus");
            status.text=PavXMigration.Status;
            status.style.display=status.text==""?DisplayStyle.None:DisplayStyle.Flex;
            var transfer=panel.Q<Button>("transferHost");
            transfer.style.display=Core.IsServer && PavXMigration.Armed?DisplayStyle.Flex:DisplayStyle.None;
            transfer.SetEnabled(!PavXMigration.Pending);
            panel.Q<Toggle>("hideSharedGizmos").SetValueWithoutNotify(GizmosHidden);
            panel.Q<Toggle>("hideParticipants")?.SetValueWithoutNotify(Hidden);
        }
        foreach(int actor in actors)
        {
            var card=panel[index++];
            int id=actor<0?Core.Peers.Keys.First():actor;
            bool direct=Core.IsServer || actor<0;
            var info=direct?Core.Peers[id].Info:null;
            bool viewer=Core.IsServer && PavXGuard.ReadOnly.Contains(id);
            card.Q("swatch").style.backgroundColor=direct?new Color(info.R,info.G,info.B):Color.gray;
            var label=card.Q<Label>("peer");
            label.text=direct?info.Nick+(info.IsActive?"":" · Away")+(viewer?" · Viewer":""):remote[actor];
            label.tooltip=label.text;
            label.style.minWidth=0;
            int ms=direct?Ping(id):latency[actor];
            var ping=card.Q<Label>("ping");
            ping.text=$"● {ms} ms";
            ping.style.color=ms<80?new Color(.32f,.9f,.65f):ms<160?new Color(1,.75f,.25f):new Color(1,.4f,.35f);
            if(direct)
            {
                var follow=card.Q<Button>("follow");
                follow.text=Core.FollowId==id?"Unfollow":"Follow";
                follow.SetEnabled(!IsHidden(actor));
            }
            if(!compact)
            {
                var visibility=card.Q<Button>("visibility");
                visibility.text=hiddenActors.Contains(actor)?"Show":"Hide";
                visibility.SetEnabled(!Hidden);
                card.Q<Button>("focus").SetEnabled(PavXSelectionHandler.Target(actor)!=null);
#if UNITY_EDITOR_WIN
                int gain=PavXVoice.Volume(actor);
                card.Q<SliderInt>("volume").SetValueWithoutNotify(gain);
                card.Q<Label>("percent").text=gain+"%";
#endif
            }
            if (Core.IsServer && !compact)
            {
                card.Q<Button>("role").text=viewer?"Allow edits":"Make viewer";
                var backup=card.Q<Button>("backupHost");
                backup.style.display=viewer?DisplayStyle.None:DisplayStyle.Flex;
                backup.text=PavXMigration.Selected(id)?"Remove backup":"Set as backup host";
                backup.SetEnabled(PavXMigration.CanChoose(id));
                backup.tooltip="Guests must enable Allow host migration first. Automatic failover requires a majority.";
            }
        }
    }
}

[Overlay(typeof(SceneView), "PavX Network", true)]
public sealed class PavXSceneOverlay : Overlay
{
    public override VisualElement CreatePanelContent()
    {
        var root = new VisualElement { style = { minWidth = 182, maxWidth = 355 } };
        var open = new Button(PavXNetworkWindow.ShowWindow);
        var list = new ScrollView { style = { maxHeight = 210 } };
        root.Add(open);
        root.Add(list);
        void Tick()
        {
            open.text = "PavX  ·  " + PavXPresence.Status + (PavXNetworkCore.Ready ? "  ·  " + PavXNetworkCore.LocalUser.Nick : "");
            open.enableRichText = false;
            list.style.display = PavXNetworkCore.Ready ? DisplayStyle.Flex : DisplayStyle.None;
            PavXPresence.Roster(list.contentContainer, true);
        }
        Tick();
        root.schedule.Execute(Tick).Every(500);
        return root;
    }
}
