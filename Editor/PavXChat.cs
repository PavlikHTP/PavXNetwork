using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using LiteNetLib;
using LiteNetLib.Utils;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXChat
{
    public sealed class Line : INetSerializable
    {
        public string Author {get;set;}="";
        public string Body {get;set;}="";
        public string Target {get;set;}="";
        public string ObjectName {get;set;}="";
        public int Actor {get;set;}
        public void Serialize(NetDataWriter w){w.Put(Actor);w.Put(Author);w.Put(Body);w.Put(Target);w.Put(ObjectName);}
        public void Deserialize(NetDataReader r){Actor=r.GetInt();Author=r.GetString();Body=r.GetString();Target=r.GetString();ObjectName=r.GetString();}
    }
    internal static readonly List<Line> Log=new();
    static readonly Dictionary<int,string> names=new();
    static readonly Dictionary<int,(double start,int count)> limits=new();
    static int revision,unread;
    internal static string Name(int id)=>names.TryGetValue(id,out var name)?name:id<0?"Host":"Guest "+id;
    internal static void Reset(){Log.Clear();names.Clear();limits.Clear();revision++;unread=0;}
    internal static void Close(int id){limits.Remove(id);names.Remove(id);}
    internal static void History(NetPeer peer)
    {
        if(Core.IsServer)foreach(var line in Log)Core.SendToPeer(peer,line);
    }
    static void Add(Line m)
    {
        if(Log.Count>=200)Log.RemoveAt(0);
        Log.Add(m);revision++;unread++;
        names[m.Actor]=m.Author;
        if(m.Target!="")SceneView.RepaintAll();
    }
    internal static bool Post(string text,GameObject target=null)
    {
        if(!Core.Ready || string.IsNullOrWhiteSpace(text) || text.Length>512)return false;
        if(target && (!PavXContexts.Contains(target) || !GlobalIdManager.IsRegistered(target)))return false;
        var line=new Line{Body=text.Trim(),Target=target?GlobalIdManager.GetId(target,""):"",
            ObjectName=target?target.name.Substring(0,Math.Min(80,target.name.Length)):""};
        if(Core.IsServer)Receive(line,null);
        else foreach(int id in Core.Peers.Keys)Core.SendToPeer((NetPeer)Core.Manager.GetPeerById(id),line);
        return true;
    }
    internal static void Receive(Line m,NetPeer peer)
    {
        if(string.IsNullOrWhiteSpace(m.Body) || m.Body.Length>512 || m.ObjectName==null ||
            m.ObjectName.Length>80 || m.Target!="" && !Guid.TryParseExact(m.Target,"D",out _))return;
        int actor=m.Actor;
        string nick=m.Author,label=m.ObjectName;
        if(Core.IsServer)
        {
            actor=peer?.Id??-1;
            nick=peer==null?Core.LocalUser.Nick:Core.Peers[actor].Info.Nick;
            double now=EditorApplication.timeSinceStartup;
            limits.TryGetValue(actor,out var l);
            if(now-l.start>=3)l=(now,0);
            if(peer!=null && l.count>=8)return;
            limits[actor]=(l.start,l.count+1);
            if(m.Target!="")
            {
                var go=GlobalIdManager.GetObject(m.Target);
                if(go)
                {
                    if(peer!=null && !PavXContexts.Subscribed(peer,PavXContexts.Id(go)))return;
                    label=go.name.Substring(0,Math.Min(80,go.name.Length));
                }
                else if(!PavXContexts.RemoteObject(m.Target,actor))return;
            }
        }
        var copy=new Line{Body=m.Body,Actor=actor,Author=nick,Target=m.Target,ObjectName=label};
        Add(copy);
        if(Core.IsServer)foreach(int id in Core.Peers.Keys)
            if(Core.Manager.GetPeerById(id) is NetPeer p)Core.SendToPeer(p,copy);
    }
    internal static void Draw()
    {
        if(Log.Count==0 || Event.current.type!=EventType.Repaint)return;
        var selected=Selection.activeGameObject;
        if(!selected || !GlobalIdManager.IsRegistered(selected))return;
        var id=GlobalIdManager.GetId(selected,"");
        for(int i=Log.Count-1;i>=0;i--)
        {
            var m=Log[i];
            if(m.Target!=id)continue;
            var text=m.Body.Length>90?m.Body.Substring(0,90)+"…":m.Body;
            Handles.Label(selected.transform.position,m.Author+"   "+text,EditorStyles.helpBox);
            return;
        }
    }
    internal static void Bind(VisualElement shell)
    {
        var container=shell.Q("chatPage");
        var page=new VisualElement(){name="chatBody"};
        page.style.flexGrow=1;
        container.Add(page);
        var voice=new Toggle{text="Voice",name="mic",value=PavXVoice.Enabled};
        voice.RegisterValueChangedCallback(e=>PavXVoice.Enable(e.newValue));
        var mute=new Toggle{text="Mute speakers",name="muteAudio",value=PavXVoice.Muted};
        mute.RegisterValueChangedCallback(e=>PavXVoice.Mute(e.newValue));
        var controls=new VisualElement();
        controls.AddToClassList("row");
        controls.style.flexWrap=Wrap.Wrap;
        voice.style.flexShrink=mute.style.flexShrink=0;
        controls.Add(voice);controls.Add(mute);
        page.Add(controls);
        PavXVoice.Settings(container,page,controls);
        page.Add(new Label(){name="voiceState",enableRichText=false});
        var list=new ScrollView(){name="conversation"};
        list.style.flexGrow=1;list.style.flexBasis=0;list.style.minHeight=80;
        page.Add(list);
        var note=new Toggle{text="Comment on selection",name="attach"};
        page.Add(note);
        var input=new TextField(){maxLength=512,name="message"};
        page.Add(input);
        var hint=new Label("Session only · last 200 messages"){name="chatHint"};
        void Send()
        {
            var target=note.value?Selection.activeGameObject:null;
            if(note.value && !target || !Post(input.value,target))
            {hint.text="Join a session, type a message and check the selection.";return;}
            input.value="";input.Focus();hint.text="Session only · last 200 messages";
        }
        input.RegisterCallback<KeyDownEvent>(e=>{
            if(e.keyCode==KeyCode.Return || e.keyCode==KeyCode.KeypadEnter){Send();e.StopPropagation();}
        },TrickleDown.TrickleDown);
        page.Add(new Button(Send){text="Send",name="postChat"});
        page.Add(hint);
    }
    internal static void Refresh(VisualElement shell,bool visible)
    {
        if(visible)unread=0;
        shell.Q<Button>("chat").text=unread>0?"Chat •":"Chat";
        if(!visible){PavXVoice.EndSetup();return;}
        var page=shell.Q("chatPage");
        var mic=page.Q<Toggle>("mic");
        mic.SetValueWithoutNotify(PavXVoice.Enabled);
        var mute=page.Q<Toggle>("muteAudio");
        mute.SetValueWithoutNotify(PavXVoice.Muted);
#if UNITY_EDITOR_WIN
        mic.SetEnabled(Core.Ready);
        mute.SetEnabled(PavXVoice.Enabled);
        page.Q<Label>("voiceState").text=PavXVoice.Status;
#else
        mic.SetEnabled(false);mute.SetEnabled(false);
        page.Q<Label>("voiceState").text="Voice requires Windows";
#endif
        page.Q<Button>("postChat").SetEnabled(Core.Ready);
        var list=page.Q<ScrollView>("conversation");
        if(list.userData is int version && version==revision)return;
        list.userData=revision;list.Clear();
        foreach(var m in Log)
        {
            if(m.Target!="")
            {
                var button=new Button(()=>{
                    var go=GlobalIdManager.GetObject(m.Target);
                    if(!go){page.Q<Label>("chatHint").text="Object unavailable in this workspace.";return;}
                    Selection.activeGameObject=go;
                    SceneView.lastActiveSceneView?.FrameSelected();
                }){text="↗ "+m.ObjectName,enableRichText=false};
                list.Add(button);
            }
            var line=new Label(m.Author+"   "+m.Body){enableRichText=false};
            line.style.whiteSpace=WhiteSpace.Normal;line.style.marginBottom=6;
            list.Add(line);
        }
        list.schedule.Execute(()=>list.scrollOffset=new Vector2(0,list.verticalScroller.highValue));
    }
}
