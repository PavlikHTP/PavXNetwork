using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Core=PavXNetworkCore;
using M=PavXMigration;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class MigrationFour
{
    static string who,dir;
    static double start,next;
    static int step;
    static bool team,dropped,returning;
    static bool Separate=>team && who=="Alex";
    static double singleAt;
    static readonly string[] users={"Host","Ivan","Alex","Max"};
    static bool Has(string name)=>File.Exists(dir+name);
    static void Flag(string name){if(!Has(name))File.WriteAllText(dir+name,"ok");}
    static bool All(string suffix,bool survivors=false)=>users.All(u=>survivors && u=="Ivan" || Has(u+suffix));
    static int Id(string name)=>Core.Peers.First(x=>x.Value.Info.Nick==name).Key;
    static bool Full(string name,int count=3)=>Core.Ready && (Core.IsServer?who==name && Core.Peers.Count==count &&
        Core.Peers.Values.All(p=>p.Info.Nick!="Connecting..."):Core.Peers.Values.Any(p=>p.Info.Nick==name));
    static void Next(){step++;Debug.Log("MIG "+who+" "+step+" "+M.Status);}
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    public static void Run()
    {
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR");
        if(!Application.isBatchMode || string.IsNullOrEmpty(dir))throw new Exception();
        dir+="/";who=Directory.GetParent(Application.dataPath).Name;
        start=EditorApplication.timeSinceStartup;
        team=Environment.GetEnvironmentVariable("PAVX_TEST_SCENE_ONLY")!="1";
        if(team)
        {
            var other=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            new GameObject("Marker");
            new GameObject("Independent");
            EditorSceneManager.SaveScene(other,"Assets/Other.unity");
        }
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        new GameObject("Marker");
        EditorSceneManager.SaveScene(scene,"Assets/Migration.unity");
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n");
        PavXReview.BatchApproval=entries=>true;
        if(Separate)EditorSceneManager.OpenScene("Assets/Other.unity");
        if(who=="Host")File.AppendAllText(".pavxignore","\nAssets/PrivateOriginal/\n");
        PavXTeam.Configure(team);
        PavXLogManager.OnLogAdded+=()=>Debug.Log("Session "+PavXLogManager.Logs.Last().msg);
        if(who=="Host")
        {
            Core.StartHost(0,"MigrationPass2026",who,Color.red,4,10,true);
            File.WriteAllText(dir+"tmp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"tmp",dir+"port");
            Next();
        }
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try
        {
            double now=EditorApplication.timeSinceStartup;
            if(Has("failed") || now-start>155)throw new Exception("Timeout or failure "+step+" "+M.Status+" "+PavXTeam.Status);
            if(now>=next){next=now+4;Debug.Log($"WAIT {step} {Core.Ready} peers={Core.Peers.Count} {M.Status} {PavXTeam.Status}");}
            if(step==0 && Has("port"))
            {
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"MigrationPass2026",who,Color.blue,true);
                Next();
            }
            if(step==1 && Full("Host") && PavXPresence.Count==3)
            {
                if(!Core.IsServer)M.Allow(true);
                int actor=Core.IsServer?Id("Ivan"):-1;
                int direct=Core.IsServer?actor:Core.Peers.Keys.First();
                var panel=new VisualElement();
                PavXPresence.Roster(panel);
                Check(panel.Query<Button>("visibility").ToList().Count==3,"Missing visibility controls");
                PavXAvatarManager.UpdateAvatar(direct,new CameraMessage{RW=1});
                PavXPresence.HideActor(actor,true);
                Check(!Core.Peers[direct].AvatarRenderer.enabled && PavXPresence.IsHidden(actor) && !PavXPresence.Hidden,"Hide failed");
                PavXPresence.Hide(true);PavXPresence.Hide(false);
                Check(!Core.Peers[direct].AvatarRenderer.enabled,"Global visibility overrode individual setting");
                PavXPresence.HideActor(actor,false);
                Check(Core.Peers[direct].AvatarRenderer.enabled,"Show failed");
                if(Separate)
                {
                    Check(GameObject.Find("Independent"),"Independent scene unavailable");
                    Change(12);
                }
                Flag(who+"spawned");
                if(Core.IsServer)
                {
                    if(!All("spawned"))return;
                    PavXPresence.ToggleRole(Id("Max"));
                    Check(!M.Choose(Id("Max")),"Viewer elected");
                    Change(23);
                    PavXChat.Post("handoff");
                }
                Next();
            }
            if(step==2 && Full("Host") && Marker(Separate?12:23) && PavXChat.Log.Any(l=>l.Body=="handoff"))
            {
                Flag(who+"ready");
                if(Core.IsServer && (!All("ready") || !M.Choose(Id("Ivan"))))return;
                Next();
            }
            if(step==3 && M.Armed)
            {
                Flag(who+"armed");
                if(Core.IsServer && (!All("armed") || !M.Transfer()))return;
                Next();
            }
            if(step==4 && Full("Ivan") && PavXPresence.Count==3)
            {
                Check(PavXTeam.Enabled==team && (!team || PavXTeam.Ignored("Assets/PrivateOriginal/a.png")),"Lost host exclusions");
                if(Separate && !returning)
                {
                    Check(GameObject.Find("Independent") && Marker(12),"Lost independent draft on migration");
                    Debug.Log("PASS independent draft");
                    returning=true;
                    PavXContexts.OpenWorkspace("Assets/Migration.unity");
                    return;
                }
                if(Separate && (PavXContexts.InTransit || GameObject.Find("Independent")))return;
                Check(Marker(23),"Scene lost at handoff, x="+GameObject.Find("Marker")?.transform.position.x);
                Check(PavXChat.Log.Any(l=>l.Body=="handoff"),"Chat lost");
                Check(Core.IsServer || PavXGuard.GuestsReadOnly==(who=="Max"),"Role mismatch");
                if(!Core.IsServer)M.Allow(true);
                Flag(who+"handoff");
                if(Core.IsServer)
                {
                    if(!All("handoff"))return;
                    Check(PavXGuard.ReadOnly.SetEquals(new[]{Id("Max")}),"Wrong viewer");
                    Change(47);
                }
                Next();
            }
            if(step==5 && Full("Ivan") && Marker(47))
            {
                Flag(who+"stage2");
                if(Core.IsServer && (!All("stage2") || !M.Choose(Id("Alex"))))return;
                Next();
            }
            if(step==6 && M.Armed)
            {
                step=60;
                Flag(who+"protected");
            }
            if(step==60)
            {
                if(!All("protected"))return;
                if(who=="Max" && !dropped)
                {
                    dropped=true;singleAt=now;
                    Core.Manager.DisconnectPeer(Core.Manager.GetPeerById(Core.Peers.Keys.First()));
                    return;
                }
                Check(!Core.IsServer || who=="Ivan","Split session after single loss");
                if(Core.IsServer && Core.Peers.Count==2)Flag("singleLost");
                if(!Has("singleLost") || !Full("Ivan") || M.Armed || M.Pending || PavXPresence.Count!=3)return;
                if(who=="Max")Check(now-singleAt>1 && PavXGuard.GuestsReadOnly,"Viewer lost on single reconnect");
                Check(Marker(47),"Scene lost after single disconnect");
                if(!Core.IsServer && !Has(who+"back"))M.Allow(true);
                Flag(who+"back");
                if(Core.IsServer && (!All("back") || !M.Choose(Id("Alex"))))return;
                step=61;
            }
            if(step==61 && M.Armed)
            {
                Flag(who+"again");
                if(!All("again"))return;
                if(Core.IsServer)Flag("killIvan");
                step=7;
            }
            if(step==7 && Full("Alex",2) && PavXPresence.Count==2)
            {
                Check(PavXTeam.Enabled==team && (!team || PavXTeam.Ignored("Assets/PrivateOriginal/a.png")),"Lost exclusions on crash");
                if(!Has(who+"after"))Check(Marker(47),"Scene lost on crash");
                Check(Core.IsServer || PavXGuard.GuestsReadOnly==(who=="Max"),"Role lost on crash");
                Flag(who+"after");
                if(!All("after",true))return;
                if(who=="Host")Change(88);
                Next();
            }
            if(step==8 && Marker(88))
            {
                Flag(who+"done");
                if(!All("done",true))return;
                Debug.Log("PASS MigrationFour "+who);
                EditorApplication.Exit(0);
            }
        }
        catch(Exception ex){Debug.LogException(ex);Flag("failed");EditorApplication.Exit(1);}
    }
    static bool Marker(float x)=>GameObject.Find("Marker")?.transform.position.x==x;
    static void Change(float x)
    {
        var go=GameObject.Find("Marker");
        go.transform.position=Vector3.right*x;
        EditorSceneManager.MarkSceneDirty(go.scene);
        PavXHierarchyManager.SyncTransform(go);
    }
}
