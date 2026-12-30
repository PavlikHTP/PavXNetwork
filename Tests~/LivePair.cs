using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using UnityEngine.Timeline;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public sealed class LivePair : ScriptableObject
{
    public int score;
    [Serializable] public sealed class Settings { public Vector3 size; }
    [SerializeReference] public Settings settings=new();
    public int[] ranks={1,2};
    public AnimationCurve curve=AnimationCurve.Linear(0,0,1,1);
    public Gradient gradient=new();
    static bool host;
    static readonly System.Collections.Generic.HashSet<Action<bool>> approved=new();
    static string dir;
    static int step;
    static int last=-1;
    static double start;
    static string[] ids;
    static readonly string[] files={"Assets/Live.mat","Assets/Game.asset","Assets/Sky.lighting","Assets/Ground.physicMaterial","Assets/Move.controller","Assets/Post.asset",
        "Assets/Run.anim","Assets/Run.overrideController","Assets/Sequence.playable","Assets/Fields.asset",
        "Assets/Controls.inputactions","Assets/Graph.shadergraph","Assets/Effect.vfx","Assets/Sound.mixer","Assets/Graphics.asset"};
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
            new GameObject("Animated").AddComponent<Animator>();
            AssetDatabase.CreateAsset(new AnimationClip(),files[6]);
            AssetDatabase.CreateAsset(new AnimatorOverrideController(AssetDatabase.LoadAssetAtPath<AnimatorController>(files[4])),files[7]);
            AssetDatabase.CreateAsset(CreateInstance<TimelineAsset>(),files[8]);
            AssetDatabase.CreateAsset(CreateInstance<LivePair>(),files[9]);
            var map="{\"name\":\"PlayMap\",\"id\":\"d0cab0ab-1877-4e8d-aef4-8396a0935e2e\",\"actions\":[],\"bindings\":[]}";
            File.WriteAllText(files[10],"{\"name\":\"Controls\",\"maps\":["+map+"],\"controlSchemes\":[]}");
            var packages=Path.Combine(EditorApplication.applicationContentsPath,"Resources/PackageManager/BuiltInPackages");
            File.Copy(Path.Combine(packages,"com.unity.shadergraph/GraphTemplates/Custom Render Texture.shadergraph"),files[11]);
            File.Copy(Path.Combine(packages,"com.unity.visualeffectgraph/Editor/Templates/Empty.vfx"),files[12]);
            for(int i=10;i<=12;i++)AssetDatabase.ImportAsset(files[i]);
            // Unity exposes creation of mixers only on the editor-internal controller type.
            typeof(AssetDatabase).Assembly.GetType("UnityEditor.Audio.AudioMixerController",true)
                .GetMethod("CreateMixerControllerAtPath").Invoke(null,new object[]{files[13]});
            AssetDatabase.CreateAsset(CreateInstance<UniversalRenderPipelineAsset>(),files[14]);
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
            for(int i=10;i<=12;i++)
                if(PavXAssetSync.Resolve(files[i])?.Strategy!=PavXAssetSync.Mode.Source)throw new Exception("Invalid source handler");
            if(PavXAssetSync.Resolve(files[14])?.Fields!=null || PavXAssetSync.Resolve(files[8])?.Fields!=null || PavXAssetSync.Resolve(files[4])?.Fields!=null)
                throw new Exception("Graph editable as fields");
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
        var clip=Asset<AnimationClip>(6);
        AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("",typeof(Transform),"m_LocalPosition.x"),
            AnimationCurve.Linear(0,0,1,value));
        var overrides=Asset<AnimatorOverrideController>(7);
        overrides.runtimeAnimatorController=value==2?null:Asset<AnimatorController>(4);
        var timeline=Asset<TimelineAsset>(8);
        timeline.CreateTrack<GroupTrack>(null,"Track"+value);
        var mixer=Asset<UnityEngine.Audio.AudioMixer>(13);
        mixer.updateMode=value==2?UnityEngine.Audio.AudioMixerUpdateMode.UnscaledTime:UnityEngine.Audio.AudioMixerUpdateMode.Normal;
        var pipeline=Asset<UniversalRenderPipelineAsset>(14);
        pipeline.renderScale=value*.4f;
        for(int i=10;i<=12;i++)
        {
            var path=AssetDatabase.GUIDToAssetPath(ids[i]);
            string initial=i==10?"PlayMap":i==11?"Shader Graphs":"OnPlay";
            string before=value==2?initial:"PavX2";
            var source=File.ReadAllText(path);
            if(!source.Contains(before))throw new Exception("Missing source marker "+path);
            File.WriteAllText(path,source.Replace(before,"PavX"+value));
            AssetDatabase.ImportAsset(path);
            if(!File.ReadAllText(path).Contains("PavX"+value))throw new Exception("Importer reset "+path);
        }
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
        foreach(var o in new UnityEngine.Object[]{mat,game,sky,physics,controller,bloom,clip,overrides,timeline,mixer,pipeline})EditorUtility.SetDirty(o);
        Debug.Log("EDIT "+value);
    }
    static string pendingAsset;
    static bool Waiting(string reason)
    {
        if(pendingAsset!=reason)Debug.Log("Waiting for "+reason);
        pendingAsset=reason;
        return false;
    }
    static bool Check(int value)
    {
        var profile=Asset<VolumeProfile>(5);
        if(!profile || !profile.TryGet<Bloom>(out var bloom))return Waiting("Bloom");
        var volume=UnityEngine.Object.FindAnyObjectByType<Volume>();
        if(!volume || volume.sharedProfile!=profile)throw new Exception("Missing Volume reference");
        if(Lightmapping.GetLightingSettingsForScene(volume.gameObject.scene)!=Asset<LightingSettings>(2))
            throw new Exception("Missing lighting settings");
        if(!profile.TryGet<Vignette>(out var vignette) || (value==3 && vignette.intensity.value<.6f) ||
            !Asset<AnimatorController>(4).layers[0].stateMachine.states.Any(s=>s.state.name=="Idle"))return Waiting("Idle or Vignette");
        if(value>=2)
        {
            var curve=AnimationUtility.GetEditorCurve(Asset<AnimationClip>(6),EditorCurveBinding.FloatCurve("",typeof(Transform),"m_LocalPosition.x"));
            if(Asset<UnityEngine.Audio.AudioMixer>(13).updateMode!=(value==2?UnityEngine.Audio.AudioMixerUpdateMode.UnscaledTime:UnityEngine.Audio.AudioMixerUpdateMode.Normal))
                return Waiting("mixer");
            if(Mathf.Abs(Asset<UniversalRenderPipelineAsset>(14).renderScale-value*.4f)>.001f)return Waiting("render scale");
            if(curve==null || curve.Evaluate(1)!=value)return Waiting("clip");
            if(Asset<AnimatorOverrideController>(7).runtimeAnimatorController!=(value==2?null:Asset<AnimatorController>(4)))return Waiting("overrides");
            if(!Asset<TimelineAsset>(8).GetRootTracks().Any(t=>t.name=="Track"+value))return Waiting("Timeline");
            for(int i=10;i<=12;i++)
                if(!File.ReadAllText(AssetDatabase.GUIDToAssetPath(ids[i])).Contains("PavX"+value))return Waiting("source "+i);
        }
        if(Mathf.Abs(Asset<Material>(0).GetFloat("_Glossiness")-value*.1f)>.001f)return Waiting("material");
        if(Asset<LivePair>(1).score!=value)return Waiting("game");
        if(Asset<LightingSettings>(2).indirectScale!=value)return Waiting("lighting");
        if(Mathf.Abs(Asset<PhysicsMaterial>(3).dynamicFriction-value*.1f)>.001f)return Waiting("physics");
        if(!Asset<AnimatorController>(4).parameters.Any(p=>p.name=="Speed"+value))return Waiting("parameters");
        if(bloom.intensity.value!=value)return Waiting("bloom intensity");
        return true;
    }
    static void Tick()
    {
        try
        {
            if(step!=last){last=step;Debug.Log("STEP "+step);}
            if(EditorApplication.timeSinceStartup-start>90)throw new Exception("Timeout at step "+step+" "+PavXTeam.Status);
            if(!host && step==0 && Has("port"))
            {
                ids=File.ReadAllLines(dir+"ids");
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"AssetTestPassword","Guest",Color.blue,true);
                step=1;
            }
            if(!Core.Ready || Core.Peers.Count==0 || PavXRecovery.Receiving)return;
            foreach(var pair in PavXTeam.resolutions.ToArray())
                if(new[]{7,8,10,11,12,13}.Any(i=>pair.Key.EndsWith(AssetDatabase.GUIDToAssetPath(ids[i]))) && approved.Add(pair.Value))
                {
                    Debug.Log("Approving "+pair.Key);
                    pair.Value(true);
                }
            if(step<2)
            {
                if(!host)
                {
                    if(ids.Any(id=>string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(id))))throw new Exception("Missing synchronized asset");
                    Check(1);Flag("loaded");
                }
                else if(!Has("loaded"))return;
                else
                {
                    var animator=GameObject.Find("Animated").GetComponent<Animator>();
                    var controller=AnimatorController.CreateAnimatorControllerAtPath(files[4]+".late.controller");
                    var clip=new AnimationClip();
                    AssetDatabase.CreateAsset(clip,files[6]+".late.anim");
                    controller.AddMotion(clip);
                    AssetDatabase.SaveAssets();
                    animator.runtimeAnimatorController=controller;
                    Core.SendMessage(new ComponentUpdateMessage {
                        ObjectId=GlobalIdManager.GetId(animator.gameObject,Core.LocalUser.Nick),
                        ComponentType=typeof(Animator).AssemblyQualifiedName,Slot=0,PropertyPath="m_Controller",
                        Value=GlobalObjectId.GetGlobalObjectIdSlow(controller).ToString()
                    });
                    Edit(2);
                }
                step=2;return;
            }
            if(step==2)
            {
                if(!host)
                {
                    if(!Check(2))return;
                    var controller=GameObject.Find("Animated").GetComponent<Animator>().runtimeAnimatorController;
                    if(!controller || !controller.animationClips.Any(c=>c && c.name.EndsWith(".late")))
                    {
                        Waiting("late Animator controller and clip");
                        return;
                    }
                    Debug.Log("PASS late Animator controller and clip");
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
                if(host)
                {
                    PavXCollab.Toggle(files[9]);
                    PavXCollab.Toggle(files[3]);
                    PavXCollab.Toggle(files[2]);
                    if(!PavXCollab.Editing(files[9]) || !PavXCollab.Editing(files[3]))throw new Exception("Cannot start fields");
                }
                step=30;return;
            }
            var fields=AssetDatabase.GUIDToAssetPath(ids[9]);
            var phys=AssetDatabase.GUIDToAssetPath(ids[3]);
            if(step==30)
            {
                if(!PavXCollab.Editing(fields) || !PavXCollab.Editing(phys) ||
                    !PavXCollab.Editing(AssetDatabase.GUIDToAssetPath(ids[2])))return;
                PavXCollab.Request(fields,true);
                PavXCollab.Request(fields,false);
                var a=Asset<LivePair>(9);
                var p=Asset<PhysicsMaterial>(3);
                if(host)
                {
                    a.ranks[1]=17;
                    a.curve=AnimationCurve.Linear(0,2,1,12);
                    p.staticFriction=.12f;
                }
                else
                {
                    a.settings.size=new Vector3(3,4,5);
                    a.gradient.SetKeys(new[]{new GradientColorKey(Color.red,0),new GradientColorKey(Color.blue,1)},
                        new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(1,1)});
                    p.dynamicFriction=.43f;
                    Asset<LightingSettings>(2).indirectScale=4;
                    EditorUtility.SetDirty(Asset<LightingSettings>(2));
                }
                EditorUtility.SetDirty(a);EditorUtility.SetDirty(p);
                step=31;return;
            }
            if(step==31)
            {
                var a=Asset<LivePair>(9);
                var p=Asset<PhysicsMaterial>(3);
                if(!PavXCollab.Paused(fields+".meta") || PavXCollab.Locked(fields))throw new Exception("Field lock lost");
                if(Asset<LightingSettings>(2).indirectScale!=4 || a.ranks[1]!=17 || a.settings.size.z!=5 || a.curve.Evaluate(1)!=12 || a.gradient.Evaluate(1).r>.01f ||
                    Mathf.Abs(p.staticFriction-.12f)>.001f || Mathf.Abs(p.dynamicFriction-.43f)>.001f)return;
                Flag(host?"fieldsHost":"fieldsGuest");
                if(!Has(host?"fieldsGuest":"fieldsHost"))return;
                step=33;start=EditorApplication.timeSinceStartup;return;
            }
            if(step==33)
            {
                if(EditorApplication.timeSinceStartup-start<2.2)return;
                var a=Asset<LivePair>(9);
                if(!host)
                {
                    a.ranks=new[]{1,17,45};
                    EditorUtility.SetDirty(a);
                    // The handoff to file sync must save the structural edit.
                }
                step=32;return;
            }
            if(step==32)
            {
                if(PavXCollab.Editing(fields) || PavXCollab.Paused(fields))return;
                var a=Asset<LivePair>(9);
                foreach(var pending in PavXTeam.resolutions.Where(x=>x.Key.EndsWith(fields)).ToArray())
                    if(approved.Add(pending.Value))pending.Value(host);
                if(a.ranks.Length!=3 || a.ranks[2]!=45 || a.settings.size.z!=5)return;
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
