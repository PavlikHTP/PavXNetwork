// Batch-only probe. Run in two disposable Unity projects with this file in the PavX Editor assembly.
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class TerrainPair
{
    static bool host;
    static string path;
    static double started;
    static int stage;
    static TerrainData d;
    static double after;
    static string folder;
    static void Fixtures()
    {
        folder="Assets/Probe"+new DirectoryInfo(path.TrimEnd('/')).Name;
        if(host)
        {
            AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
            var cube=GameObject.CreatePrimitive(PrimitiveType.Cube);
            var prefab=PrefabUtility.SaveAsPrefabAsset(cube,folder+"/Tree.prefab");
            UnityEngine.Object.DestroyImmediate(cube);
            var tex=new Texture2D(8,8);
            AssetDatabase.CreateAsset(tex,folder+"/Grass.asset");
            var layers=new TerrainLayer[2];
            for(int i=0;i<2;i++)
            {
                layers[i]=new TerrainLayer{diffuseTexture=tex};
                AssetDatabase.CreateAsset(layers[i],folder+"/Layer"+i+".terrainlayer");
            }
            d.terrainLayers=layers;
            d.treePrototypes=new[]{new TreePrototype{prefab=prefab}};
            d.detailPrototypes=new[]{new DetailPrototype{prototypeTexture=tex,renderMode=DetailRenderMode.GrassBillboard}};
            AssetDatabase.SaveAssets();
            foreach(string file in Directory.GetFiles(folder))File.Copy(file,path+Path.GetFileName(file));
        }
        else
        {
            Directory.CreateDirectory(folder);
            foreach(string file in Directory.GetFiles(path))
                if(file.EndsWith(".asset") || file.EndsWith(".meta") || file.EndsWith(".prefab") || file.EndsWith(".terrainlayer"))
                    File.Copy(file,folder+"/"+Path.GetFileName(file));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }
    }
    static void Flag(string name)=>File.WriteAllText(path+name,"ok");
    static bool Has(string name)=>File.Exists(path+name);
    public static void Run()
    {
        if(!Application.isBatchMode || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAVX_TEST_DIR")))
            throw new InvalidOperationException("Run only in the isolated test projects.");
        path=Environment.GetEnvironmentVariable("PAVX_TEST_DIR")+"/";
        host=Application.dataPath.EndsWith("Host/Assets");
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(host)
        {
            d=new TerrainData{heightmapResolution=129,alphamapResolution=64,size=new Vector3(128,100,128)};
            d.SetDetailResolution(520,8);
            Fixtures();
            d.SetHeights(0,0,new float[,]{{.25f}});
            AssetDatabase.CreateAsset(d,"Assets/test.asset");
            Terrain.CreateTerrainGameObject(d);
        }
        EditorSceneManager.SaveScene(scene,"Assets/test.unity");
        PavXProjectPaths.CreateLocalFolders(PavXTeam.Root);
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n");
        PavXReview.BatchApproval=entries=>true;
        PavXTeam.Configure(Environment.GetEnvironmentVariable("PAVX_TEST_ASSETS")=="1");
        started=EditorApplication.timeSinceStartup;
        if(host)
        {
            Core.StartHost(0,"OnlyLocalProbe","Host",Color.red,1,1,true);
            File.WriteAllText(path+"port.tmp",Core.Manager.LocalPort.ToString());
            File.Move(path+"port.tmp",path+"port");
        }
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup-started>90)throw new Exception("Timeout at stage "+stage);
            if(!host && stage==0 && Has("port"))
            {
                if(!PavXTeam.Enabled)Fixtures();
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(path+"port")),"OnlyLocalProbe","Guest",Color.blue,true);
                stage=1;
            }
            if(!Core.Ready || Core.Peers.Count==0)return;
            var t=UnityEngine.Object.FindFirstObjectByType<Terrain>();
            if(!t || !t.terrainData || !PavXTerrain.Ready(GlobalIdManager.GetId(t.gameObject,"probe")))return;
            d=t.terrainData;
            bool Is(int x,float f)=>Math.Abs(d.GetHeights(x,x,1,1)[0,0]-f)<.001f;
            void Set(int x,float f)=>d.SetHeights(x,x,new float[,]{{f}});
            if(stage<2)
            {
                if(!Is(0,.25f))throw new Exception("Snapshot mismatch");
                Flag(host?"host":"guest");
                if(!Has(host?"guest":"host"))return;
                Set(host?10:100,host?.4f:.6f);
                stage=2;
            }
            if(stage==2 && Is(10,.4f) && Is(100,.6f))
            {
                if(!host)Set(10,.9f);
                else d.SetHoles(40,40,new bool[,]{{false}});
                stage=3;
            }
            if(stage==3 && Is(10,.4f) && Is(100,.6f) && d.IsHole(40,40))
            {
                if(host)
                {
                    d.SetAlphamaps(15,15,new float[,,]{{{0,1}}});
                    d.SetDetailLayer(20,20,0,new int[,]{{1}});
                }
                else d.SetTreeInstances(new[]{new TreeInstance{position=new Vector3(.8f,0,.2f),widthScale=1,heightScale=1,color=Color.white,lightmapColor=Color.white}},false);
                EditorUtility.SetDirty(d);
                stage=4; after=EditorApplication.timeSinceStartup+2;
            }
            if(stage==4 && EditorApplication.timeSinceStartup>after)
            {
                bool paint=d.GetAlphamaps(15,15,1,1)[0,0,1]>.99f;
                bool grass=d.GetDetailLayer(20,20,1,1,0)[0,0]>0;
                Debug.Log($"PROBE {paint} {grass} {d.treeInstanceCount}");
                if(!paint || !grass || d.treeInstanceCount!=1)throw new Exception("Vegetation sync failed");
                if(!host)Set(10,.75f);
                stage=5;
            }
            if(stage==5 && Is(10,.75f))
            {
                if(host)
                {
                    foreach(int actor in Core.Peers.Keys)PavXGuard.ReadOnly.Add(actor);
                    Flag("readonly");
                }
                else if(!Has("readonly"))return;
                else Set(74,.55f);
                after=EditorApplication.timeSinceStartup+.6;
                stage=6;
            }
            if(stage==6 && EditorApplication.timeSinceStartup>after)
            {
                if(!Is(74,0))throw new Exception("Viewer wrote a tile");
                Flag(host?"A":"B");
                if(Has(host?"B":"A")){Debug.Log("PASS TerrainPair"); EditorApplication.Exit(0);}
            }
        }
        catch(Exception ex){Debug.LogException(ex); EditorApplication.Exit(1);}
    }
}
