using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Core=PavXNetworkCore;
using M=PavXMigration;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static partial class IslandDemo
{
    static readonly string[] names={"Pavel","Ivan","Alex","Max"};
    static string dir,who;
    static int me,f,phase;
    static double start;
    static Camera cam;
    static Material mat;
    static Texture2D pixels;
    static CommandBuffer draw;
    static readonly List<Mesh> shapes=new();
    static readonly List<Vector3> pos=new();
    static readonly List<string> labels=new();
    static readonly List<Vector3> v=new();
    static readonly List<Color> colors=new();
    static readonly List<int> indices=new();
    static Color C(string hex){ColorUtility.TryParseHtmlString("#"+hex,out var c);return c;}
    static void Tri(Vector3 a,Vector3 b,Vector3 c,string col)
    {
        foreach(var p in new[]{a,b,c}){indices.Add(v.Count);v.Add(p);colors.Add(C(col));}
    }
    static void Ring(float x,float y,float z,float r,float top,float h,string col,int n=9,float depth=1)
    {
        Vector3 P(int i,float radius,float height){
            float t=(i+.5f)*Mathf.PI*2/n;
            return new Vector3(x+Mathf.Cos(t)*radius,y+height,z+Mathf.Sin(t)*radius*depth);
        }
        for(int i=0;i<n;i++){
            var a=P(i,r,0);var b=P(i+1,r,0);var c=P(i,top,h);var d=P(i+1,top,h);
            Tri(a,c,b,col);Tri(c,d,b,col);Tri(c,P(i,0,h),d,col);
        }
    }
    static void Box(float x,float y,float z,float w,float h,float d,string col)=>Ring(x,y,z,w*.707107f,w*.707107f,h,col,4,d/w);
    static void Finish(string name,float x,float y,float z)
    {
        Mesh mesh=new Mesh{hideFlags=HideFlags.HideAndDontSave};mesh.SetVertices(v);mesh.SetColors(colors);mesh.SetTriangles(indices,0);mesh.RecalculateNormals();
        labels.Add(name);pos.Add(new Vector3(x,y,z));shapes.Add(mesh);
        v.Clear();colors.Clear();indices.Clear();
    }
    static void Build()
    {
        Ring(0,-1.7f,0,6.6f,6.6f,.05f,"028699",12,.8f);
        Ring(0,-1.6f,0,5.7f,5.95f,.97f,"455468",12,.8f);
        Ring(0,-.63f,0,5.95f,5.85f,.42f,"DCAF68",12,.8f);
        Ring(0,-.21f,0,5.85f,5.7f,.21f,"99D565",12,.8f);
        var rand=new System.Random(77);
        for(int j=0;j<110;j++){
            float x=(float)rand.NextDouble()*23-11,z=(float)rand.NextDouble()*15-7;
            if(x*x+z*z*1.6f>40)Box(x,-1.71f,z,.13f+j%7*.09f,.02f,.045f,"45D7CE");
            else if(x*x+z*z*1.6f<28)Ring(x,0,z,.13f,.06f,.12f,"70B94D",5);
        }
        for(int j=0;j<10;j++)Ring(.1f+j*.14f,.01f,-.35f-j*.41f,.4f,.4f,.04f,"FFD686",7);
        Finish("Island",0,0,0);
        for(int k=0;k<12;k++){
            float t=k*2.7f;
            float x=Mathf.Cos(t)*(3.4f+k%3*.65f),z=Mathf.Sin(t)*3.2f;
            if(z<0 && x>0)x+=1;
            if(z < -1.5f && x < 0)x-=1.4f;
            float h=.74f+k%4*.18f;
            Ring(0,.01f,0,.68f,.65f,.015f,"588F4B");
            Ring(0,0,0,.16f,.12f,h,"764221");
            for(int j=0;j<3;j++)Ring(0,(.38f+j*.48f)*h,0,(.8f-j*.14f)*h,0,1.22f*h,new[]{"087163","059B68","37D27C"}[j],7);
            Finish("Pine "+k,x,0,z);
        }
        for(int k=0;k<4;k++){
            Ring(0,0,0,1.38f,.19f,1.25f+k*.32f,"677B89",7);
            Ring(0,.85f+k*.24f,0,.64f,0,.67f,"DCF6F1",7);
            Finish("Cliff "+k,-3.6f+2.25f*k,0,2.7f);
        }
        for(int k=0;k<2;k++){
            Box(0,0,0,1.75f,1.24f,1.55f,"FFE2AB");
            Ring(0,1.24f,0,1.64f,.35f,.86f,k==0?"E95332":"007687",4);
            Box(.5f,1.7f,.3f,.23f,.58f,.26f,"844436");
            Box(-.38f,0,-.79f,.42f,.9f,.06f,"663528");
            foreach(int i in new[]{-1,1})Box(.89f*i,.46f,0,.05f,.53f,.68f,"FFBF40");
            Box(.38f,.48f,-.79f,.45f,.5f,.06f,"FFBC35");
            Finish("Cabin "+k,k==0?-2:2.55f,0,k==0?-1.35f:.1f);
        }
        for(int j=0;j<10;j++)Box(0,0,-j*.34f,1.17f,.17f,.31f,"CE8547");
        foreach(float x in new[]{-.53f,.53f})foreach(float z in new[]{0,-1.5f,-3})Ring(x,-1.82f,z,.1f,.1f,2.28f,"915E38");
        Finish("Pier",1.3f,-.2f,-4);
        for(int k=0;k<5;k++)Ring(0,k*.8f,0,.97f-k*.08f,.89f-k*.08f,.8f,k%2==0?"FFF6DC":"FF4936");
        Ring(0,4,0,.98f,.98f,.25f,"293640");
        Ring(0,4.25f,0,.61f,.61f,.92f,"FFE058");
        for(int j=0;j<6;j++)Ring(.62f*Mathf.Cos(j*1.047f),4.25f,.62f*Mathf.Sin(j*1.047f),.047f,.047f,.92f,"243042",5);
        Ring(0,5.17f,0,.98f,0,.94f,"FF4030");
        Ring(0,6,0,.05f,.05f,.62f,"243042");
        Box(.37f,6.18f,0,.7f,.38f,.04f,"FF4030");
        Finish("Lighthouse",0,0,.45f);
        for(int k=0;k<3;k++){
            Ring(0,0,0,.51f,.72f,.33f,"FF7543",7,.51f);
            Ring(0,.33f,0,.035f,.035f,1.34f,"FFE4A9");
            Tri(new Vector3(0,.45f,0),new Vector3(.65f,.45f,0),new Vector3(0,1.7f,0),"FFFADE");
            Tri(new Vector3(0,.45f,0),new Vector3(-.5f,.45f,0),new Vector3(0,1.36f,0),"FFCB49");
            Finish("Skiff "+k,k==0?-5:k==1?4:-2,-1.7f,k==2?-6:-4.6f);
        }
    }
    static bool Has(string file)=>File.Exists(dir+file);
    static void Flag(string file){if(!Has(file))File.WriteAllText(dir+file,"1");}
    static bool All(string suffix,int from=0)=>names.Skip(from).All(n=>Has(n+suffix));
    public static void Run()
    {
        dir=Environment.GetEnvironmentVariable("PAVX_DEMO");
        who=Directory.GetParent(Application.dataPath).Name;me=Array.IndexOf(names,who);
        if(!Application.isBatchMode || me<0 || string.IsNullOrEmpty(dir) || !Directory.Exists("frames"))throw new Exception();
        dir+="/";start=EditorApplication.timeSinceStartup;
        Build();
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(me==0)for(int i=0;i<labels.Count;i++){
            var t=new GameObject(labels[i]).transform;t.position=pos[i];t.localScale=Vector3.one*(i==0?1:.001f);
        }
        EditorSceneManager.SaveScene(scene,"Assets/Beacon.unity");
        SetupCamera();
        StartNetwork();
    }
    static void SetupCamera(){
        var obj=new GameObject("Capture"){hideFlags=HideFlags.HideAndDontSave};
        cam=obj.AddComponent<Camera>();cam.enabled=false;cam.cullingMask=0;
        cam.orthographic=true;cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=C("086B89");
        cam.targetTexture=new RenderTexture(960,540,24){antiAliasing=4,hideFlags=HideFlags.HideAndDontSave};
        pixels=new Texture2D(960,540,TextureFormat.RGB24,false){hideFlags=HideFlags.HideAndDontSave};
        draw=new CommandBuffer();cam.AddCommandBuffer(CameraEvent.AfterEverything,draw);
        mat=new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Island.shader")){hideFlags=HideFlags.HideAndDontSave};
    }
    static void StartNetwork(){
        PavXTeam.Configure(false);
        PavXLogManager.OnLogAdded+=()=>Debug.Log("DEMO "+PavXLogManager.Logs.Last().msg);
        if(me==0){
            Core.StartHost(0,"IslandDemoLocal26",who,Color.cyan,4,5,true);
            File.WriteAllText(dir+"temp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"temp",dir+"port");phase=1;
        }
        EditorApplication.update+=Tick;
    }
    static void Tick()
    {
        try{
            if(Has("failed") || EditorApplication.timeSinceStartup-start>360)throw new Exception("Timeout or peer failure");
            if(phase==0 && Has("port")){
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"IslandDemoLocal26",who,Color.yellow,true);
                phase=1;
            }
            if(!Core.Ready || !GameObject.Find("Island"))return;
            if(phase==1 && PavXPresence.Count==3){
                if(me!=0)M.Allow(true);
                Flag(who+"ready");phase=2;
            }
            if(phase==2 && All("ready")){
                if(me==0 && !M.Choose(Core.Peers.First(p=>p.Value.Info.Nick=="Ivan").Key))return;
                phase=3;
            }
            if(phase==3 && M.Armed){Flag(who+"armed");phase=4;}
            if(phase<4 || !All("armed"))return;
            if(f==288){
                if(!All("287"))return;
                if(!labels.Skip(1).Take(20).All(n=>GameObject.Find(n).transform.localScale.x>.999f))return;
                Flag(who+"settled");
                if(All("settled"))Flag("cut");
                if(me==0 || PavXPresence.Count!=2 || (me==1?!Core.IsServer:!Core.Peers.Values.Any(p=>p.Info.Nick=="Ivan")))return;
                Flag(who+"resumed");if(!All("resumed",1))return;
                Debug.Log("PASS migration "+who);
            }
            if(f>=432){
                if(!labels.Skip(1).All(n=>GameObject.Find(n).transform.localScale.x>.999f))return;
                Flag(who+"done");if(!All("done",1))return;
                Debug.Log("PASS IslandDemo "+who);EditorApplication.Exit(0);return;
            }
            if(f>0 && !All((f-1).ToString(),f>288?1:0))return;
            if(f%48==0)Debug.Log("FRAME "+f);
            for(int i=1;i<labels.Count;i++){
                int owner=i<=12?0:i<=16?1:i<=18?2:i<=20?3:i-20;
                if(owner!=me)continue;
                int at=i<=12?15+i*8:i<=16?68+(i-13)*17:i<=18?130+(i-17)*24:i==19?181:i==20?209:301+(i-21)*23;
                if(f<at || f>at+38)continue;
                var go=GameObject.Find(labels[i]);var t=go.transform;
                float k=Mathf.SmoothStep(0,1,(f-at)/38f);
                t.localScale=Vector3.one*Mathf.Lerp(.001f,1,k);
                t.position=pos[i]+Vector3.up*(1-k)*1.6f;
                t.rotation=Quaternion.Euler(0,(1-k)*55,0);
                PavXHierarchyManager.SyncTransform(go);
            }
            Capture();Flag(who+f);f++;
        }catch(Exception e){Debug.LogException(e);Flag("failed");EditorApplication.Exit(1);}
    }
    static void Capture()
    {
        if(!cam)SetupCamera();
        float a=f/431f;
        cam.orthographicSize=7.25f-.35f*Mathf.Sin(a*3.14f);
        cam.transform.rotation=Quaternion.Euler(new[]{32,48,26,38}[me],new[]{-55,24,110,197}[me]+a*40,0);
        cam.transform.position=Vector3.up*1.52f-cam.transform.forward*30;
        draw.Clear();
        draw.ClearRenderTarget(true,true,cam.backgroundColor);
        for(int i=0;i<labels.Count;i++)draw.DrawMesh(shapes[i],GameObject.Find(labels[i]).transform.localToWorldMatrix,mat);
        cam.Render();
        var prev=RenderTexture.active;RenderTexture.active=cam.targetTexture;
        pixels.ReadPixels(new Rect(0,0,960,540),0,0,false);RenderTexture.active=prev;
        File.WriteAllBytes("frames/"+f+".jpg",pixels.EncodeToJPG(95));
    }
}
