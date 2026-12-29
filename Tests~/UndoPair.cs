using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class UndoPair
{
    static bool host;
    static string dir;
    static double start;
    static int step,reported=-1;
    static void Flag(string name)=>File.WriteAllText(dir+name,"ok");
    static bool Has(string name)=>File.Exists(dir+name);
    static void Edit(UnityEngine.Object target,Action change)
    {
        Undo.IncrementCurrentGroup();
        Undo.RecordObject(target,"Local edit");
        change();
        Undo.FlushUndoRecordObjects();
        Undo.IncrementCurrentGroup();
    }
    public static void Run()
    {
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR");
        if(!Application.isBatchMode || string.IsNullOrEmpty(dir))throw new Exception();
        dir+="/";
        host=Application.dataPath.EndsWith("Host/Assets");
        start=EditorApplication.timeSinceStartup;
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(host)new GameObject("Cube").AddComponent<BoxCollider>();
        EditorSceneManager.SaveScene(scene,"Assets/Undo.unity");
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
            var t=go.transform;
            if(host && step==0 && Has("ready"))
            {
                Selection.activeObject=null;
                Edit(t,()=>t.localPosition=Vector3.right*3);
                step=1;
            }
            if(!host && step==1)
            {
                Flag("ready");
                if(t.position.x!=3)return;
                Edit(box,()=>box.center=Vector3.up*2);
                step=2;
            }
            if(host && step==1 && box.center.y==2)
            {
                Undo.PerformUndo();
                if(t.position.x!=0 || box.center.y!=2)throw new Exception("Independent edit lost");
                step=2;
            }
            if(!host && step==2 && t.position.x==0){Flag("undo");step=3;}
            if(host && step==2 && Has("undo")){Undo.PerformRedo();step=3;}
            if(!host && step==3 && t.position.x==3)
            {
                Edit(t,()=>t.localPosition=Vector3.right*7);
                step=4;
            }
            if(host && step==3 && t.position.x==7)
            {
                Undo.PerformUndo();
                if(t.position.x!=7)throw new Exception("Stale Undo");
                Undo.PerformRedo();
                if(t.position.x!=7)throw new Exception("Stale Redo");
                Edit(box,()=>box.size=Vector3.one*4);
                step=4;
            }
            if(!host && step==4 && box.size.x==4)
            {
                Undo.PerformUndo();
                if(t.position.x!=3)throw new Exception("Guest undo");
                Undo.PerformUndo();
                if(box.center.y!=0 || box.size.x!=4)throw new Exception("Peer field lost");
                step=5;
            }
            if(host && step==4 && t.position.x==3 && box.center.y==0)
            {
                if(box.size.x!=4)throw new Exception("Wrong collider");
                Undo.IncrementCurrentGroup();
                var root=new GameObject("House");
                Undo.RegisterCreatedObjectUndo(root,"Create house");
                Undo.IncrementCurrentGroup();
                PavXHierarchyManager.Mark(root);
                PavXHierarchyManager.CheckHierarchyChanges();
                step=5;
            }
            var house=GameObject.Find("House");
            if(!host && step==5 && house)
            {
                Edit(house.transform,()=>house.transform.position=Vector3.up*5);
                step=6;
            }
            if(host && step==5 && house && house.transform.position.y==5)
            {
                Undo.PerformUndo();
                if(!house || house.transform.position.y!=5)throw new Exception("Lost edited creation");
                Undo.IncrementCurrentGroup();
                Undo.AddComponent<SphereCollider>(go);
                Undo.IncrementCurrentGroup();
                step=6;
            }
            if(!host && step==6 && go.GetComponent<SphereCollider>())
            {
                Undo.PerformUndo();
                if(!go.GetComponent<SphereCollider>() || house.transform.position.y!=0)
                    throw new Exception("Remote component entered guest history");
                Undo.PerformRedo();
                Flag("component");step=7;
            }
            if(host && step==6 && Has("component") && house.transform.position.y==5)
            {
                Undo.PerformUndo();
                if(go.GetComponent<SphereCollider>())throw new Exception("Local component undo");
                step=7;
            }
            if(!host && step==7 && !go.GetComponent<SphereCollider>()){Flag("removed");step=8;}
            if(host && step==7 && Has("removed"))
            {
                Undo.PerformRedo();
                if(!go.GetComponent<SphereCollider>())throw new Exception("Local component redo");
                step=8;
            }
            if(!host && step==8 && go.GetComponent<SphereCollider>())
            {
                Edit(go.GetComponent<SphereCollider>(),()=>go.GetComponent<SphereCollider>().radius=9);
                step=9;
            }
            if(host && step==8 && go.GetComponent<SphereCollider>().radius==9)
            {
                Undo.PerformUndo();
                if(!go.GetComponent<SphereCollider>() || go.GetComponent<SphereCollider>().radius!=9)
                    throw new Exception("Edited component lost");
                Undo.IncrementCurrentGroup();
                Undo.RegisterCompleteObjectUndo(house.transform,"Whole transform");
                house.transform.localScale=Vector3.one*2;
                Undo.IncrementCurrentGroup();
                PavXHierarchyManager.SyncObjectState(house);
                step=9;
            }
            if(!host && step==9 && house.transform.localScale.x==2)
            {
                Edit(house.transform,()=>house.transform.position=Vector3.up*8);
                step=10;
            }
            if(host && step==9 && house.transform.position.y==8)
            {
                Undo.PerformUndo();
                if(!house || house.transform.position.y!=8)throw new Exception("Stale full object");
                Flag("done");step=10;
            }
            if(!Has("done"))return;
            Debug.Log("PASS UndoPair");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);Flag("failed");EditorApplication.Exit(1);}
    }
}
