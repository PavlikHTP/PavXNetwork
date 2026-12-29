using System;
using System.Linq;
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
    internal static string Status => PavXLocalTest.Copying ? "Copying" :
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
    static void Follow(int id)
    {
        if (Core.Peers.ContainsKey(id)) Core.FollowId = Core.FollowId == id ? -2 : id;
    }

    static void ToggleRole(int id)
    {
        if (!Core.IsServer || !Core.Peers.ContainsKey(id)) return;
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
        var key = (Core.IsServer ? "H" : "G") + string.Join(",", Core.Peers.Keys);
        if (!Equals(panel.userData, key))
        {
            panel.userData = key;
            panel.Clear();
            if (Core.Peers.Count == 0) panel.Add(new Label("No connected peers"));
            foreach (int id in Core.Peers.Keys)
            {
                var card = new VisualElement();
                if (!compact) card.AddToClassList("card");
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
                row.Add(new VisualElement { name = "swatch", style = { width = 4, height = 15, marginRight = 5 } });
                row.Add(new Label { name = "peer", enableRichText = false, style = { flexGrow = 1, maxWidth = 240, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis } });
                row.Add(new Button(() => Follow(id)) { name = "follow" });
                card.Add(row);
                if (Core.IsServer && !compact)
                {
                    var actions = new VisualElement { style = { flexDirection = FlexDirection.Row } };
                    actions.Add(new Button(() => ToggleRole(id)) { name = "role" });
                    actions.Add(new Button(() => Core.SendTeleport(id)) { text = "Share view" });
                    actions.Add(new Button(() => Kick(id)) { text = "Kick" });
                    card.Add(actions);
                }
                card.AddManipulator(new ContextualMenuManipulator(e =>
                {
                    e.menu.AppendAction(Core.FollowId == id ? "Stop following" : "Follow", _ => Follow(id));
                    if (!Core.IsServer) return;
                    e.menu.AppendAction("Share my view", _ => Core.SendTeleport(id));
                    e.menu.AppendAction(PavXGuard.ReadOnly.Contains(id) ? "Allow edits" : "Make viewer", _ => ToggleRole(id));
                    e.menu.AppendAction("Disconnect guest", _ => Kick(id));
                }));
                panel.Add(card);
            }
        }
        int index = 0;
        foreach (var pair in Core.Peers)
        {
            var card = panel[index++];
            int id = pair.Key;
            var info = pair.Value.Info;
            bool viewer = PavXGuard.ReadOnly.Contains(id);
            card.Q("swatch").style.backgroundColor = new Color(info.R, info.G, info.B);
            card.Q<Label>("peer").text = info.Nick + (info.IsActive ? "" : " · Away") + (viewer ? " · Viewer" : "") + $"   {Ping(id)} ms";
            card.Q<Button>("follow").text = Core.FollowId == id ? "Unfollow" : "Follow";
            if (Core.IsServer && !compact) card.Q<Button>("role").text = viewer ? "Allow edits" : "Make viewer";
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
