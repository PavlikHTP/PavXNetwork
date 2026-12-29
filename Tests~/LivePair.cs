using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public sealed class LivePair : ScriptableObject
{
    public int score;
    static bool host;
    static string dir;
    static int step;
    static double start;
    static string[] ids;
    static readonly string[] files={"Assets/Live.mat","Assets/Game.asset","Assets/Sky.lighting","Assets/Ground.physicMaterial","Assets/Move.controller","Assets/Post.asset"};
    static T Asset<T>(int i) where T:UnityEngine.Object=>AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(ids[i]));
    static void Flag(string name)=>File.WriteAllText(dir+name,"ok");
    static bool Has(string name)=>File.Exists(dir+name);
    public static void Run()
    {
        if(!Application.isBatchMode || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAVX_TEST_DIR")))throw new Exception();
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR")+"/";
        host=Application.dataPath.EndsWith("Host/Assets");
        start=EditorApplication.timeSinceStartup;
        string prefix="Assets/"+Guid.NewGuid().ToString("N");
        for(int i=0;i<files.Length;i++)files[i]=prefix+Path.GetFileName(files[i]);
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(host)
        {
            AssetDatabase.CreateAsset(new Material(Shader.Find("Standard")),files[0]);
            AssetDatabase.CreateAsset(CreateInstance<LivePair>(),files[1]);
            var settings=new LightingSettings();
            AssetDatabase.CreateAsset(settings,files[2]);
            Lightmapping.SetLightingSettingsForScene(scene,settings);
            AssetDatabase.CreateAsset(new PhysicsMaterial(),files[3]);
            AnimatorController.CreateAnimatorControllerAtPath(files[4]);
            var profile=CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile,files[5]);
            var bloom=profile.Add<Bloom>(true);
            AssetDatabase.AddObjectToAsset(bloom,profile);
            EditorUtility.SetDirty(profile);
            var volume=new GameObject("Global Volume").AddComponent<Volume>();
            volume.sharedProfile=profile;
            AssetDatabase.SaveAssets();
            ids=files.Select(p=>AssetDatabase.AssetPathToGUID(p)).ToArray();
            File.WriteAllLines(dir+"ids",ids);
        }
        EditorSceneManager.SaveScene(scene,"Assets/test.unity");
        PavXProjectPaths.CreateLocalFolders(PavXTeam.Root);
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n");
        PavXReview.BatchApproval=entries=>true;
        PavXTeam.Configure(true);
        if(host)
        {
            Core.StartHost(0,"AssetTestPassword","Host",Color.red,1,1,true);
            foreach(string path in files)if(!PavXAssets.Share(path))throw new Exception("Share failed "+path);
            File.WriteAllText(dir+"port.tmp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"port.tmp",dir+"port");
        }
        EditorApplication.update+=Tick;
    }
    static void Edit(int value)
    {
        Undo.RecordObjects(ids.SelectMany(id=>AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(id))).Where(o=>o).ToArray(),"Edit test assets");
        var mat=Asset<Material>(0);mat.SetFloat("_Glossiness",value*.1f);
        var game=Asset<LivePair>(1);game.score=value;
        var sky=Asset<LightingSettings>(2);sky.indirectScale=value;
        var physics=Asset<PhysicsMaterial>(3);physics.dynamicFriction=value*.1f;
        var controller=Asset<AnimatorController>(4);controller.AddParameter("Speed"+value,AnimatorControllerParameterType.Float);
        var profile=Asset<VolumeProfile>(5);
        profile.TryGet<Bloom>(out var bloom);
        bloom.intensity.value=value;
        if(value==2)
        {
            var vignette=profile.Add<Vignette>(true);
            AssetDatabase.AddObjectToAsset(vignette,profile);
            EditorUtility.SetDirty(profile);
            controller.layers[0].stateMachine.AddState("Idle");
        }
        else
        {
            if(!profile.TryGet<Vignette>(out var v))throw new Exception("Missing override");
            v.intensity.value=.65f;EditorUtility.SetDirty(v);
        }
        foreach(var o in new UnityEngine.Object[]{mat,game,sky,physics,controller,bloom})EditorUtility.SetDirty(o);
        Debug.Log("EDIT "+value);
    }
    static bool Check(int value)
    {
        var profile=Asset<VolumeProfile>(5);
        if(!profile || !profile.TryGet<Bloom>(out var bloom))return false;
        var volume=UnityEngine.Object.FindFirstObjectByType<Volume>();
        if(!volume || volume.sharedProfile!=profile)throw new Exception("Missing Volume reference");
        if(Lightmapping.GetLightingSettingsForScene(volume.gameObject.scene)!=Asset<LightingSettings>(2))
            throw new Exception("Missing lighting settings");
        if(!profile.TryGet<Vignette>(out var vignette) || (value==3 && vignette.intensity.value<.6f) ||
            !Asset<AnimatorController>(4).layers[0].stateMachine.states.Any(s=>s.state.name=="Idle"))return false;
        return Mathf.Abs(Asset<Material>(0).GetFloat("_Glossiness")-value*.1f)<.001f &&
            Asset<LivePair>(1).score==value && Asset<LightingSettings>(2).indirectScale==value &&
            Mathf.Abs(Asset<PhysicsMaterial>(3).dynamicFriction-value*.1f)<.001f &&
            Asset<AnimatorController>(4).parameters.Any(p=>p.name=="Speed"+value) && bloom.intensity.value==value;
    }
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup-start>120)throw new Exception("Timeout at step "+step+" "+PavXTeam.Status);
            if(!host && step==0 && Has("port"))
            {
                ids=File.ReadAllLines(dir+"ids");
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"AssetTestPassword","Guest",Color.blue,true);
                step=1;
            }
            if(!Core.Ready || Core.Peers.Count==0 || PavXRecovery.Receiving)return;
            if(step<2)
            {
                if(!host)
                {
                    if(ids.Any(id=>string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(id))))throw new Exception("Missing synchronized asset");
                    Check(1);Flag("loaded");
                }
                else if(!Has("loaded"))return;
                else Edit(2);
                step=2;return;
            }
            if(step==2)
            {
                if(!host)
                {
                    if(!Check(2))return;
                    Edit(3);
                }
                step=3;return;
            }
            if(step==3)
            {
                if(!Check(3))return;
                if(host)
                {
                    if(!File.Exists(Path.Combine(PavXTeam.Store(PavXTeam.Root),"history.tsv")))throw new Exception("No backup");
                    Flag("complete");
                }
                if(!Has("complete"))return;
                Flag(host?"a":"b");
                if(!Has(host?"b":"a"))return;
                var game=Asset<LivePair>(1);
                game.score=host?7:9;EditorUtility.SetDirty(game);
                step=4;start=EditorApplication.timeSinceStartup;
            }
            if(step==4 && EditorApplication.timeSinceStartup-start>5)
            {
                if(Asset<LivePair>(1).score!=(host?7:9))throw new Exception("Overwrote concurrent edit");
                Debug.Log("PASS LivePair");EditorApplication.Exit(0);
            }
        }
        catch(Exception ex){Debug.LogException(ex);EditorApplication.Exit(1);}
    }
}
