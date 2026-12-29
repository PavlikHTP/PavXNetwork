// Batch-only probe. Run in two disposable Unity projects with this file in the PavX Editor assembly.
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class TerrainBench
{
    static bool host;
    static string path;
    static double started;
    static int stage,round;
    static string Tag(string name)=>round+"-"+name;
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
    static void Flag(string name)=>File.WriteAllText(path+Tag(name),"ok");
    static bool Has(string name)=>File.Exists(path+Tag(name));
    public static void Run()
    {
        if(!Application.isBatchMode || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAVX_TEST_DIR")))
            throw new InvalidOperationException("Run only in the isolated test projects.");
        path=Environment.GetEnvironmentVariable("PAVX_TEST_DIR")+"/";
        host=Application.dataPath.EndsWith("Host/Assets");
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(host)
        {
            d=new TerrainData{heightmapResolution=2049,alphamapResolution=64,size=new Vector3(128,100,128)};
            d.SetDetailResolution(2048,32);
            Fixtures();
            var grass=d.detailPrototypes[0];
            d.detailPrototypes=new[]{grass,grass,grass,grass};
            d.SetHeights(0,0,new float[,]{{.25f}});
            AssetDatabase.CreateAsset(d,folder+"/test.asset");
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
            if(EditorApplication.timeSinceStartup-started>240)throw new Exception("Timeout at stage "+stage);
            if(!host && stage==0 && File.Exists(path+"port"))
            {
                if(!PavXTeam.Enabled)Fixtures();
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(path+"port")),"OnlyLocalProbe","Guest",Color.blue,true);
                stage=1;
            }
            if(!Core.Ready || Core.Peers.Count==0)return;
            var t=UnityEngine.Object.FindFirstObjectByType<Terrain>();
            if(!t || !t.terrainData || !PavXTerrain.Ready(GlobalIdManager.GetId(t.gameObject,"probe")))return;
            d=t.terrainData;
            float goal=.42f+.04f*round;
            if(stage<2)
            {
                Flag(host?"host":"guest");
                if(!Has(host?"guest":"host"))return;
                stage=2;
                if(host)
                {
                    var heights=new float[2048,2048];
                    heights[0,0]=.25f;
                    for(int i=16;i<2048;i+=64)
                        for(int j=16;j<2048;j+=64)heights[i,j]=goal;
                    File.WriteAllText(path+Tag("start"),System.Diagnostics.Stopwatch.GetTimestamp().ToString());
                    d.SetHeights(0,0,heights);
                    d.SetDetailLayer(2040,2040,3,new int[,]{{1+round}});
                    EditorUtility.SetDirty(d);
                    Debug.Log("UNITY ms "+(1000d*(System.Diagnostics.Stopwatch.GetTimestamp()-long.Parse(File.ReadAllText(path+Tag("start"))))/System.Diagnostics.Stopwatch.Frequency));
                }
            }
            if(!host && Has("start"))
            {
                double Ms()=>1000d*(System.Diagnostics.Stopwatch.GetTimestamp()-long.Parse(File.ReadAllText(path+Tag("start"))))/System.Diagnostics.Stopwatch.Frequency;
                if(!Has("grass") && d.GetDetailLayer(2040,2040,1,1,3)[0,0]==1+round){Debug.Log("GRASS ms "+Ms());Flag("grass");}
                if(!Has("height") && d.GetHeights(2000,2000,1,1)[0,0]>goal-.001f)
                {
                    var h=d.GetHeights(0,0,2048,2048);
                    for(int i=16;i<2048;i+=64)
                        for(int j=16;j<2048;j+=64)if(Math.Abs(h[i,j]-goal)>.001f)return;
                    Debug.Log("HEIGHT ms "+Ms());Flag("height");
                }
            }
            if(Has("grass") && Has("height"))
            {
                Flag(host?"A":"B");
                if(Has(host?"B":"A")){
                    if(++round<4){stage=1;return;}
                    Debug.Log("PASS TerrainBench"); EditorApplication.Exit(0);
                }
            }
        }
        catch(Exception ex){Debug.LogException(ex); EditorApplication.Exit(1);}
    }
}
