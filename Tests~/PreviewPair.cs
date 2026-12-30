using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using UnityEngine.VFX;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using Core=PavXNetworkCore;
using Preview=PavXLivePreview;
using Kind=PavXLivePreview.Kind;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class PreviewPair
{
    static bool host;
    static string dir;
    static int index,step,reported=-1;
    static double start,at;
    static bool dirty;
    static int previewCount;
    static AnimationWindow animationWindow;
    static PavXNetworkWindow settings;
    static string prefix;
    static bool Has(string key)=>File.Exists(dir+index+key);
    static void Flag(string key)=>File.WriteAllText(dir+index+key,"ok");
    static readonly string[] names={"Rig","Rig","Sequence","Dust","Sound","FX"};
    static void Require(bool ok,string what){if(!ok)throw new Exception(what);}

    static void CheckRender(GameObject proxy)
    {
        if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)return;
        var camera=proxy.AddComponent<Camera>();
        var output=RenderTexture.GetTemporary(32,32,16);
        var previous=RenderTexture.active;
        var pixels=new Texture2D(32,32);
        try
        {
            camera.enabled=false;
            camera.orthographic=true;
            camera.orthographicSize=.8f;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=Color.green;
            camera.targetTexture=output;
            camera.worldToCameraMatrix=Matrix4x4.Translate(new Vector3(-1,0,-3));
            camera.Render();
            RenderTexture.active=output;
            pixels.ReadPixels(new Rect(0,0,32,32),0,0);
            var pixel=pixels.GetPixel(16,16);
            Require(pixel!=pixels.GetPixel(0,0),"Preview not visible to camera "+pixel);
            Debug.Log("PASS rendered pose");
        }
        finally
        {
            RenderTexture.active=previous;
            camera.targetTexture=null;
            UnityEngine.Object.DestroyImmediate(camera);
            UnityEngine.Object.DestroyImmediate(pixels);
            RenderTexture.ReleaseTemporary(output);
        }
    }

    static void Setup()
    {
        prefix="Assets/"+Guid.NewGuid().ToString("N");
        var rig=GameObject.CreatePrimitive(PrimitiveType.Cube);
        rig.name="Rig";
        var animator=rig.AddComponent<Animator>();
        var clip=new AnimationClip();
        AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("",typeof(Transform),"m_LocalPosition.x"),
            AnimationCurve.Linear(0,0,2,4));
        AssetDatabase.CreateAsset(clip,prefix+".anim");
        animator.runtimeAnimatorController=AnimatorController.CreateAnimatorControllerAtPathWithClip(prefix+".controller",clip);
        var controller=(AnimatorController)animator.runtimeAnimatorController;
        controller.CreateBlendTreeInController("Blend",out var tree);
        tree.AddChild(clip,0f);
        tree.AddChild(clip,1f);
        var machine=controller.layers[0].stateMachine;
        var destination=machine.AddState("Target");
        destination.motion=clip;
        var transition=machine.defaultState.AddTransition(destination);
        transition.hasExitTime=true;transition.exitTime=.75f;transition.duration=.25f;
        var timeline=ScriptableObject.CreateInstance<TimelineAsset>();
        AssetDatabase.CreateAsset(timeline,prefix+".playable");
        var track=timeline.CreateTrack<AnimationTrack>(null,"Move");
        track.CreateClip(clip);
        var director=new GameObject("Sequence").AddComponent<PlayableDirector>();
        director.playOnAwake=false;director.playableAsset=timeline;
        director.SetGenericBinding(track,animator);
        var particles=new GameObject("Dust").AddComponent<ParticleSystem>();
        var main=particles.main;main.playOnAwake=false;
        using(var file=new BinaryWriter(File.Create(prefix+".wav")))
        {
            file.Write(0x46464952);file.Write(32036);file.Write(0x45564157);file.Write(0x20746d66);file.Write(16);
            file.Write((short)1);file.Write((short)1);file.Write(8000);file.Write(16000);
            file.Write((short)2);file.Write((short)16);file.Write(0x61746164);file.Write(32000);file.Write(new byte[32000]);
        }
        AssetDatabase.ImportAsset(prefix+".wav");
        var speaker=new GameObject("Sound").AddComponent<AudioSource>();
        speaker.playOnAwake=false;speaker.clip=AssetDatabase.LoadAssetAtPath<AudioClip>(prefix+".wav");
        File.Copy(Path.Combine(EditorApplication.applicationContentsPath,
            "Resources/PackageManager/BuiltInPackages/com.unity.visualeffectgraph/Editor/Templates/Simple_Loop.vfx"),prefix+".vfx");
        AssetDatabase.ImportAsset(prefix+".vfx");
        var effect=new GameObject("FX").AddComponent<VisualEffect>();
        effect.visualEffectAsset=AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(prefix+".vfx");
        AssetDatabase.SaveAssets();
    }

    public static void Run()
    {
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR");
        if(!Application.isBatchMode || string.IsNullOrEmpty(dir))throw new Exception();
        dir+="/";
        host=Application.dataPath.EndsWith("Host/Assets");
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Null)
        {
            const string assetPath="Assets/Editor/PreviewPipeline.asset";
            // Render pipeline GUIDs must match when Collaborative Project applies GraphicsSettings.
            string shared=dir+"PreviewPipeline.asset";
            if(!host)
            {
                var timer=System.Diagnostics.Stopwatch.StartNew();
                while(!File.Exists(shared+".ready"))
                {
                    if(timer.Elapsed.TotalSeconds>150)throw new TimeoutException("Pipeline setup");
                    System.Threading.Thread.Sleep(100);
                }
                File.Copy(shared,assetPath,true);
                File.Copy(shared+".meta",assetPath+".meta",true);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
            var pipeline=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
            if(!pipeline)
            {
                pipeline=UniversalRenderPipelineAsset.Create();
                AssetDatabase.CreateAsset(pipeline,assetPath);
                AssetDatabase.AddObjectToAsset(pipeline.rendererDataList[0],pipeline);
                AssetDatabase.SaveAssets();
            }
            if(host)
            {
                File.Copy(assetPath,shared);
                File.Copy(assetPath+".meta",shared+".meta");
                File.WriteAllText(shared+".ready","ok");
            }
            GraphicsSettings.defaultRenderPipeline=pipeline;
            QualitySettings.renderPipeline=pipeline;
            Debug.Log("GPU render pipeline "+GraphicsSettings.currentRenderPipeline);
        }
        if(host)Setup();
        EditorSceneManager.SaveScene(scene,"Assets/Preview.unity");
        PavXProjectPaths.CreateLocalFolders(PavXTeam.Root);
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n");
        PavXReview.BatchApproval=entries=>true;
        PavXTeam.Configure(true);
        var f=new Preview.Frame{time=1,playing=true,duration=2,speed=2,loop=true};
        Preview.Compensate(f,80);Preview.Compensate(f,45);
        Require(Math.Abs(f.time-1.25)<.00001,"Two-hop compensation");
        f.playing=false;Preview.Compensate(f,90);
        Require(f.time==1.25,"Paused compensation");
        start=EditorApplication.timeSinceStartup;
        EditorApplication.update+=Tick;
    }

    const System.Reflection.BindingFlags All=System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|
        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Static;
    static Editor inspector;
    static EditorWindow timeline;
    static object timeControl;
    static readonly Type particleTools=typeof(Editor).Assembly.GetType("UnityEditor.ParticleSystemEditorUtils");
    static readonly Type timelineType=Type.GetType("UnityEditor.Timeline.TimelineEditor, Unity.Timeline.Editor");
    static void Particle(string key,object value)=>particleTools.GetProperty(key,All).SetValue(null,value);
    static void NativeStart(Kind kind,GameObject go)
    {
        Selection.activeGameObject=go;
        switch(kind)
        {
            case Kind.Particles:
                var ps=go.GetComponent<ParticleSystem>();
                ps.Play();ps.Pause();
                Particle("playbackIsScrubbing",true);
                Particle("playbackTime",.75f);
                break;
            case Kind.Audio:
                var audio=go.GetComponent<AudioSource>();
                Selection.activeObject=audio.clip;
                inspector=Editor.CreateEditor(audio.clip,typeof(Editor).Assembly.GetType("UnityEditor.AudioClipInspector"));
                inspector.GetType().GetMethod("PlayClip",All).Invoke(inspector,new object[]{audio.clip,2000,true});
                break;
            case Kind.Timeline:
                timeline=(EditorWindow)timelineType.GetMethod("GetOrCreateWindow").Invoke(null,null);
                var director=go.GetComponent<PlayableDirector>();
                timeline.GetType().GetMethod("SetTimeline",new[]{typeof(PlayableDirector)}).Invoke(timeline,new object[]{director});
                var state=timelineType.GetProperty("state",All).GetValue(null);
                state.GetType().GetProperty("previewMode",All).SetValue(state,true);
                var controls=timeline.GetType().GetProperty("playbackControls",All).GetValue(timeline);
                controls.GetType().GetMethod("SetCurrentTime").Invoke(controls,new object[]{.75,Type.Missing});
                break;
            case Kind.VFX:
                var fx=go.GetComponent<VisualEffect>();
                fx.playRate=1.5f;
                Type.GetType("UnityEditor.VFX.VisualEffectControl, Unity.VisualEffectGraph.Editor")
                    .GetMethod("ControlRestart",All).Invoke(null,new object[]{fx});
                break;
            case Kind.Animator:
                var owner=go.GetComponent<Animator>();
                var controller=(AnimatorController)owner.runtimeAnimatorController;
                if(index==12)
                {
                    var layer=controller.layers[0];
                    var from=layer.stateMachine.defaultState;
                    var transition=from.transitions.First();
                    var inspectorType=Type.GetType("UnityEditor.Graphs.AnimationStateMachine.AnimatorStateTransitionInspector, UnityEditor.Graphs");
                    inspector=Editor.CreateEditor(transition,inspectorType);
                    var transitionPreview=inspectorType.GetField("m_TransitionPreview",All).GetValue(inspector);
                    var transitionType=transitionPreview.GetType();
                    transitionType.GetMethod("SetTransition",All).Invoke(transitionPreview,new object[]{transition,from,transition.destinationState,layer,owner});
                    var model=transitionType.GetField("m_AvatarPreview",All).GetValue(transitionPreview);
                    var clock=model.GetType().GetField("timeControl",All).GetValue(model);
                    clock.GetType().GetField("currentTime",All).SetValue(clock,.75f);
                    var player=(Animator)model.GetType().GetProperty("Animator",All).GetValue(model);
                    player.playbackTime=.75f;
                    player.Update(0);
                    Debug.Log($"Native transition clips={player.GetCurrentAnimatorClipInfoCount(0)}");
                    break;
                }
                var tree=(BlendTree)controller.layers[0].stateMachine.states.First(x=>x.state.motion is BlendTree).state.motion;
                var type=typeof(Editor).Assembly.GetType("UnityEditor.BlendTreeInspector");
                type.GetField("currentAnimator",All).SetValue(null,owner);
                type.GetField("currentController",All).SetValue(null,controller);
                inspector=Editor.CreateEditor(tree,type);
                type.GetMethod("Init",All).Invoke(inspector,null);
                var preview=type.GetField("m_PreviewBlendTree",All).GetValue(inspector);
                var avatar=preview.GetType().GetField("m_AvatarPreview",All).GetValue(preview);
                timeControl=avatar.GetType().GetField("timeControl",All).GetValue(avatar);
                timeControl.GetType().GetField("currentTime",All).SetValue(timeControl,.75f);
                var rig=(Animator)preview.GetType().GetProperty("PreviewAnimator",All).GetValue(preview);
                rig.Update(.75f);
                Debug.Log($"Native blend initialized={rig.isInitialized} clips={rig.GetCurrentAnimatorClipInfoCount(0)}");
                break;
        }
    }

    static void NativeEnd(Kind kind)
    {
        if(kind==Kind.Particles)
        {
            Particle("playbackIsScrubbing",false);Particle("playbackTime",0f);
            GameObject.Find("Dust").GetComponent<ParticleSystem>().Stop();
        }
        if(kind==Kind.Audio)typeof(Editor).Assembly.GetType("UnityEditor.AudioUtil").GetMethod("StopAllPreviewClips",All).Invoke(null,null);
        if(timeline)
        {
            var state=timelineType.GetProperty("state",All).GetValue(null);
            state.GetType().GetProperty("previewMode",All).SetValue(state,false);
            timeline.Close();timeline=null;
        }
        if(inspector){UnityEngine.Object.DestroyImmediate(inspector);inspector=null;}
        Selection.activeGameObject=null;
    }

    static void NativeCheck(double now)
    {
        var kind=index switch{7=>Kind.Timeline,8=>Kind.Particles,9=>Kind.Audio,10=>Kind.VFX,_=>Kind.Animator};
        bool sender=host==(index%2==0);
        int actor=sender?Preview.Local:host?Core.Peers.Keys.First():-1;
        if(step==1)
        {
            Debug.Log("Native start "+kind);
            if(sender)NativeStart(kind,GameObject.Find(names[(int)kind]));
            at=now;step=2;return;
        }
        if(now-at>12)throw new Exception("Native "+kind+" "+step+" active="+Preview.Current(actor)?.kind+" "+Preview.Feedback+" "+
            string.Join(" / ",PavXLogManager.Logs.Select(l=>l.msg).TakeLast(6)));
        if(step==2)
        {
            if(Preview.Current(actor)?.kind!=kind)return;
            if(sender)
            {
                Require(!Preview.Mirror(actor),"Duplicate local preview");
                if(!Has("observed"))return;
                NativeEnd(kind);
            }
            else
            {
                var proxy=Preview.Mirror(actor);
                Require(proxy,"Missing automatic mirror");
                if(kind==Kind.Timeline && Math.Abs(proxy.GetComponent<PlayableDirector>().time-.75)>.05)return;
                if(kind==Kind.Particles && Math.Abs(proxy.GetComponent<ParticleSystem>().time-.75)>.05)return;
                if(kind==Kind.Audio && !proxy.GetComponent<AudioSource>().isPlaying)return;
                if(kind==Kind.VFX && Preview.Current(actor).speed!=1.5)return;
                if(kind==Kind.Animator)
                {
                    Require(Preview.Current(actor).motions?.Length>0 && proxy.GetComponent<Animator>(),"Blend pose");
                    Require(Math.Abs(proxy.transform.position.x-1.5f)<.05f,"Animator preview pose");
                    Debug.Log($"Native animator time={Preview.Current(actor).motions[0].seconds} x={proxy.transform.position.x}");
                }
                Flag("observed");
            }
            step=3;return;
        }
        if(Preview.Active(actor))return;
        Flag(host?"offH":"offG");
        if(!Has(host?"offG":"offH"))return;
        Debug.Log("PASS native "+(index==12?"Animator transition":kind.ToString()));
        index++;step=1;
    }

    static void Tick()
    {
        try
        {
            double now=EditorApplication.timeSinceStartup;
            if(Has("failed") || now-start>150)throw new Exception("Timeout or peer failure "+index+" / "+step+" "+PavXTeam.Status);
            // Both editors must finish their first URP import before the network timeout starts.
            if(index==0 && step==0)
            {
                if(EditorApplication.isUpdating || EditorApplication.isCompiling || now-start<1)return;
                if(host)
                {
                    if(!Has("imported"))return;
                    // URP may dirty its generated global settings on the first rendered frame.
                    AssetDatabase.SaveAssets();
                    Core.StartHost(0,"AssetTestPassword","Host",Color.red,1,1,true);
                    File.WriteAllText(dir+"tmp",Core.Manager.LocalPort.ToString());
                    File.Move(dir+"tmp",dir+"port");
                    step=1;
                }
                else if(!Has("imported"))Flag("imported");
            }
            if(!host && step==0 && File.Exists(dir+"port"))
            {
                AssetDatabase.SaveAssets();
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"AssetTestPassword","Guest",Color.green,true);
                step=1;
            }
            if(!Core.Ready || Core.Peers.Count==0 || PavXRecovery.Receiving)return;
            if(index==6)
            {
                if(host)
                {
                    if(step==1)
                    {
                        Selection.activeGameObject=GameObject.Find("Rig");
                        animationWindow=EditorWindow.GetWindow<AnimationWindow>();
                        animationWindow.animationClip=Preview.Clips(Selection.activeGameObject).First();
                        step=2;return;
                    }
                    if(step==2)
                    {
                        if(!animationWindow.canPreview)return;
                        animationWindow.previewing=true;
                        animationWindow.time=.75f;
                        step=3;return;
                    }
                    if(step==3)
                    {
                        if(!Has("native"))return;
                        if(!Has("mutedSend"))
                        {
                            if(!settings)settings=EditorWindow.GetWindow<PavXNetworkWindow>();
                            settings.rootVisualElement.Q<Toggle>("sharePreviews").value=false;
                            Require(animationWindow.previewing && !Preview.Active(Preview.Local),"Share toggle stopped Unity or kept sending");
                            return;
                        }
                        if(settings)
                        {
                            settings.rootVisualElement.Q<Toggle>("sharePreviews").value=true;
                            settings.Close();settings=null;
                        }
                        if(!Has("moving"))
                        {
                            if(!animationWindow.playing)animationWindow.playing=true;
                            return;
                        }
                        animationWindow.playing=false;
                        animationWindow.previewing=false;
                        animationWindow.Close();
                        Selection.activeGameObject=null;
                        step=4;return;
                    }
                    if(!Has("closed"))return;
                }
                else
                {
                    if(step==1)
                    {
                        var mirror=Preview.Mirror(-1);
                        if(!mirror || Math.Abs(mirror.transform.position.x-1.5)>.04)return;
                        Require(GameObject.Find("Rig").transform.position==Vector3.zero,"Native preview changed scene");
                        Flag("native");step=2;return;
                    }
                    if(!Has("mutedSend"))
                    {
                        if(!Preview.Active(-1))Flag("mutedSend");
                        return;
                    }
                    if(!Has("moving"))
                    {
                        if(Preview.Current(-1)?.playing!=true)return;
                        Flag("moving");return;
                    }
                    if(Preview.Active(-1))return;
                    Flag("closed");
                }
                Debug.Log("PASS native Animation");
                index++;step=1;return;
            }
            if(index>=7 && index<=12)
            {
                if((index==9 || index==10) && SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null){index++;return;}
                NativeCheck(now);return;
            }
            if(index==13)
            {
                int other=host?Core.Peers.Keys.First():-1;
                if(step==1)
                {
                    var item=GameObject.Find(host?"Rig":"Dust");
                    Require(Preview.Start(item,host?Kind.Animation:Kind.Particles,host?Preview.Clips(item).First():null),
                        "Concurrent start "+Preview.Feedback);
                    step=2;
                }
                if(!Preview.Mirror(other) || !Preview.Mirror(Preview.Local))return;
                Require(Preview.Mirror(other).scene!=Preview.Mirror(Preview.Local).scene,"Shared stage");
                Flag(host?"host":"guest");
                if(!Has(host?"guest":"host"))return;
                Core.Stop();
                Require(!Preview.Active(other) && !Preview.Active(Preview.Local),"Stop cleanup");
                Require(!GameObject.Find("Rig").GetComponent<Renderer>().forceRenderingOff,"Renderer cleanup");
                Require(EditorSceneManager.previewSceneCount<=previewCount,"Preview scene leaked");
                Debug.Log("PASS PreviewPair");EditorApplication.Exit(0);return;
            }
            var go=GameObject.Find(names[index]);
            if(!go)return;
            Kind kind=(Kind)index;
            bool sender=host==(index%2==0);
            int actor=sender?Preview.Local:host?Core.Peers.Keys.First():-1;
            if(reported!=index*10+step){reported=index*10+step;Debug.Log("STEP "+kind+" "+step);}
            if(step<2)
            {
                previewCount=EditorSceneManager.previewSceneCount;
                dirty=go.scene.isDirty;
                Flag(host?"readyH":"readyG");step=2;
            }
            if(step==2)
            {
                if(!Has(host?"readyG":"readyH"))return;
                if(sender)
                {
                    var clip=kind==Kind.Animation?Preview.Clips(go).FirstOrDefault():null;
                    Require(Preview.Start(go,kind,clip,2,1.25,true,.5,false),"Cannot start "+kind+" "+Preview.Feedback);
                }
                step=3;return;
            }
            if(step==3)
            {
                if(!Preview.Active(actor))return;
                var proxy=Preview.Mirror(actor);
                Require(proxy && EditorSceneManager.IsPreviewScene(proxy.scene) && !GlobalIdManager.IsRegistered(proxy),"Isolation");
                Require(Preview.Position(actor)==.5,"Paused offset");
                if(kind==Kind.Animation)
                {
                    Require(Math.Abs(proxy.transform.position.x-1)<.01,"Animation sample");
                    CheckRender(proxy);
                }
                if(kind==Kind.Animator)Require(proxy.GetComponent<Animator>() && proxy.transform.position.x>.1,"Animator pose "+proxy.transform.position.x);
                if(kind==Kind.Timeline)
                {
                    var player=proxy.GetComponent<PlayableDirector>();
                    var binding=player.GetGenericBinding(player.playableAsset.outputs.First(b=>b.sourceObject is AnimationTrack).sourceObject) as Animator;
                    Require(player.time==.5 && binding && binding.transform.position.x>.1,"Timeline pose "+binding?.transform.position);
                }
                if(kind==Kind.Particles)Require(proxy.GetComponent<ParticleSystem>().time>.1,"Particle sample");
                if(kind==Kind.Audio)
                {
                    var audio=proxy.GetComponent<AudioSource>();
                    Require(audio.clip && !audio.isPlaying,"Paused audio binding");
                }
                if(kind==Kind.VFX)Require(proxy.GetComponent<VisualEffect>().visualEffectAsset,"VFX asset");
                Require(GameObject.Find("Rig").transform.position==Vector3.zero,"Source transform changed");
                if(!sender)
                {
                    var window=EditorWindow.GetWindow<PavXNetworkWindow>();
                    var panel=window.rootVisualElement.Q("previewSettings");
                    var toggle=panel.Q<Toggle>("receive"+kind);
                    Require(toggle!=null && toggle.value && panel.Q<Button>()==null && panel.Query<Toggle>().ToList().Count==7,"Missing preview UI");
                    toggle.value=false;
                    Require(!Preview.Enabled(kind) && !Preview.Active(actor) && !proxy,"Mute did not dispose preview");
                    toggle.value=true;
                    window.Close();
                    Flag("muted");
                }
                step=4;return;
            }
            if(step==4)
            {
                if(sender)
                {
                    if(!Has("muted"))return;
                    Require(Preview.Active(actor),"Remote mute affected sender");
                    Preview.Control(kind==Kind.Audio?.5:.2,true,1.25,true);
                }
                else if(!Preview.Active(actor) || !Preview.Current(actor).playing)return;
                at=now;step=5;return;
            }
            if(step==5 && kind==Kind.VFX && SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Null)
            {
                var effect=Preview.Mirror(actor).GetComponent<VisualEffect>();
                var camera=effect.GetComponent<Camera>();
                if(!camera)
                {
                    camera=effect.gameObject.AddComponent<Camera>();
                    camera.enabled=false;
                    camera.targetTexture=RenderTexture.GetTemporary(128,128,24);
                    camera.worldToCameraMatrix=Matrix4x4.Translate(new Vector3(0,0,-5));
                }
                camera.Render();
                EditorApplication.QueuePlayerLoopUpdate();
                if(now-at<.5)return;
                if(effect.aliveParticleCount==0 && now-at<1.6)return;
                Debug.Log($"GPU preview particles={effect.aliveParticleCount} culled={effect.culled} pipeline={GraphicsSettings.currentRenderPipeline}");
                Require(effect.aliveParticleCount>0,"No live VFX particles");
            }
            if(step==5 && now-at>.24)
            {
                if(!sender)
                {
                    Require(Preview.Current(actor).playing && (kind==Kind.VFX || Preview.Position(actor)>.38),"Not advancing");
                    if(kind==Kind.Audio)
                    {
                        var audio=Preview.Mirror(actor).GetComponent<AudioSource>();
                        if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
                        {
                            double requested=Preview.Position(actor);
                            Debug.Log($"Audio resume expected={requested:F3} actual={audio.time:F3}");
                            Require(audio.isPlaying && Math.Abs(audio.time-requested)<.15,"Audio resume failed");
                        }
                    }
                    Flag("played");
                }
                else
                {
                    if(!Has("played"))return;
                    Preview.Control(.125,false,1,false);
                }
                if(kind==Kind.VFX && Preview.Mirror(actor).TryGetComponent<Camera>(out var renderCamera))
                {
                    var output=renderCamera.targetTexture;
                    renderCamera.targetTexture=null;
                    RenderTexture.ReleaseTemporary(output);
                    UnityEngine.Object.DestroyImmediate(renderCamera);
                }
                step=6;return;
            }
            if(step==6)
            {
                if(!sender)
                {
                    if(Preview.Current(actor)?.playing!=false || Preview.Position(actor)!=.125)return;
                    Flag("seek");
                }
                else
                {
                    if(!Has("seek"))return;
                    Preview.Stop();
                }
                step=7;return;
            }
            if(step==7 && !Preview.Active(actor))
            {
                Require(!GameObject.Find("Rig").GetComponent<Renderer>().forceRenderingOff,"Still hidden");
                if(go.TryGetComponent<Renderer>(out var restored))Require(!restored.forceRenderingOff,"Renderer stayed hidden "+kind);
                Require(go.scene.isDirty==dirty,"Preview dirtied original scene");
                Require(EditorSceneManager.previewSceneCount<=previewCount,"Scene not disposed");
                Debug.Log("PASS preview "+kind);
                index++;step=1;
            }
        }
        catch(Exception e){Debug.LogException(e);if(!Has("failed"))Flag("failed");EditorApplication.Exit(1);}
    }
}
