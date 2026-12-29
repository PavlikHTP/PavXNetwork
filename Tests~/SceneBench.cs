using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class SceneBench
{
    const int Count=5000;
    static readonly bool[] fast={true,false,true,false,false,true,true};
    static string dir;
    static bool host,dialed;
    static int run;
    static double start,begin;
    static GameObject sample;
    static double Now=>EditorApplication.timeSinceStartup;
    static void Flag(string key)=>File.WriteAllText(dir+key,"ok");
    static bool Has(string key)=>File.Exists(dir+key);
    public static void Run()
    {
        if(!Application.isBatchMode || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAVX_TEST_DIR")))throw new Exception();
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR")+"/";
        host=Application.dataPath.EndsWith("Host/Assets");
        start=Now;
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        PavXProjectPaths.CreateLocalFolders(PavXTeam.Root);
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n");
        PavXReview.BatchApproval=entries=>true;
        if(host)
        {
            Transform parent=null;
            for(int i=0;i<Count;i++)
            {
                var go=new GameObject("Node"+i);
                if(i%100==0)parent=go.transform;
                else go.transform.SetParent(parent,false);
                go.transform.localPosition=new Vector3(i%100,i/100,0);
                if(i%5==0)go.AddComponent<BoxCollider>();
                if(i==2350)sample=go;
            }
            EditorSceneManager.SaveScene(scene,"Assets/Bench.unity");
            Debug.Log("BENCH saved bytes "+new FileInfo("Assets/Bench.unity").Length);
            sample.name="Edited";
            sample.transform.localPosition=new Vector3(7,8,9);
            sample.GetComponent<BoxCollider>().size=new Vector3(3,4,5);
            UnityEngine.Object.DestroyImmediate(GameObject.Find("Node121"));
            var added=new GameObject("Added");
            added.transform.SetParent(sample.transform);
            EditorSceneManager.MarkSceneDirty(scene);
            PavXTeam.Configure(true);
            Core.StartHost(0,"SceneBenchmarkKey","Host",Color.red,1,1,true);
        }
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try
        {
            if(Now-start>150)throw new Exception("Timeout "+run+" "+PavXTeam.Status);
            if(run==fast.Length)
            {
                if(!Has("complete"))return;
                Core.Stop();Debug.Log("PASS SceneBench");EditorApplication.Exit(0);return;
            }
            if(host)
            {
                if(Core.Peers.Count>0)return;
                if(Has("finished"+run)){run++;return;}
                if(Has("port"+run))return;
                PavXSceneDelta.ForceSnapshot=!fast[run];
                File.WriteAllText(dir+"port.tmp",Core.Manager.LocalPort.ToString());
                File.Move(dir+"port.tmp",dir+"port"+run);
                return;
            }
            if(!dialed && Has("port"+run))
            {
                PavXTeam.Configure(true);
                string value;
                try{value=File.ReadAllText(dir+"port"+run);}
                catch(IOException){return;}
                int port=int.Parse(value);
                begin=Now;
                Core.JoinSavedScene("127.0.0.1",port,"SceneBenchmarkKey","Guest",Color.blue,true);
                dialed=true;
            }
            if(!dialed || !Core.Ready)return;
            double end=Now;
            var go=GameObject.Find("Edited");
            Debug.Log($"BENCH run={run} fast={fast[run]} total={(end-begin)*1000:F1} stage={(end-PavXSceneDelta.Started)*1000:F1} bound={PavXSceneDelta.Bound} patch={PavXSceneDelta.Bytes}");
            if(PavXHierarchyManager.Count!=Count || !go || go.transform.localPosition!=new Vector3(7,8,9) ||
                go.GetComponent<BoxCollider>().size!=new Vector3(3,4,5) || !go.transform.Find("Added") ||
                GameObject.Find("Node121") || !GlobalIdManager.IsRegistered(go) ||
                PavXSceneDelta.Bound!=(fast[run]?Count:0))throw new Exception("Scene mismatch");
            Core.Stop();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            Flag("finished"+run);run++;dialed=false;
            if(run==fast.Length)Flag("complete");
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
