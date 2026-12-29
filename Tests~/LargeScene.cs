using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class LargeScene
{
    static bool host;
    static bool Delta=>Environment.GetEnvironmentVariable("PAVX_LARGE_DELTA")=="1";
    static bool Direct=>Environment.GetEnvironmentVariable("PAVX_LARGE_DIRECT")=="1";
    static string dir;
    static int step;
    static double start,begin,last,gap;
    static bool measuring;
    static double Now=>EditorApplication.timeSinceStartup;
    static string Hash(string[] data)
    {
        using var sha=SHA256.Create();
        foreach(var value in data)
        {
            var bytes=System.Text.Encoding.ASCII.GetBytes(value);
            sha.TransformBlock(bytes,0,bytes.Length,null,0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(),0,0);
        return Convert.ToBase64String(sha.Hash);
    }
    public static void Run()
    {
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR");
        if(!Application.isBatchMode || string.IsNullOrEmpty(dir))throw new Exception();
        dir+="/";
        start=Now;
        host=Application.dataPath.EndsWith("Host/Assets");
        var main=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        new GameObject("Lobby");
        EditorSceneManager.SaveScene(main,!host && Direct?"Assets/Big.unity":"Assets/Lobby.unity");
        PavXProjectPaths.CreateLocalFolders(PavXTeam.Root);
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n");
        PavXReview.BatchApproval=entries=>true;
        PavXTeam.Configure(true);
        if(host)
        {
            var big=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            SceneManager.SetActiveScene(big);
            var go=new GameObject("Saved");
            EditorSceneManager.SaveScene(big,"Assets/Big.unity");
            var payload=go.AddComponent<ScenePayload>();
            payload.chunks=new string[144];
            var bytes=new byte[786432];
            var random=new System.Random(123);
            for(int i=0;i<144;i++)
            {
                if(i%12==0)Array.Clear(bytes,0,bytes.Length);
                else random.NextBytes(bytes);
                payload.chunks[i]=Convert.ToBase64String(bytes);
            }
            File.WriteAllText(dir+"hash",Hash(payload.chunks));
            if(Delta)
            {
                go.name="Initial";
                EditorSceneManager.MarkSceneDirty(big);
                EditorSceneManager.SaveScene(big,"Assets/Big.unity");
            }
            go.name="Unsaved";
            EditorSceneManager.MarkSceneDirty(big);
            SceneManager.SetActiveScene(main);
            Core.StartHost(0,"SceneBenchmarkKey","Host",Color.red,1,1,true);
            File.WriteAllText(dir+"temp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"temp",dir+"port");
        }
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try
        {
            if(!measuring && host && File.Exists(dir+"measure"))measuring=true;
            var tick=Now;
            if(measuring && last>0)gap=Math.Max(gap,tick-last);
            last=tick;
            if(Now-start>290)throw new Exception("Timeout at "+step+" "+PavXTeam.Status);
            if(!host && step==0 && File.Exists(dir+"port"))
            {
                string port;
                try{port=File.ReadAllText(dir+"port");}catch(IOException){return;}
                Core.JoinSavedScene("127.0.0.1",int.Parse(port),"SceneBenchmarkKey","Guest",Color.blue,true);
                begin=Now;
                if(Direct){measuring=true;File.WriteAllText(dir+"measure","start");}
                step=Direct?2:1;
            }
            if(!host && step==1 && Core.Ready)
            {
                begin=Now;
                measuring=true;
                File.WriteAllText(dir+"measure","start");
                PavXContexts.OpenWorkspace("Assets/Big.unity");
                step=Delta?3:2;
            }
            if(!host && step==3 && PavXSnapshotTcp.CanCancel)
            {
                PavXSnapshotTcp.Cancel();
                step=4;
            }
            if(!host && step==4 && !PavXSnapshotTcp.Active && Now-begin>1)
            {
                if(!Core.Ready || !GameObject.Find("Lobby"))throw new Exception("Cancel did not preserve lobby");
                Debug.Log("PASS Cancel");
                PavXContexts.OpenWorkspace("Assets/Big.unity");
                step=2;
            }
            if(!host && step==2 && Core.Ready && !PavXSnapshotTcp.Active && GameObject.Find("Unsaved"))
            {
                var elapsed=Now-begin;
                var file=new FileInfo(SceneManager.GetActiveScene().path);
                var payload=GameObject.Find("Unsaved").GetComponent<ScenePayload>();
                if(file.Length<=128L*1048576 || PavXSnapshotTcp.LastReceived<file.Length ||
                   SceneManager.sceneCount!=1 || !payload || payload.chunks.Length!=144 ||
                   File.ReadAllText(dir+"hash")!=Hash(payload.chunks) ||
                   (Delta?PavXSnapshotTcp.LastReused<128L*1048576:new FileInfo("Assets/Big.unity").Length>1048576))throw new Exception("Scene mismatch");
                Debug.Log($"LARGE bytes={file.Length} elapsed={elapsed:F2}s");
                measuring=false;
                File.WriteAllText(dir+"done","ok");
            }
            if(!File.Exists(dir+"done"))return;
            Debug.Log($"FREEZE host={host} gap={gap:F4}s");
            if(host && !Direct && !Delta)
            {
                var scene=SceneManager.GetSceneByPath("Assets/Lobby.unity");
                double check=Now;
                using var first=PavXContexts.PackScene(scene);
                using var second=PavXContexts.PackScene(scene);
                if(first!=second)throw new Exception("Cache miss on unchanged scene");
                Debug.Log($"CACHE two lookups={(Now-check)*1000:F2}ms");
                GameObject.Find("Lobby").name="Second change";
                EditorSceneManager.MarkSceneDirty(scene);
                using var updated=PavXContexts.PackScene(scene);
                if(updated==second)throw new Exception("Stale scene cache");
                GameObject.Find("Second change").name="Third change";
                EditorSceneManager.MarkSceneDirty(scene);
                using var fresh=PavXContexts.PackScene(scene);
                if(fresh==updated || !File.ReadAllText(fresh.file).Contains("Third change"))throw new Exception("Stale dirty snapshot");
                Debug.Log("PASS Cache invalidation");
            }
            Debug.Log("PASS LargeScene");
            EditorApplication.Exit(0);
        }
        catch(Exception ex){Debug.LogException(ex);EditorApplication.Exit(1);}
    }
}
