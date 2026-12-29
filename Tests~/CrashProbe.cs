using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Core=PavXNetworkCore;

public static class CrashProbe
{
    public static void Run()
    {
        var dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR");
        if(!Application.isBatchMode || string.IsNullOrEmpty(dir))throw new Exception();
        var ready=Path.Combine(dir,"ready");
        if(File.Exists(ready))
        {
            var entries=PavXCrashRecovery.Entries();
            if(entries.Length!=2)throw new Exception("Missing markers");
            foreach(var e in entries)
            {
                var original=EditorSceneManager.OpenScene(e.scene,OpenSceneMode.Single);
                if(original.rootCount!=0)throw new Exception("Original overwritten");
                e.bytes++;
                try{PavXCrashRecovery.OpenCopy(e);throw new Exception("Accepted size mismatch");}
                catch(IOException){}
                e.bytes--;
                var restored=PavXCrashRecovery.OpenCopy(e);
                if(restored.path==original.path || restored.GetRootGameObjects().Single().name!="Draft"+Path.GetFileNameWithoutExtension(e.scene))
                    throw new Exception("Missing draft");
            }
            if(!PavXRecovery.Backup(SceneManager.GetActiveScene(),"auto"))throw new Exception();
            PavXRecovery.Stop();
            if(PavXCrashRecovery.Entries(true).Length!=2)throw new Exception("Wrong clean exit markers");
            Debug.Log("PASS CrashProbe");
            EditorApplication.Exit(0);
            return;
        }
        foreach(string name in new[]{"A","B"})
        {
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,name=="A"?NewSceneMode.Single:NewSceneMode.Additive);
            if(!EditorSceneManager.SaveScene(scene,"Assets/"+name+".unity"))throw new Exception();
            SceneManager.SetActiveScene(scene);
            new GameObject("Draft"+name);
            EditorSceneManager.MarkSceneDirty(scene);
        }
        PavXTeam.Configure(false);
        Core.StartHost(0,"CrashTestKey2026","Host",Color.red,3,1,true);
        PavXRecovery.Tick(EditorApplication.timeSinceStartup+31);
        if(PavXCrashRecovery.Entries(true).Length!=2 || PavXCrashRecovery.Entries().Length!=0)throw new Exception("Autosave failed");
        File.WriteAllText(ready,"ok");
        double deadline=EditorApplication.timeSinceStartup+60;
        EditorApplication.update+=()=>{if(EditorApplication.timeSinceStartup>deadline)EditorApplication.Exit(1);};
    }
}
