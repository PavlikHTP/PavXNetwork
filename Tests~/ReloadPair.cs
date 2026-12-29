using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class ReloadPair
{
    static string dir;
    static bool host,dialed;
    const string Key="PavX.ReloadPair";
    public static void Run()
    {
        if(!Application.isBatchMode || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAVX_TEST_DIR")))throw new Exception();
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        new GameObject("Example");
        EditorSceneManager.SaveScene(scene,"Assets/test.unity");
        PavXProjectPaths.CreateLocalFolders(PavXTeam.Root);
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n");
        SessionState.SetFloat(Key,(float)EditorApplication.timeSinceStartup);
        Start();
        PavXTeam.Configure(true);
        if(host)
        {
            Core.StartHost(0,"ReloadTestPassword","Host",Color.red,1,1,true);
            File.WriteAllText(dir+"port.tmp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"port.tmp",dir+"port");
        }
    }
    [InitializeOnLoadMethod]
    static void Reload()
    {
        if(!Application.isBatchMode || SessionState.GetFloat(Key,-1)<0)return;
        dialed=true;
        Start();
        File.WriteAllText(dir+"compiled","ok");
    }
    static void Start()
    {
        host=Application.dataPath.EndsWith("Host/Assets");
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR")+"/";
        PavXReview.BatchApproval=entries=>{
            File.WriteAllLines(dir+"approved",entries);
            return true;
        };
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup-SessionState.GetFloat(Key,-1)>130)
                throw new Exception("Reload timeout "+PavXTeam.Status+" "+Core.Ready);
            if(!host && !dialed && File.Exists(dir+"port"))
            {
                dialed=true;
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"ReloadTestPassword","Guest",Color.blue,true);
            }
            if(!host && Core.Ready && File.Exists(dir+"compiled") && File.Exists(dir+"approved") &&
                Type.GetType("PavXExampleScript, Assembly-CSharp")!=null &&
                UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Any(p=>p.name=="com.example.pavxprobe"))
                File.WriteAllText(dir+"done","ok");
            if(!File.Exists(dir+"done"))return;
            Core.Stop();
            SessionState.EraseFloat(Key);
            Debug.Log("PASS ReloadPair");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
