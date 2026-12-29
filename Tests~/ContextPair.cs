using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class ContextPair
{
    static bool host;
    static double start;
    static int step;
    static VisualElement panel;
    static Scene extra;
    static string dir,prefab;
    static void Flag(string name)=>File.WriteAllText(dir+name,"ok");
    static bool Has(string name)=>File.Exists(dir+name);
    static void Next(){Debug.Log("STEP "+(++step));}
    public static void Run()
    {
        if(!Application.isBatchMode || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAVX_TEST_DIR")))throw new Exception();
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR")+"/";
        host=Application.dataPath.EndsWith("Host/Assets");
        start=EditorApplication.timeSinceStartup;
        panel=AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/Editor/PavXNetworkWindow.uxml").CloneTree().Q("workspaces");
        if(panel==null)throw new Exception("Workspaces UI missing");
        prefab="Assets/House"+Guid.NewGuid().ToString("N")+".prefab";
        var a=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(host)
        {
            var source=new GameObject("Base");
            var asset=PrefabUtility.SaveAsPrefabAsset(source,"Assets/Base.prefab");
            UnityEngine.Object.DestroyImmediate(source);
            var root=(GameObject)PrefabUtility.InstantiatePrefab(asset);
            root.name="House";
            var nested=(GameObject)PrefabUtility.InstantiatePrefab(asset);
            nested.name="Nested";
            nested.transform.SetParent(root.transform);
            File.Copy("Assets/Base.prefab",dir+"Base.prefab");
            File.Copy("Assets/Base.prefab.meta",dir+"Base.prefab.meta");
            new GameObject("Door").transform.SetParent(root.transform);
            PrefabUtility.SaveAsPrefabAsset(root,prefab);
            UnityEngine.Object.DestroyImmediate(root);
            using(var output=File.AppendText(prefab))
            {
                string comment="#"+new string('x',1022);
                for(int i=0;i<17000;i++)output.WriteLine(comment);
            }
            AssetDatabase.ImportAsset(prefab,ImportAssetOptions.ForceSynchronousImport);
            if(new FileInfo(prefab).Length<=16*1024*1024)throw new Exception("Small test fixture");
            new GameObject("Same");
        }
        EditorSceneManager.SaveScene(a,"Assets/a.unity");
        if(host)
        {
            var b=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            SceneManager.SetActiveScene(b);
            new GameObject("Same");
            EditorSceneManager.SaveScene(b,"Assets/b.unity");
            SceneManager.SetActiveScene(a);
            Core.StartHost(0,"LocalContextTest","Host",Color.red,7,23,true);
            File.WriteAllText(dir+"port.tmp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"port.tmp",dir+"port");
        }
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup-start>100)throw new Exception("Timeout at step "+step);
            if(!host && step==0 && Has("port"))
            {
                File.Copy(dir+"Base.prefab","Assets/Base.prefab");
                File.Copy(dir+"Base.prefab.meta","Assets/Base.prefab.meta");
                AssetDatabase.ImportAsset("Assets/Base.prefab",ImportAssetOptions.ForceSynchronousImport);
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"LocalContextTest","Guest",Color.blue,true);
                Next();
            }
            if(!Core.Ready || Core.Peers.Count==0)return;
            if(Core.SyncIntervalMs!=23 || Core.Manager.UpdateTime!=23 || Core.MaxPeers!=7)
                throw new Exception("Host settings were not applied");
            var scenes=PavXContexts.Scenes.ToArray();
            if(scenes.Length<2)return;
            GameObject Find(int i)=>scenes[i].GetRootGameObjects().FirstOrDefault(o=>o.name=="Same");
            if(step<2)
            {
                if(!Find(0)||!Find(1))return;
                if(!host)PavXContexts.Activate(PavXContexts.Id(Find(1)));
                var target=Find(host?0:1);
                target.transform.position=Vector3.right*(host?10:20);
                PavXHierarchyManager.SyncObjectState(target);
                step=1;Next();
            }
            if(step==2)
            {
                if(Find(0).transform.position.x!=10 || Find(1).transform.position.x!=20)return;
                PavXContexts.Render(panel);
                var rows=panel.Children().Where(e=>e.ClassListContains("card")).ToArray();
                if(rows.Length<2 || !(rows[1].ElementAt(1) is Label b) || b.text!="Guest")return;
                if(host && (!(rows[0].ElementAt(1) is Label a) || a.text!="Host"))return;
                if(host)PrefabStageUtility.OpenPrefab(prefab);
                else
                {
                    if(PavXContexts.SharedPrefab==null)return;
                    PavXContexts.Activate(PavXContexts.SharedPrefab);
                }
                Next();return;
            }
            if(step>=6)
            {
                if(step==6)
                {
                    if(!host)
                    {
                        if(!Has("background"))return;
                        var active=PrefabStageUtility.GetCurrentPrefabStage();
                        var win=active.prefabContentsRoot.transform.Find("Window");
                        win.localPosition=Vector3.up*7;
                        PavXHierarchyManager.SyncObjectState(win.gameObject);
                        Next();return;
                    }
                    var room=PavXContexts.SceneFor(PavXContexts.SharedPrefab);
                    if(!room.IsValid())throw new Exception("Host context dropped");
                    var window=room.GetRootGameObjects().SelectMany(o=>o.GetComponentsInChildren<Transform>()).FirstOrDefault(t=>t.name=="Window");
                    if(!window || window.localPosition.y!=7)return;
                    PavXContexts.SaveShared(PavXContexts.SharedPrefab);
                    var saved=AssetDatabase.LoadAssetAtPath<GameObject>(prefab);
                    if(saved.transform.Find("Window").localPosition.y!=7 || saved.GetComponentInChildren<PavXIdentity>())throw new Exception("Host save failed");
                    if(PrefabUtility.GetPrefabAssetType(saved)!=PrefabAssetType.Variant ||
                        !PrefabUtility.GetCorrespondingObjectFromSource(saved.transform.Find("Nested").gameObject))
                        throw new Exception("Prefab links lost");
                    extra=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
                    SceneManager.SetActiveScene(extra);
                    new GameObject("Third");
                    EditorSceneManager.SaveScene(extra,"Assets/third.unity");
                    Next();return;
                }
                if(step==7)
                {
                    if(scenes.Length!=3 || !scenes[2].GetRootGameObjects().Any(o=>o.name=="Third"))return;
                    if(!host)Flag("third");
                    else
                    {
                        if(!Has("third"))return;
                        EditorSceneManager.CloseScene(extra,true);
                    }
                    Next();return;
                }
                if(step==8 && scenes.Length==2)
                {
                    if(!Find(0)||!Find(1))throw new Exception("Scene close leaked");
                    Flag(host?"a":"b");
                    if(!Has(host?"b":"a"))return;
                    Debug.Log("PASS ContextPair");EditorApplication.Exit(0);
                }
                return;
            }
            var stage=PrefabStageUtility.GetCurrentPrefabStage();
            if(stage==null || !PavXContexts.InPrefab(stage.prefabContentsRoot))return;
            var root=stage.prefabContentsRoot;
            if(root.GetComponentInChildren<PavXIdentity>())throw new Exception("Prefab identity leak");
            var door=root.transform.Find("Door");
            if(step==3)
            {
                if(!host)
                {
                    var received=new FileInfo(stage.assetPath).Length;
                    Debug.Log("Received prefab bytes "+received);
                    if(received<=16*1024*1024)throw new Exception("Snapshot below former limit");
                    if(Directory.GetFiles("Library","PavX-*.tmp").Length!=0)throw new Exception("Snapshot temp file leaked");
                    door.localPosition=Vector3.up*3;
                    PavXHierarchyManager.SyncObjectState(door.gameObject);
                }
                Next();
            }
            if(step==4 && door.localPosition.y==3)
            {
                if(host)
                {
                    var child=new GameObject("Window");
                    child.transform.SetParent(root.transform,false);
                    PavXHierarchyManager.Mark(child);PavXHierarchyManager.CheckHierarchyChanges();
                }
                Next();
            }
            if(step==5 && root.transform.Find("Window"))
            {
                if(!host)Flag("joined");
                if(host && !Has("joined"))return;
                if(host)
                {
                    int guest=Core.Peers.Keys.Single();
                    string lockId=GlobalIdManager.GetId(door.gameObject,Core.LocalUser.Nick);
                    PavXSession.Select(guest,new[]{lockId});
                    if(PavXSession.Allow(-1,lockId))throw new Exception("Missing lock");
                    PrefabUtility.SaveAsPrefabAsset(root,prefab);
                    StageUtility.GoToMainStage();
                    if(PavXSession.Allow(-1,lockId) || !PavXSession.Allow(guest,lockId))
                        throw new Exception("Lock lost on background transition");
                    Flag("background");
                }
                Next();
            }
        }
        catch(Exception ex){Debug.LogException(ex);EditorApplication.Exit(1);}
    }
}
