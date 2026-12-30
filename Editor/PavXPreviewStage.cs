#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;
using Frame=PavXLivePreview.Frame;
using Kind=PavXLivePreview.Kind;
using Object=UnityEngine.Object;

// Each stream owns a separate unsaved stage. No scripts, colliders, event receivers
// or network identities from the source hierarchy are instantiated here.
internal sealed class PavXPreviewStage : IDisposable
{
    internal GameObject Root {get;private set;}
    Scene scene;
    readonly Dictionary<Transform,Transform> copies=new();
    readonly List<Renderer> hidden=new();
    Action<double,Frame> sample;
    PlayableGraph graph;
    double last=-1;
    bool lastPlaying;
    Frame lastFrame;

    public void Dispose()
    {
        foreach(var r in hidden)if(r)r.forceRenderingOff=false;
        hidden.Clear();
        try{if(graph.IsValid())graph.Destroy();}
        finally{if(scene.IsValid())EditorSceneManager.ClosePreviewScene(scene);}
        copies.Clear();
        Root=null;
    }

    GameObject Node(string name)
    {
        var go=EditorUtility.CreateGameObjectWithHideFlags(name,HideFlags.HideAndDontSave);
        SceneManager.MoveGameObjectToScene(go,scene);
        return go;
    }

    Transform Copy(Transform source)
    {
        if(!source)return null;
        if(copies.TryGetValue(source,out var copy))return copy;
        var parent=Copy(source.parent);
        copy=Node(source.name).transform;
        copies.Add(source,copy);
        copy.SetParent(parent,false);
        copy.localPosition=source.localPosition;
        copy.localRotation=source.localRotation;
        copy.localScale=source.localScale;
        copy.gameObject.layer=source.gameObject.layer;
        return copy;
    }

    void Hide(Renderer original)
    {
        if(original.forceRenderingOff)throw new InvalidOperationException("Renderer already in use.");
        original.forceRenderingOff=true;
        hidden.Add(original);
    }

    void Replace(Renderer original,Renderer proxy)
    {
        Hide(original);
        proxy.sharedMaterials=original.sharedMaterials;
        proxy.enabled=original.enabled;
        proxy.sortingLayerID=original.sortingLayerID;
        proxy.sortingOrder=original.sortingOrder;
    }

    GameObject Visuals(GameObject source)
    {
        var root=Copy(source.transform).gameObject;
        var transforms=source.GetComponentsInChildren<Transform>(true);
        foreach(var t in transforms)
        {
            var go=Copy(t).gameObject;
            if(t.TryGetComponent<MeshRenderer>(out var mesh) && t.TryGetComponent<MeshFilter>(out var filter) &&
                !go.GetComponent<MeshRenderer>())
            {
                go.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
                Replace(mesh,go.AddComponent<MeshRenderer>());
            }
            if(t.TryGetComponent<SkinnedMeshRenderer>(out var skin) && !go.GetComponent<SkinnedMeshRenderer>())
            {
                var renderer=go.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh=skin.sharedMesh;
                renderer.bones=skin.bones.Select(Copy).ToArray();
                renderer.rootBone=Copy(skin.rootBone);
                renderer.updateWhenOffscreen=true;
                for(int i=0;skin.sharedMesh && i<skin.sharedMesh.blendShapeCount;i++)
                    renderer.SetBlendShapeWeight(i,skin.GetBlendShapeWeight(i));
                Replace(skin,renderer);
            }
            if(t.TryGetComponent<SpriteRenderer>(out var sprite) && !go.GetComponent<SpriteRenderer>())
            {
                var renderer=go.AddComponent<SpriteRenderer>();
                renderer.sprite=sprite.sprite;renderer.color=sprite.color;
                renderer.flipX=sprite.flipX;renderer.flipY=sprite.flipY;
                Replace(sprite,renderer);
            }
            if(!t.gameObject.activeSelf)go.SetActive(false);
        }
        return root;
    }

    Animator Rig(GameObject source)
    {
        var go=Visuals(source);
        if(go.TryGetComponent<Animator>(out var existing))return existing;
        var animator=go.AddComponent<Animator>();
        if(source.TryGetComponent<Animator>(out var original))animator.avatar=original.avatar;
        animator.fireEvents=false;
        animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        return animator;
    }

    internal void Build(GameObject source,Frame frame,AnimationClip clip)
    {
        scene=EditorSceneManager.NewPreviewScene();
        EditorSceneManager.SetSceneCullingMask(scene,EditorSceneManager.GetSceneCullingMask(source.scene));
        Root=Copy(source.transform).gameObject;
        switch(frame.kind)
        {
            case Kind.Animation:
                Visuals(source);
                if(clip.humanMotion)Rig(source);
                sample=(time,_)=>clip.SampleAnimation(Root,(float)time);
                break;
            case Kind.Animator:
                if(frame.motions?.Length>0)Blend(source);
                else Controller(source);
                break;
            case Kind.Timeline:Timeline(source.GetComponent<PlayableDirector>());break;
            case Kind.Particles:Particles(source,frame.seed);break;
            case Kind.Audio:Audio(source.GetComponent<AudioSource>());break;
            case Kind.VFX:Effects(source.GetComponent<VisualEffect>(),frame.seed);break;
        }
    }

    internal void Sample(double time,Frame frame)
    {
        if(!Root)throw new InvalidOperationException("Preview scene closed.");
        if(frame==lastFrame && time==last && lastPlaying==frame.playing && (!frame.playing || frame.kind!=Kind.Audio))return;
        sample(time,frame);
        last=time;lastPlaying=frame.playing;lastFrame=frame;
    }

    // The Inspector evaluates its own temporary state machine. Reproduce its clip
    // weights on the mirror without running user-defined behaviours.
    void Blend(GameObject source)
    {
        var clips=source.GetComponent<Animator>().runtimeAnimatorController.animationClips;
        var animator=Rig(source);
        graph=PlayableGraph.Create("PavX Animator preview");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        var mixer=AnimationMixerPlayable.Create(graph,4);
        var output=AnimationPlayableOutput.Create(graph,"Pose",animator);
        output.SetSourcePlayable(mixer);
        var players=new AnimationClipPlayable[4];
        graph.Play();
        sample=(time,f)=>{
            for(int i=0;i<players.Length;i++)
            {
                if(i>=(f.motions?.Length??0)){mixer.SetInputWeight(i,0);continue;}
                var m=f.motions[i];
                if(m.index>=clips.Length || !clips[m.index])throw new InvalidOperationException("Controller clips do not match.");
                var clip=clips[m.index];
                if(!players[i].IsValid() || players[i].GetAnimationClip()!=clip)
                {
                    if(players[i].IsValid()){graph.Disconnect(mixer,i);graph.DestroyPlayable(players[i]);}
                    players[i]=AnimationClipPlayable.Create(graph,clip);
                    graph.Connect(players[i],0,mixer,i);
                }
                players[i].SetTime(Math.Max(0,m.seconds+(time-f.time)*m.rate));
                mixer.SetInputWeight(i,m.weight);
            }
            graph.Evaluate(0);
        };
    }

    void Controller(GameObject source)
    {
        var animator=Rig(source);
        var controller=source.GetComponent<Animator>().runtimeAnimatorController;
        foreach(var child in controller is UnityEditor.Animations.AnimatorController ac
            ?ac.layers:Array.Empty<UnityEditor.Animations.AnimatorControllerLayer>())
            VerifyMachine(child.stateMachine);
        if(controller is AnimatorOverrideController overrides &&
            overrides.runtimeAnimatorController is UnityEditor.Animations.AnimatorController parent)
            foreach(var layer in parent.layers)VerifyMachine(layer.stateMachine);
        void Restart()
        {
            if(graph.IsValid())graph.Destroy();
            graph=PlayableGraph.Create("PavX Animator");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var playable=AnimatorControllerPlayable.Create(graph,controller);
            var output=AnimationPlayableOutput.Create(graph,"Pose",animator);
            output.SetSourcePlayable(playable);
            graph.Play();
            graph.Evaluate(0);
        }
        sample=(time,_)=>{
            bool rewind=last<0 || time<last;
            if(rewind)Restart();
            graph.Evaluate((float)(rewind?time:time-last));
        };
    }

    static void VerifyMachine(UnityEditor.Animations.AnimatorStateMachine machine)
    {
        if(machine.behaviours.Length!=0 || machine.states.Any(s=>s.state.behaviours.Length!=0))
            throw new InvalidOperationException("Scripted Animator behaviours are excluded from preview.");
        foreach(var child in machine.stateMachines)VerifyMachine(child.stateMachine);
    }

    static void CheckTrack(Object track)
    {
        var type=track.GetType();
        if(type.Assembly.GetName().Name!="Unity.Timeline" || type.Name is not
            ("AnimationTrack" or "ActivationTrack" or "AudioTrack" or "GroupTrack" or "MarkerTrack"))
            throw new InvalidOperationException("Unsupported Timeline track "+type.Name);
        foreach(var child in (IEnumerable)type.GetMethod("GetChildTracks").Invoke(track,null))CheckTrack((Object)child);
        foreach(var clip in (IEnumerable)type.GetMethod("GetClips").Invoke(track,null))
        {
            var asset=clip.GetType().GetProperty("asset").GetValue(clip) as Object;
            if(asset && asset.GetType().Assembly.GetName().Name!="Unity.Timeline")
                throw new InvalidOperationException("Scripted Timeline clips are excluded.");
        }
    }

    void Timeline(PlayableDirector source)
    {
        var asset=source.playableAsset;
        if(asset.GetType().FullName!="UnityEngine.Timeline.TimelineAsset" || asset.GetType().Assembly.GetName().Name!="Unity.Timeline")
            throw new InvalidOperationException("Select a Unity Timeline.");
        foreach(var track in (IEnumerable)asset.GetType().GetMethod("GetRootTracks").Invoke(asset,null))CheckTrack((Object)track);
        var director=Root.AddComponent<PlayableDirector>();
        director.playOnAwake=false;
        director.timeUpdateMode=DirectorUpdateMode.Manual;
        director.playableAsset=asset;
        foreach(var binding in asset.outputs)
        {
            if(!binding.sourceObject)continue;
            var target=source.GetGenericBinding(binding.sourceObject);
            if(!target)continue;
            Object mirror=target switch
            {
                Animator a=>Rig(a.gameObject),
                GameObject go=>Visuals(go),
                AudioSource audio=>Speaker(audio),
                _=>null
            };
            if(mirror)director.SetGenericBinding(binding.sourceObject,mirror);
        }
        director.RebuildGraph();
        sample=(time,f)=>{
            director.time=time;
            director.Evaluate();
        };
    }

    void Particles(GameObject source,uint seed)
    {
        var systems=new List<ParticleSystem>();
        foreach(var original in source.GetComponentsInChildren<ParticleSystem>())
        {
            var go=Copy(original.transform).gameObject;
            var ps=go.AddComponent<ParticleSystem>();
            ps.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
            EditorUtility.CopySerialized(original,ps);
            var main=ps.main;
            main.playOnAwake=false;main.stopAction=ParticleSystemStopAction.None;
            var sub=ps.subEmitters;sub.enabled=false;
            var collision=ps.collision;collision.enabled=false;
            var trigger=ps.trigger;trigger.enabled=false;
            ps.useAutoRandomSeed=false;ps.randomSeed=seed++;
            if(original.TryGetComponent<ParticleSystemRenderer>(out var r))
            {
                var proxy=go.GetComponent<ParticleSystemRenderer>();
                if(!proxy)proxy=go.AddComponent<ParticleSystemRenderer>();
                EditorUtility.CopySerialized(r,proxy);
                Replace(r,proxy);
            }
            systems.Add(ps);
        }
        sample=(time,_)=>{
            bool restart=last<0 || time<last;
            foreach(var ps in systems)ps.Simulate((float)(restart?time:time-last),false,restart,false);
        };
    }

    void Effects(VisualEffect source,uint seed)
    {
        var effect=Root.AddComponent<VisualEffect>();
        EditorUtility.CopySerialized(source,effect);
        effect.resetSeedOnPlay=false;effect.startSeed=seed;effect.playRate=1;
        effect.pause=true;
        var original=source.GetComponent<Renderer>();
        var proxy=effect.GetComponent<Renderer>();
        if(original && proxy)Hide(original);
        sample=(time,_)=>{
            bool restart=last<0 || time<last;
            if(restart){effect.Reinit();effect.pause=true;}
            float delta=(float)(restart?time:time-last);
            if(delta<=0)return;
            uint steps=(uint)Mathf.Clamp(Mathf.CeilToInt(delta*60),1,120);
            effect.Simulate(delta/steps,steps);
        };
    }

    AudioSource Speaker(AudioSource source)
    {
        var go=Copy(source.transform).gameObject;
        if(go.TryGetComponent<AudioSource>(out var old))return old;
        var speaker=go.AddComponent<AudioSource>();
        speaker.playOnAwake=false;
        speaker.volume=source.volume;
        speaker.ignoreListenerPause=true;
        speaker.mute=source.mute;
        speaker.spatialBlend=0;
        return speaker;
    }

    void Audio(AudioSource source)
    {
        var audio=Speaker(source);
        audio.clip=source.clip;
        sample=(time,f)=>{
            // Unity can report zero until an AudioSource has an active voice.
            // Keep the seek on the preview clock while paused and apply it on resume.
            if(!f.playing){if(audio.isPlaying)audio.Pause();return;}
            audio.loop=f.loop;
            audio.pitch=Mathf.Min(3,(float)f.speed);
            if(!audio.isPlaying || Math.Abs(audio.time-time)>.08)
            {
                if(!audio.isPlaying)audio.Play();
                audio.timeSamples=Mathf.Clamp((int)(time*audio.clip.frequency),0,audio.clip.samples-1);
            }
        };
    }
}
#endif
