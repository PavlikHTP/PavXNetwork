using System;
using System.IO;
using UnityEditor;
using UnityEngine.UIElements;
using UnityEditor.SceneManagement;
using UnityEngine;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class GizmoPair
{
    static bool host;
    static string dir;
    static double start;
    static int step,reported=-1;
    static void Flag(string name)=>File.WriteAllText(dir+name,"ok");
    static bool Has(string name)=>File.Exists(dir+name);
    public static void Run()
    {
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR");
        if(!Application.isBatchMode || string.IsNullOrEmpty(dir))throw new Exception();
        dir+="/";
        host=Application.dataPath.EndsWith("Host/Assets");
        start=EditorApplication.timeSinceStartup;
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(host)new GameObject("Cube").AddComponent<BoxCollider>();
        EditorSceneManager.SaveScene(scene,"Assets/Gizmo.unity");
        PavXTeam.Configure(false);
        if(host)
        {
            Core.StartHost(0,"UndoTestKey2026","Host",Color.red,2,1,true);
            File.WriteAllText(dir+"tmp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"tmp",dir+"port");
        }
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try
        {
            if(reported!=step){reported=step;Debug.Log("STEP "+step);}
            if(Has("failed") || EditorApplication.timeSinceStartup-start>65)throw new Exception("Timeout or peer failure at "+step);
            if(!host && step==0 && Has("port"))
            {
                string port;
                try{port=File.ReadAllText(dir+"port");}catch(IOException){return;}
                Core.JoinSavedScene("127.0.0.1",int.Parse(port),"UndoTestKey2026","Guest",Color.green,true);
                step=1;
            }
            if(!Core.Ready)return;
            var go=GameObject.Find("Cube");
            if(!go || !go.TryGetComponent<BoxCollider>(out var box))return;
            if(Core.Peers.Count==0)return;
            var id=GlobalIdManager.GetId(go,Core.LocalUser.Nick);
            if(!host && step==1)
            {
                Core.SendMessage(new SelectionMessage{GlobalIds=new[]{id}});
                PavXSharedGizmos.Publish(go,new PavXSharedGizmos.State{tool=Tool.Rotate,axes=2,local=true});
                step=2;
            }
            if(host && step==0)
            {
                int actor=System.Linq.Enumerable.First(Core.Peers.Keys);
                if(!PavXSharedGizmos.TryGet(actor,out var target,out var state))return;
                if(target!=go || state.tool!=Tool.Rotate || !state.local || state.axes!=2)throw new Exception("Rotate");
                var window=EditorWindow.GetWindow<PavXNetworkWindow>();
                var panel=window.rootVisualElement.Q("roster");
                PavXPresence.Roster(panel);
                var toggle=panel.Q<Toggle>("hideSharedGizmos");
                try
                {
                    toggle.value=true;
                    if(PavXPresence.Hidden || !EditorPrefs.GetBool(PavXPresence.GizmosKey) ||
                        PavXSharedGizmos.TryGet(actor,out _,out _) || !PavXSelectionHandler.IsObjectLocked(go.GetEntityId(),out _))
                        throw new Exception("Local gizmo visibility changed selection or participant state");
                    toggle.value=false;
                    if(!PavXSharedGizmos.TryGet(actor,out _,out _))throw new Exception("Gizmo not restored");
                }
                finally{EditorPrefs.DeleteKey(PavXPresence.GizmosKey);window.Close();}
                PavXPresence.Hide(true);
                if(PavXSharedGizmos.TryGet(actor,out _,out _))throw new Exception("Visibility");
                PavXPresence.Hide(false);
                Flag("rotate");step=1;
            }
            if(!host && step==2 && Has("rotate"))
            {
                Core.SendMessage(new SelectionMessage{GlobalIds=Array.Empty<string>()});
                step=3;
            }
            if(host && step==1 && !PavXSelectionHandler.IsObjectLocked(go.GetEntityId(),out _))
            {
                PavXSession.Select(-1,new[]{id});
                PavXSharedGizmos.Publish(go,new PavXSharedGizmos.State{tool=Tool.Scale,axes=7});
                step=2;
            }
            if(!host && step==3 && PavXSharedGizmos.TryGet(-1,out var selected,out var scale))
            {
                if(selected!=go || scale.tool!=Tool.Scale || scale.axes!=7)throw new Exception("Scale");
                Flag("scale");step=4;
            }
            if(host && step==2 && Has("scale"))
            {
                PavXSharedGizmos.Publish(go,new PavXSharedGizmos.State{tool=Tool.Move,axes=1});
                step=3;
            }
            if(!host && step==4 && PavXSharedGizmos.TryGet(-1,out _,out var move) && move.tool==Tool.Move)
            {
                Flag("move");step=5;
            }
            if(host && step==3 && Has("move"))
            {
                PavXSharedGizmos.Publish(go,new PavXSharedGizmos.State{tool=Tool.Rect,frame=Quaternion.Euler(0,90,0),
                    rectCenter=new Vector2(1,2),halfSize=new Vector3(3,4,0)});
                step=4;
            }
            if(!host && step==5 && PavXSharedGizmos.TryGet(-1,out _,out var rect) && rect.tool==Tool.Rect)
            {
                if(rect.halfSize.y!=4 || rect.rectCenter.x!=1 || Mathf.Abs(rect.frame.y)<.7f)throw new Exception("Rect");
                Flag("rect");step=6;
            }
            if(host && step==4 && Has("rect"))
            {
                PavXSharedGizmos.Publish(go,new PavXSharedGizmos.State{tool=Tool.Transform,axes=4});
                step=5;
            }
            if(!host && step==6 && PavXSharedGizmos.TryGet(-1,out _,out var combined) && combined.tool==Tool.Transform)
            {
                Flag("combined");step=7;
            }
            if(host && step==5 && Has("combined"))
            {
                PavXSharedGizmos.Publish(go,new PavXSharedGizmos.State{tool=Tool.Custom,box=true,
                    frame=Quaternion.identity,halfSize=box.size*.5f,offset=Vector3.up});
                step=6;
            }
            if(!host && step==7 && PavXSharedGizmos.TryGet(-1,out _,out var collider) && collider.box)
            {
                if(collider.halfSize.x!=.5f || collider.offset!=Vector3.up)throw new Exception("Box");
                Flag("done");
            }
            if(!Has("done"))return;
            Debug.Log("PASS GizmoPair");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);Flag("failed");EditorApplication.Exit(1);}
    }
}
