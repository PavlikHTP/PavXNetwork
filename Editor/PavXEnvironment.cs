using System;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Core=PavXNetworkCore;
using R=UnityEngine.RenderSettings;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXEnvironment
{
    [Serializable] sealed class Layout
    {
        public Vector2 min,max,pivot,size;
        public Vector3 position;
    }
    internal static string Rect(GameObject go)=>go.transform is RectTransform r?
        JsonUtility.ToJson(new Layout{min=r.anchorMin,max=r.anchorMax,pivot=r.pivot,size=r.sizeDelta,position=r.anchoredPosition3D}):"";
    internal static bool ApplyRect(GameObject go,string json)
    {
        if(string.IsNullOrEmpty(json))return false;
        if(json.Length>1024)throw new FormatException("Invalid UI layout");
        var l=JsonUtility.FromJson<Layout>(json);
        if(l==null || !PavXGuard.Finite(l.min.x,l.min.y,l.max.x,l.max.y,l.pivot.x,l.pivot.y,
            l.size.x,l.size.y,l.position.x,l.position.y,l.position.z))throw new FormatException("Invalid UI values");
        var r=go.transform as RectTransform;
        if(!r)r=go.AddComponent<RectTransform>();
        r.anchorMin=l.min;r.anchorMax=l.max;r.pivot=l.pivot;
        r.sizeDelta=l.size;r.anchoredPosition3D=l.position;
        return true;
    }

    [Serializable] sealed class EnvironmentData
    {
        public bool fog;
        public FogMode mode;
        public AmbientMode ambient;
        public DefaultReflectionMode reflection;
        public Color fogColor,sky,equator,ground,subtractive;
        public float density,start,end,intensity,reflectionIntensity,halo,flare,fade;
        public int bounces,resolution;
        public string material,sun,cubemap;
    }
    static string Reference(UnityEngine.Object asset)=>asset?GlobalObjectId.GetGlobalObjectIdSlow(asset).ToString():"";
    static string Capture()=>JsonUtility.ToJson(new EnvironmentData{
        fog=R.fog,mode=R.fogMode,fogColor=R.fogColor,density=R.fogDensity,start=R.fogStartDistance,end=R.fogEndDistance,
        ambient=R.ambientMode,sky=R.ambientSkyColor,equator=R.ambientEquatorColor,ground=R.ambientGroundColor,
        intensity=R.ambientIntensity,subtractive=R.subtractiveShadowColor,material=Reference(R.skybox),
        sun=R.sun?GlobalIdManager.GetId(R.sun.gameObject,""):"",reflection=R.defaultReflectionMode,
        cubemap=Reference(R.customReflectionTexture),resolution=R.defaultReflectionResolution,
        bounces=R.reflectionBounces,reflectionIntensity=R.reflectionIntensity,halo=R.haloStrength,
        flare=R.flareStrength,fade=R.flareFadeSpeed});
    static T Asset<T>(string id) where T:UnityEngine.Object=>
        GlobalObjectId.TryParse(id,out var key)?GlobalObjectId.GlobalObjectIdentifierToObjectSlow(key) as T:null;
    static readonly Dictionary<string,string> last=new();
    static double next;
    internal static void Baseline(string key)=>last[key]=Capture();
    internal static void Reset(){last.Clear();next=0;}
    static void Send(NetPeer peer,string key,string text)=>Core.SendToPeer(peer,
        new PavXContextMessage{Op="environment",Key=key,Text=text});
    static void InScene(Scene scene,Action action)
    {
        var old=SceneManager.GetActiveScene();
        if(old!=scene && !SceneManager.SetActiveScene(scene))return;
        try{action();}
        finally{if(old!=scene && old.isLoaded)SceneManager.SetActiveScene(old);}
    }
    internal static void Describe(NetPeer peer)
    {
        foreach(var scene in PavXContexts.Scenes.ToArray())
        {
            string key=PavXContexts.SceneKey(scene);
            InScene(scene,()=>{var json=Capture();Send(peer,key,json);last.TryAdd(key,json);});
        }
    }
    internal static void Tick(double now)
    {
        if(now<next || (!Core.IsServer && PavXGuard.GuestsReadOnly))return;
        next=now+.25;
        var scene=SceneManager.GetActiveScene();
        var key=PavXContexts.SceneKey(scene);
        if(key=="" || !PavXContexts.Scenes.Contains(scene))return;
        string data=Capture();
        if(last.TryGetValue(key,out var old)?old==data:!Core.IsServer)return;
        last[key]=data;
        foreach(var id in Core.Peers.Keys.ToArray())
            if(Core.Manager.GetPeerById(id) is NetPeer peer)Send(peer,key,data);
    }
    internal static void Receive(PavXContextMessage m,NetPeer peer)
    {
        if(m.Text.Length>8192 || (Core.IsServer && PavXGuard.ReadOnly.Contains(peer.Id)))return;
        var scene=PavXContexts.SceneFor(m.Key);
        if(!scene.IsValid() || !scene.isLoaded || !PavXContexts.Scenes.Contains(scene))return;
        var d=JsonUtility.FromJson<EnvironmentData>(m.Text);
        if(d==null || !Enum.IsDefined(typeof(FogMode),d.mode) || !Enum.IsDefined(typeof(AmbientMode),d.ambient) ||
            !Enum.IsDefined(typeof(DefaultReflectionMode),d.reflection) || d.resolution<16 || d.resolution>4096 ||
            !Mathf.IsPowerOfTwo(d.resolution) || !PavXGuard.Finite(d.start,d.end,d.density,d.intensity,d.reflectionIntensity,d.fade,d.halo,d.flare))return;
        InScene(scene,()=>{
            R.fog=d.fog;R.fogMode=d.mode;R.fogColor=d.fogColor;R.fogDensity=d.density;
            R.fogStartDistance=d.start;R.fogEndDistance=d.end;
            R.ambientMode=d.ambient;R.ambientSkyColor=d.sky;R.ambientEquatorColor=d.equator;R.ambientGroundColor=d.ground;
            R.ambientIntensity=d.intensity;R.subtractiveShadowColor=d.subtractive;
            R.defaultReflectionMode=d.reflection;R.defaultReflectionResolution=d.resolution;
            R.reflectionBounces=Mathf.Clamp(d.bounces,1,5);R.reflectionIntensity=d.reflectionIntensity;
            R.haloStrength=d.halo;R.flareStrength=d.flare;R.flareFadeSpeed=d.fade;
            if(d.material=="")R.skybox=null;
            else if(Asset<Material>(d.material) is Material mat)R.skybox=mat;
            if(d.cubemap=="")R.customReflectionTexture=null;
            else if(Asset<Cubemap>(d.cubemap) is Cubemap cube)R.customReflectionTexture=cube;
            var sun=GlobalIdManager.GetObject(d.sun);
            if(d.sun=="")R.sun=null;
            else if(sun && sun.scene==scene && sun.TryGetComponent<Light>(out var light))R.sun=light;
            last[m.Key]=Capture();
            EditorSceneManager.MarkSceneDirty(scene);
        });
        if(Core.IsServer && last.TryGetValue(m.Key,out var value))
            foreach(int id in Core.Peers.Keys.ToArray())
                if(id!=peer.Id && Core.Manager.GetPeerById(id) is NetPeer remote)Send(remote,m.Key,value);
    }
}
