using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class WorkspaceFour
{
    static readonly string[] users={"Host","Ivan","Alex","Max"};
    static string dir,user;
    static double start;
    static int step;
    static void Flag(string key)=>File.WriteAllText(dir+user+key,"ok");
    static bool All(string key)=>users.All(u=>File.Exists(dir+u+key));
    static string SceneName=>user=="Host"?"MainMenu":user=="Alex"?"Dungeon":"Forest";
    public static void Run()
    {
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR");
        if(!Application.isBatchMode || string.IsNullOrEmpty(dir))throw new Exception();
        dir+="/";
        user=Directory.GetParent(Application.dataPath).Name;
        start=EditorApplication.timeSinceStartup;
        foreach(var name in new[]{"Forest","Dungeon","MainMenu"})
        {
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            new GameObject(name);
            EditorSceneManager.SaveScene(scene,"Assets/"+name+".unity");
        }
        if(user=="Alex" || user=="Max")EditorSceneManager.OpenScene("Assets/"+SceneName+".unity");
        PavXProjectPaths.CreateLocalFolders(PavXTeam.Root);
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n");
        PavXReview.BatchApproval=entries=>true;
        PavXTeam.Configure(true);
        var window=ScriptableObject.CreateInstance<PavXNetworkWindow>();
        typeof(PavXNetworkWindow).GetMethod("CreateGUI",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(window,null);
        var ui=window.rootVisualElement;
        var navigation=ui.Q("navigation").Query<Button>().ToList().Select(b=>b.name);
        if(!navigation.SequenceEqual(new[]{"session","people","project","chat","tools"}) ||
            ui.Q("projectPage").Q<IMGUIContainer>()==null || ui.Q("projectPage").Q("liveList")==null ||
            ui.Q("sessionPage").Q<ListView>("logs")==null || ui.Q("toolsPage").Q("scan")==null ||
            ui.Q("toolGroups").Query<Button>().ToList().Count!=11)throw new Exception("Network Control tabs missing");
        ui.Q<Foldout>("activity").value=true;
        typeof(PavXNetworkWindow).GetMethod("ShowSecondEditor",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(window,null);
        if(!ui.Q<Foldout>("secondEditor").value || ui.Q("toolsPage").style.display.value!=DisplayStyle.Flex ||
            ui.Q("sessionPage").style.display.value!=DisplayStyle.None)throw new Exception("Second Editor shortcut");
        Debug.Log("PASS Network Control navigation");
#if UNITY_EDITOR_WIN
        if(ui.Q("voiceSettings")==null || ui.Q<Button>("rebind")==null || ui.Q<Button>("micTest")==null ||
            PavXVoice.KeyName(0x77)!="F8" || PavXVoice.KeyName(5)!="Mouse 4")throw new Exception("Voice settings");
        PavXVoice.ScanDevices();
        int tail=0;
        var samples=new short[]{20000,-20000};
        if(PavXVoice.Adjust(samples,2,200)<-1 || samples[0]!=32767 || samples[1]!=-32768 ||
            PavXVoice.Gate(-55,-38,ref tail) || !PavXVoice.Gate(-20,-38,ref tail))throw new Exception("Voice gain or threshold");
        for(int i=0;i<15;i++)if(!PavXVoice.Gate(-65,-38,ref tail))throw new Exception("Voice cut off");
        if(PavXVoice.Gate(-65,-38,ref tail) || PavXVoice.Adjust(samples,2,0)>-79 || PavXVoice.Enabled || PavXVoice.Testing)
            throw new Exception("Voice idle");
        Debug.Log("PASS Voice settings");
#endif
        UnityEngine.Object.DestroyImmediate(window);
        if(user=="Host")
        {
            var main=SceneManager.GetActiveScene();
            EditorSceneManager.OpenScene("Assets/Forest.unity",OpenSceneMode.Additive);
            SceneManager.SetActiveScene(main);
            Core.StartHost(0,"WorkspaceTestKey",user,Color.red,4,10,true);
            foreach(var name in users.Skip(1))
            {
                File.WriteAllText(dir+name+".tmp",Core.Manager.LocalPort.ToString());
                File.Move(dir+name+".tmp",dir+name+".port");
            }
            step=1;
        }
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup-start>160)throw new Exception("Timeout "+user+" "+step+" "+PavXTeam.Status);
            if(step==0 && File.Exists(dir+user+".port"))
            {
                string port;
                try{port=File.ReadAllText(dir+user+".port");}catch(IOException){return;}
                Core.JoinSavedScene("127.0.0.1",int.Parse(port),"WorkspaceTestKey",user,Color.blue,true);
                step=1;
            }
            if(step==7 && All("done")){if(user=="Alex" && PavXVoice.Frames!=0)throw new Exception("Voice leak");Debug.Log("PASS WorkspaceFour");EditorApplication.Exit(0);return;}
            if(!Core.Ready || PavXRecovery.Receiving)return;
            if(step==1)
            {
                if(user=="Max")PavXVoice.Subscribe(true);
                Flag("ready");step++;
            }
            if(step==2 && All("ready"))
            {
                if(user=="Ivan")AssetDatabase.OpenAsset(AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Forest.unity"));
                if((user=="Alex" || user=="Max") && (!GameObject.Find(SceneName) || GameObject.Find("MainMenu")))
                    throw new Exception("Initial scene choice ignored");
                step++;
            }
            var active=SceneManager.GetActiveScene();
            if(step==3 && active.GetRootGameObjects().Any(x=>x.name==SceneName) && SceneManager.sceneCount==(user=="Host"?2:1))
            {
                if(PavXPresence.Count!=3)return;
                var controlWindow=EditorWindow.GetWindow<PavXNetworkWindow>();
                var roster=controlWindow.rootVisualElement.Q("roster");
                PavXPresence.Roster(roster);
                var labels=roster.Query<Label>(name:"peer").ToList();
                if(!users.Where(u=>u!=user).All(u=>labels.Any(l=>l.text.StartsWith(u))))return;
                if(roster.Query<Label>(name:"ping").ToList().Count!=3)throw new Exception("Missing ping");
                roster.Q<Toggle>("hideParticipants").value=true;
                if(!PavXPresence.Hidden)throw new Exception("Visibility");
                roster.Q<Toggle>("hideParticipants").value=false;
#if UNITY_EDITOR_WIN
                var sliders=roster.Query<SliderInt>(name:"volume").ToList();
                sliders[0].value=37;
                PavXPresence.Roster(roster);
                if(sliders.Count!=3 || PavXVoice.Volume(user=="Host"?Core.Peers.Keys.First():-1)!=37 || sliders[0].value!=37 || sliders[1].value!=100)throw new Exception("Mix");
#endif
                var selected=active.GetRootGameObjects().First(x=>x.name==SceneName);
                int testActor=int.MaxValue;
                PavXSelectionHandler.UpdateRemoteSelection(testActor,new[]{GlobalIdManager.GetId(selected,Core.LocalUser.Nick)});
                if(PavXSelectionHandler.Target(testActor)!=selected)throw new Exception("Frame target");
                PavXSelectionHandler.UpdateRemoteSelection(testActor,Array.Empty<string>());
                if(PavXSelectionHandler.Target(testActor))throw new Exception("Stale target");
                controlWindow.Close();
                Debug.Log("PASS participant controls");
                Flag("active");step++;
            }
            if(step==4 && All("active"))
            {
                if(user=="Host")
                {
                    EditorSceneManager.CloseScene(SceneManager.GetSceneByPath("Assets/Forest.unity"),true);
                    Flag("closed");
                }
                step++;
            }
            if(step<5 || !File.Exists(dir+"Hostclosed"))return;
            if(step==8)
            {
                if(user=="Host" && !File.ReadAllText("Assets/Forest.unity").Contains("NewTree"))return;
                if(user=="Alex" && !File.ReadAllText("Assets/Dungeon.unity").Contains("DungeonPatch"))return;
                Flag("saved");
                if(!All("saved"))return;
                if(user=="Host")PavXContexts.OpenWorkspace("Assets/Forest.unity");
                step=6;
                return;
            }
            if(step==6)
            {
                if(user=="Host" && (!GameObject.Find("Forest") || GameObject.Find("Forest").transform.position.x!=7 || !GameObject.Find("Forest").transform.Find("NewTree")))return;
                Flag("done");step=7;return;
            }
            if(step!=5)return;
            if(SceneManager.sceneCount!=1)throw new Exception("Unwanted scene "+user);
            if(!active.GetRootGameObjects().Any(x=>x.name==SceneName))throw new Exception("Wrong scene");
            if(user=="Ivan" || user=="Alex")
            {
                var obj=active.GetRootGameObjects().First(x=>x.name==SceneName);
                if(obj.transform.position.x==0)
                {
                    obj.transform.position=Vector3.right*(user=="Ivan"?5:9);
                    PavXHierarchyManager.SyncObjectState(obj);
                    var added=new GameObject(user=="Ivan"?"NewTree":"DungeonPatch");
                    added.transform.SetParent(obj.transform);
                    PavXHierarchyManager.Mark(added);
                    PavXHierarchyManager.CheckHierarchyChanges();
                    if(!PavXContexts.SaveWorkspace(active))throw new Exception("Save failed");
                    if(user=="Ivan")
                    {
                        obj.transform.position=Vector3.right*7;
                        PavXHierarchyManager.SyncObjectState(obj);
                    }
                }
            }
            if(user=="Max" && (!GameObject.Find("Forest").transform.Find("NewTree") || GameObject.Find("Forest").transform.position.x!=7))return;
            if(user=="Host" && (GameObject.Find("Dungeon") || GameObject.Find("Forest")))throw new Exception("Host retained another scene");
            var panel=new VisualElement();
            PavXContexts.Render(panel);
            var names=panel.Query<Label>().ToList().Select(l=>l.text).ToArray();
            if(!names.Any(n=>n.Contains("Ivan") && n.Contains("Max")) || !names.Contains("Alex") || !names.Contains("Host"))return;
            if(user=="Ivan" && !File.Exists(dir+"Ivansent"))
            {
                if(!PavXChat.Post("Привет") || !PavXChat.Post("Check tree",GameObject.Find("Forest")))throw new Exception("Post failed");
                var codec=PavXVoice.Encoder();
                var decoder=Concentus.Structs.OpusDecoder.Create(16000,1);
                var pcm=new short[320];
                for(int i=0;i<320;i++)pcm[i]=(short)(9000*Math.Sin(i*.21));
                var data=new byte[248];
                int n=codec.Encode(pcm,0,320,data,8,240);
                if(decoder.Decode(data,8,n,pcm,0,320,false)!=320 || !pcm.Any(x=>x!=0))throw new Exception("Invalid codec");
                Array.Resize(ref data,n+8);
                PavXVoice.Send(data);
                Flag("sent");
            }
            if(!PavXChat.Log.Any(m=>m.Author=="Ivan" && m.Body=="Привет") ||
                !PavXChat.Log.Any(m=>m.Author=="Ivan" && m.Body=="Check tree" && m.Target!="" &&
                (user!="Max" || GlobalIdManager.GetObject(m.Target)==GameObject.Find("Forest"))) ||
                ((user=="Max" || user=="Host") && PavXVoice.Frames==0))return;
            if(user=="Alex" && PavXVoice.Frames!=0)throw new Exception("Unsubscribed voice");
            Flag("checked");
            if(!All("checked"))return;
            step=8;
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
