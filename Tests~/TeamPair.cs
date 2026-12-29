using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEngine.UIElements;
using UnityEditor.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class TeamPair
{
    static bool host;
    static string dir;
    static int step;
    static double start,wait;
    const string A="Assets/Note.txt", B="Assets/Moved.txt";
    public static void Run()
    {
        if(!Application.isBatchMode || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAVX_TEST_DIR")))throw new Exception();
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR")+"/";
        host=Application.dataPath.EndsWith("Host/Assets");
        start=EditorApplication.timeSinceStartup;
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        new GameObject("shared");
        if(host)
        {
            var rect=new GameObject("Panel",typeof(RectTransform)).GetComponent<RectTransform>();
            rect.anchorMin=new Vector2(.1f,.2f);rect.anchorMax=new Vector2(.6f,.7f);
            rect.sizeDelta=new Vector2(260,80);rect.anchoredPosition3D=new Vector3(15,35,3);
            RenderSettings.fog=true;
            RenderSettings.fogDensity=.035f;
        }
        EditorSceneManager.SaveScene(scene,"Assets/test.unity");
        PavXProjectPaths.CreateLocalFolders(PavXTeam.Root);
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n"+(host?"Private/\n":""));
        Directory.CreateDirectory("Library/PavX");
        if(!host)File.WriteAllText("Library/PavX/ignore","LocalOnly.txt\n");
        var window=ScriptableObject.CreateInstance<PavXNetworkWindow>();
        typeof(PavXNetworkWindow).GetMethod("CreateGUI",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(window,null);
        var ui=window.rootVisualElement;
        if(!ui.Q<DropdownField>("mode").choices.SequenceEqual(new[]{"Scene Only","Collaborative Project"}) ||
            ui.Q("guests").Query<Toggle>().ToList().Count!=1 || ui.Q<Button>("projectCopy")==null)throw new Exception("Mode controls");
        UnityEngine.Object.DestroyImmediate(window);
        PavXReview.BatchApproval=entries=>entries.All(row=>!row.Contains(".dll") && !row.Contains(".cs\t"));
        PavXTeam.Configure(false);
        if(PavXTeam.Enabled || PavXGuard.AllowScripts)throw new Exception("Scene Only flags");
        PavXTeam.Configure(true);
        if(host)
        {
            AssetDatabase.CreateAsset(new Material(Shader.Find("Standard")),"Assets/Sync.mat");
            File.WriteAllText("Assets/NotSync/Materials/Local.txt","excluded");
            File.WriteAllText(A,"one");
            File.WriteAllText("Assets/LocalOnly.txt","private");
            File.WriteAllText("Assets/Conflict.txt","base");
            Directory.CreateDirectory("Assets/TeamFolder");
            File.WriteAllText("Assets/TeamFolder/Child.txt","hello");
            File.WriteAllText("Assets/Review.bytes","staged");
            Directory.CreateDirectory("Assets/Private");
            File.WriteAllText("Assets/Private/Secret.txt","private");
            AssetDatabase.Refresh();
            File.WriteAllText(dir+"folder",AssetDatabase.AssetPathToGUID("Assets/TeamFolder"));
            File.WriteAllText(dir+"id",AssetDatabase.AssetPathToGUID(A));
            Core.StartHost(0,"AssetTestPassword","Host",Color.red,1,1,true);
            File.WriteAllText(dir+"port.tmp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"port.tmp",dir+"port");
        }
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup-start>90)throw new Exception("Timeout step "+step+" "+PavXTeam.Status);
            if(!host && step==0 && File.Exists(dir+"port"))
            {
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"AssetTestPassword","Guest",Color.blue,true);
                step++;
            }
            if(host && step==0 && File.ReadAllText(A)=="two")
            {
                if(File.ReadAllText("Assets/TeamFolder/Child.txt")!="guest edited")throw new Exception("Missing guest update");
                string err=AssetDatabase.MoveAsset(A,B);
                if(err!="")throw new Exception(err);
                step++;
            }
            if(!host && step==1 && Core.Ready && File.Exists(A))
            {
                if(File.Exists("Assets/NotSync/Materials/Local.txt") || File.Exists("Assets/LocalOnly.txt") || File.Exists("Assets/LocalOnly.txt.meta") || File.Exists("Assets/Private/Secret.txt") || File.ReadAllText(A)!="one")throw new Exception("Invalid download");
                if(AssetDatabase.AssetPathToGUID("Assets/TeamFolder")!=File.ReadAllText(dir+"folder") ||
                    !File.Exists("Assets/TeamFolder/Child.txt") || !File.Exists("Assets/Review.bytes"))throw new Exception("Folder GUID or staged file");
                if(!PavXGuard.AllowScripts || !PavXTeam.Enabled)throw new Exception("Collaborative flags");
                var rect=GameObject.Find("Panel").GetComponent<RectTransform>();
                if(!rect || rect.anchorMin!=new Vector2(.1f,.2f) || rect.sizeDelta!=new Vector2(260,80) ||
                    !RenderSettings.fog || Mathf.Abs(RenderSettings.fogDensity-.035f)>.001f)throw new Exception("UI or fog mismatch");
                rect.pivot=new Vector2(.3f,.6f);
                PavXHierarchyManager.SyncObjectState(rect.gameObject);
                RenderSettings.fogDensity=.063f;
                var mat=AssetDatabase.LoadAssetAtPath<Material>("Assets/Sync.mat");
                Undo.RecordObject(mat,"Change material");
                mat.SetFloat("_Glossiness",.27f);
                EditorUtility.SetDirty(mat);
                File.WriteAllText("Assets/TeamFolder/Child.txt","guest edited");
                File.WriteAllText(A,"two");
                step++;
            }
            if(!host && step==2 && File.Exists(B))
            {
                if(File.Exists(A) || AssetDatabase.AssetPathToGUID(B)!=File.ReadAllText(dir+"id"))throw new Exception("GUID mismatch");
                AssetDatabase.DeleteAsset(B);
                step++;
            }
            if(host && step==1 && !File.Exists(B))
            {
                File.WriteAllText("Assets/Conflict.txt","host");
                File.WriteAllText(dir+"race","ok");
                step++;
            }
            if(!host && step==3 && File.Exists(dir+"race"))
            {
                File.WriteAllText("Assets/Conflict.txt","guest");
                step++;
            }
            if(!host && step==4 && PavXTeam.ReadHistory().Any(x=>x.Contains("Conflict\tAssets/Conflict.txt")))
            {
                if(File.ReadAllText("Assets/Conflict.txt")!="guest")throw new Exception("Overwrote guest conflict");
                File.WriteAllText(dir+"conflict","ok");
                step++;
            }
            if(host && step==2 && File.Exists(dir+"conflict"))
            {
                if(Mathf.Abs(AssetDatabase.LoadAssetAtPath<Material>("Assets/Sync.mat").GetFloat("_Glossiness")-.27f)>.001f)
                    throw new Exception("Material did not auto-save and sync");
                if(GameObject.Find("Panel").GetComponent<RectTransform>().pivot!=new Vector2(.3f,.6f) ||
                    Mathf.Abs(RenderSettings.fogDensity-.063f)>.001f)throw new Exception("Guest layout or fog edit failed");
                PavXCollab.Request("Assets/TeamFolder/Child.txt",true);
                PavXCollab.Toggle("Assets/Sync.mat");
                step=50;
            }
            if(!host && step==5 && !File.Exists(dir+"resolved") && PavXCollab.Editing("Assets/Sync.mat") && PavXCollab.Locked("Assets/TeamFolder/Child.txt"))
            {
                if(!PavXTeam.Timeline().Any(row=>row[1]=="Guest" && row[2]==A))throw new Exception("No guest history");
                var m=AssetDatabase.LoadAssetAtPath<Material>("Assets/Sync.mat");
                m.SetFloat("_Glossiness",.73f);
                EditorUtility.SetDirty(m);
                PavXTeam.resolutions.Single(pair=>pair.Key.EndsWith("Assets/Conflict.txt")).Value(true);
                step=51;
            }
            if(!host && step==51 && File.ReadAllText("Assets/Conflict.txt")=="host")
            {
                File.WriteAllText(dir+"resolved","ok");
                step=5;
            }
            if(host && step==50 && File.Exists(dir+"resolved"))
            {
                if(Mathf.Abs(AssetDatabase.LoadAssetAtPath<Material>("Assets/Sync.mat").GetFloat("_Glossiness")-.73f)>.001f)
                    throw new Exception("Shared material patch failed");
                PavXCollab.Request("Assets/TeamFolder/Child.txt",false);
                PavXCollab.Toggle("Assets/Sync.mat");
                step=2;
                PavXGuard.ReadOnly.Add(Core.Peers.Keys.First());
                wait=EditorApplication.timeSinceStartup+4;
                step++;
            }
            if(host && step==3 && EditorApplication.timeSinceStartup>wait)
            {
                File.WriteAllText(dir+"viewer","ok");
                step++;
            }
            if(!host && step==5 && File.Exists(dir+"viewer"))
            {
                File.WriteAllText("Assets/Viewer.txt","denied");
                wait=EditorApplication.timeSinceStartup+5;
                step++;
            }
            if(!host && step==6 && EditorApplication.timeSinceStartup>wait)File.WriteAllText(dir+"checked","ok");
            if(host && step==4 && File.Exists(dir+"checked"))
            {
                if(File.Exists("Assets/Viewer.txt") || File.ReadAllText("Assets/Conflict.txt")!="host")throw new Exception("Viewer write or conflict");
                File.WriteAllText(dir+"disconnect","ok");
                step++;
            }
            if(!host && step==6 && File.Exists(dir+"disconnect"))
            {
                Core.Stop();
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                File.WriteAllText(dir+"offline","ok");
                step++;
            }
            if(host && step==5 && Core.Peers.Count==0 && File.Exists(dir+"offline"))
            {
                File.WriteAllText("Assets/TeamFolder/Child.txt","updated");
                File.WriteAllText(dir+"rejoin","ok");
                step++;
            }
            if(!host && step==7 && File.Exists(dir+"rejoin"))
            {
                PavXTeam.Configure(true);
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"AssetTestPassword","Guest",Color.blue,true);
                step++;
            }
            if(!host && step==8 && Core.Ready)
            {
                if(File.ReadAllText("Assets/TeamFolder/Child.txt")!="updated" || File.ReadAllText("Assets/Conflict.txt")!="host")
                    throw new Exception("Rejoin failed");
                File.WriteAllText(dir+"done","ok");
            }
            if(!File.Exists(dir+"done"))return;
            Core.Stop();
            if(UnityEngine.Object.FindObjectsByType<PavXIdentity>(FindObjectsSortMode.None).Length!=0)throw new Exception("Identity persisted");
            string row=PavXTeam.ReadHistory().First(s=>s.Contains("\t"+A+"\t"));
            PavXTeam.Restore(A,row.Split('\t')[3]);
            if(File.ReadAllText(A)!="one")throw new Exception("Restore failed");
            string root=PavXTeam.Root;
            PavXTeam.Checkpoint(root).GetAwaiter().GetResult();
            string snapshot=Directory.GetFiles(Path.Combine(PavXTeam.Store(root),"checkpoints"),"*.tsv").Single();
            string dest=dir+(host?"HostCopy":"GuestCopy");
            PavXTeam.Export(root,snapshot,dest).GetAwaiter().GetResult();
            if(File.ReadAllText(Path.Combine(dest,A))!="one" || File.Exists(Path.Combine(dest,"Assets/Private/Secret.txt")) ||
                File.ReadAllText(Path.Combine(dest,"Assets/TeamFolder/Child.txt"))!="updated")throw new Exception("Checkpoint export failed");
            Debug.Log("PASS TeamPair");
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
