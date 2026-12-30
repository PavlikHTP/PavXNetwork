using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Core=PavXNetworkCore;
using M=PavXMigration;

public static partial class IslandDemo
{
    static SceneView view;
    static TerrainData land;
    static readonly string[] palette={"44F5BC","FFB545","E8A6FF","69CFFF"};
    static string prefab="Assets/Models/Beacon.prefab";
    static string secret;
    // Animation keys use the original 15 Hz timeline. Each key interval now has four rendered samples.
    const int Samples=4, Cut=180*Samples, PrefabStart=234*Samples, End=345*Samples;
    static int frame=-1,painted=-1,phaseUI;
    static float TimeKey=>frame/(float)Samples;
    static bool opening;
    static Vector3 brush;
    static string folder="Assets/Models/";
    static GameObject Model(int i,string name)
    {
        var g=new GameObject(name);
        g.AddComponent<MeshFilter>().sharedMesh=shapes[i];
        g.AddComponent<MeshRenderer>().sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>(folder+"Paint.mat");
        return g;
    }
    static void Assets()
    {
        Build();
        Box(0,-1.82f,0,800,.09f,800,"187496");
        Finish("Sea",0,0,0);
        Directory.CreateDirectory(folder);
        AssetDatabase.Refresh();
        AssetDatabase.CreateAsset(new Material(AssetDatabase.LoadAssetAtPath<Shader>(folder+"Island.shader")),folder+"Paint.mat");
        for(int i=0;i<shapes.Count;i++){
            shapes[i].hideFlags=HideFlags.None;
            AssetDatabase.CreateAsset(shapes[i],folder+i+".asset");
            var g=Model(i,labels[i]);g.transform.position=pos[i];
            if(i==20)g.transform.position+=Vector3.left*2.7f;
            if(i==18)g.transform.position+=Vector3.right*.9f;
            if(i==17)g.transform.rotation=Quaternion.Euler(0,75,0);
            if(i==19)g.transform.localScale=Vector3.one*.36f;
        }
        var beacon=Model(20,"Beacon");
        var pine=Model(1,"Spruce");pine.transform.SetParent(beacon.transform);pine.transform.localPosition=new Vector3(-2,0,0);
        var cottage=Model(17,"Keepers house");cottage.transform.SetParent(beacon.transform);cottage.transform.localPosition=new Vector3(2,0,0);
        var rock=Model(14,"Rock");rock.transform.SetParent(beacon.transform);rock.transform.localPosition=new Vector3(-1,0,1.3f);
        PrefabUtility.SaveAsPrefabAsset(beacon,prefab);UnityEngine.Object.DestroyImmediate(beacon);
        land=new TerrainData{heightmapResolution=129,alphamapResolution=64,size=new Vector3(16,6,16)};
        land.SetDetailResolution(64,8);
        var grass=new Texture2D(4,4);grass.SetPixels(Enumerable.Repeat(C("65AA58"),16).ToArray());grass.Apply();
        AssetDatabase.CreateAsset(grass,folder+"Grass.asset");
        var layer=new TerrainLayer{diffuseTexture=grass};
        AssetDatabase.CreateAsset(layer,folder+"Coast.terrainlayer");
        AssetDatabase.CreateAsset(land,folder+"Hills.asset");
        var sand=new Texture2D(4,4);sand.SetPixels(Enumerable.Repeat(C("F8C468"),16).ToArray());sand.Apply();
        AssetDatabase.CreateAsset(sand,folder+"Sand.asset");
        var trail=new TerrainLayer{diffuseTexture=sand};
        AssetDatabase.CreateAsset(trail,folder+"Trail.terrainlayer");
        land.terrainLayers=new[]{layer,trail};
        var terrain=Terrain.CreateTerrainGameObject(land);terrain.transform.position=new Vector3(-8,-1.8f,-8);
        AssetDatabase.SaveAssets();
    }
    public static void Studio()
    {
        dir=Environment.GetEnvironmentVariable("PAVX_DEMO");
        who=Directory.GetParent(Application.dataPath).Name;me=Array.IndexOf(names,who);
        if(me<0 || string.IsNullOrEmpty(dir) || !Directory.Exists("frames") ||
            !string.Equals(Path.GetFullPath(dir+"/"+who),Directory.GetParent(Application.dataPath).FullName,StringComparison.OrdinalIgnoreCase))throw new Exception("Isolated project required");
        dir+="/";secret=Environment.GetEnvironmentVariable("PAVX_DEMO_KEY");
        start=EditorApplication.timeSinceStartup;
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(me==0)Assets();
        EditorSceneManager.SaveScene(scene,"Assets/Beacon.unity");
        view=EditorWindow.GetWindow<SceneView>();view.Focus();
        view.drawGizmos=true;view.sceneLighting=false;view.showGrid=false;
        PavXTeam.Configure(false);
        PavXLogManager.OnLogAdded+=()=>Debug.Log("STUDIO "+PavXLogManager.Logs.Last().msg);
        if(me==0){
            Core.StartHost(0,secret,who,C(palette[0]),4,10,true);
            File.WriteAllText(dir+"temp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"temp",dir+"port");
        }
        SceneView.duringSceneGui+=OnScenePaint;
        EditorApplication.update+=UpdateStudio;
    }
    static void OnScenePaint(SceneView sv)
    {
        if(sv!=view || !Core.Ready || Event.current.type!=EventType.Repaint)return;
        if(TimeKey>=80 && TimeKey<160 && me==1){
            using(new Handles.DrawingScope(C(palette[1])))Handles.DrawWireDisc(brush,Vector3.up,1.42f,3);
        }
        // Do not let the recorder advance on an editor tick without a Scene View repaint.
        if(frame>painted){painted=frame;Flag(who+frame);}
    }
    static void Paint(float n)
    {
        float cx=30+68*n/79.75f;
        int x=Mathf.RoundToInt(cx),z=99;
        var a=land.GetHeights(x-12,z-12,25,25);
        for(int i=0;i<25;i++)for(int j=0;j<25;j++){
            float r=Vector2.Distance(new Vector2(i,j),new Vector2(12,12+cx-x))/12;
            a[i,j]=Mathf.Max(a[i,j],(.51f+.13f*Mathf.Cos(n*.15f))*Mathf.SmoothStep(1,0,r));
        }
        land.SetHeights(x-12,z-12,a);
        float tx=cx*.5f,tz=50+2*Mathf.Sin(n*.12f);
        int px=Mathf.RoundToInt(tx),pz=Mathf.RoundToInt(tz);
        var paint=land.GetAlphamaps(px-2,pz-2,5,5);
        for(int i=0;i<5;i++)for(int j=0;j<5;j++){
            float weight=Mathf.Max(paint[i,j,1],Mathf.Clamp01(2.15f-Vector2.Distance(new Vector2(i,j),new Vector2(2+tz-pz,2+tx-px))));
            paint[i,j,0]=1-weight;paint[i,j,1]=weight;
        }
        land.SetAlphamaps(px-2,pz-2,paint);
        brush=new Vector3((cx-64)/8f,a[12,12]*6-1.78f,(z-64)/8f);
    }
    static void UpdateStudio()
    {
        try{
            if(EditorApplication.timeSinceStartup-start>1200)throw new TimeoutException();
            if(phaseUI==0){
                if(!Has("port"))return;
                if(me!=0){
                    Directory.CreateDirectory(folder);
                    foreach(var path in Directory.GetFiles(dir+"Pavel/"+folder))File.Copy(path,folder+Path.GetFileName(path),true);
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),secret,who,C(palette[me]),true);
                }
                phaseUI=1;
            }
            if(!Core.Ready)return;
            if(phaseUI==1){
                if(PavXPresence.Count!=3)return;
                var terrain=UnityEngine.Object.FindAnyObjectByType<Terrain>();
                if(!terrain || !terrain.terrainData || !PavXTerrain.Ready(GlobalIdManager.GetId(terrain.gameObject,"")))return;
                land=terrain.terrainData;
                if(!view.maximized)view.maximized=true;
                if(me!=0)M.Allow(true);
                Flag(who+"ready");phaseUI=2;
            }
            if(phaseUI==2){
                if(!All("ready"))return;
                if(me==0 && !M.Choose(Core.Peers.First(x=>x.Value.Info.Nick=="Ivan").Key))return;
                phaseUI=3;
            }
            if(phaseUI==3){
                if(!M.Armed)return;
                phaseUI=4;
            }
            if(phaseUI==4 && frame==Cut-1 && Has("lastHostFrame")){
                if(land.GetAlphamaps(32,48,1,1)[0,0,1]<.9f || land.GetHeights(64,99,1,1)[0,0]<.35f || GameObject.Find("Lighthouse").transform.position.x<-.01f)return;
                Flag(who+"terrain");
                if(!All("terrain"))return;
                Selection.activeObject=null;
                Flag("cut");phaseUI=5;
            }
            if(phaseUI==5){
                if(me==0 || PavXPresence.Count!=2 || (me==1?!Core.IsServer:!Core.Peers.Values.Any(p=>p.Info.Nick=="Ivan")))return;
                var terrain=UnityEngine.Object.FindAnyObjectByType<Terrain>();
                if(!terrain || !terrain.terrainData || terrain.terrainData.GetAlphamaps(32,48,1,1)[0,0,1]<.9f || terrain.terrainData.GetHeights(64,99,1,1)[0,0]<.35f)return;
                Flag(who+"resumed");phaseUI=6;
            }
            if(phaseUI==6 && frame==PrefabStart-1 && Has("go"+PrefabStart)){
                if(!opening){
                    if(me==1)PrefabStageUtility.OpenPrefab(prefab);
                    else if(PavXContexts.SharedPrefab!=null)PavXContexts.Activate(PavXContexts.SharedPrefab);
                    else return;
                    opening=true;
                }
                var st=PrefabStageUtility.GetCurrentPrefabStage();
                if(st==null || !PavXContexts.InPrefab(st.prefabContentsRoot))return;
                Flag(who+"stage");if(!All("stage",1))return;
                phaseUI=7;
            }
            if(frame==End-1 && painted==frame){
                var root=PrefabStageUtility.GetCurrentPrefabStage().prefabContentsRoot.transform;
                if(root.Find("Spruce").localScale.x<1.6f || root.Find("Keepers house").localPosition.z> -1.49f ||
                    root.Find("Rock").localPosition.x<.49f)return;
                if(!Has(who+"verified")){Debug.Log("PASS Studio "+who);Flag(who+"verified");}
                if(All("verified",1) && me==1 && !Has("saved")){
                    PrefabUtility.SaveAsPrefabAsset(root.gameObject,prefab,out bool ok);
                    if(!ok || AssetDatabase.LoadAssetAtPath<GameObject>(prefab).transform.Find("Spruce").localScale.x<1.6f)throw new Exception("Prefab save");
                    Flag("saved");
                }
                return;
            }
            if(painted<frame || !Has("go"+(frame+1))){view.Repaint();return;}
            frame++;
            bool stage=phaseUI==7;
            float key=TimeKey;
            if(frame%120==0)Debug.Log("FRAME "+frame);
            view.orthographic=false;
            float hill=stage?0:Mathf.SmoothStep(0,1,(key-52)/48f)*Mathf.SmoothStep(1,0,(key-156)/60f);
            float yaw=new[]{-33,22,-60,35}[me]+(stage?13+(key-234)*.13f:key*.065f);
            if(me==1 || me==3)yaw+=hill*122;
            view.LookAtDirect(stage?Vector3.up*2.5f:Vector3.up*.8f+Vector3.forward*hill*1.8f,
                Quaternion.Euler(stage?22:36+hill*13,yaw,0),stage?4.65f:8.4f-hill*.55f);
            if(key<80){
                var g=GameObject.Find(new[]{"Lighthouse","Pier","Cabin 0","Cabin 1"}[me]);
                if(frame==0){Selection.activeGameObject=g;Tools.current=new[]{Tool.Move,Tool.Scale,Tool.Rotate,Tool.Move}[me];}
                float t=Mathf.SmoothStep(0,1,(key-me*7)/50f);
                if(me==0)g.transform.position=new Vector3(-2.7f*(1-t),0,.45f);
                if(me==1)g.transform.localScale=Vector3.one*Mathf.Lerp(.36f,1,t);
                if(me==2)g.transform.rotation=Quaternion.Euler(0,75*(1-t),0);
                if(me==3)g.transform.position=new Vector3(3.45f-.9f*t,0,.1f);
                PavXHierarchyManager.SyncTransform(g);
            }
            if(frame==80*Samples){Selection.activeObject=null;Core.SendMessage(new SelectionMessage{GlobalIds=Array.Empty<string>()});if(me==1)Selection.activeGameObject=UnityEngine.Object.FindAnyObjectByType<Terrain>().gameObject;}
            if(key>=80 && key<160 && me==1)Paint(key-80);
            if(stage){
                var root=PrefabStageUtility.GetCurrentPrefabStage().prefabContentsRoot.transform;
                var t=root.Find(new[]{"","Spruce","Keepers house","Rock"}[me]);
                if(frame==PrefabStart){Selection.activeGameObject=t.gameObject;Tools.current=me==1?Tool.Scale:Tool.Move;}
                float k=Mathf.SmoothStep(0,1,(key-236-me*6)/62f);
                if(me==1)t.localScale=Vector3.one*(1+.7f*k);
                if(me==2)t.localPosition=new Vector3(2,0,-1.5f*k);
                if(me==3)t.localPosition=new Vector3(-1+1.5f*k,0,1.3f);
                PavXHierarchyManager.SyncTransform(t.gameObject);
            }
            if((key<80 || stage) && frame%(8*Samples)==0 && Selection.activeGameObject is GameObject selected)
                Core.SendMessage(new SelectionMessage{GlobalIds=new[]{GlobalIdManager.GetId(selected,who)}});
            view.Repaint();
        }catch(Exception e){Debug.LogException(e);Flag("failed");EditorApplication.update-=UpdateStudio;}
    }
}
