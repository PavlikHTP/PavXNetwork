#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.VFX;
using Object=UnityEngine.Object;

// Read existing Unity controls only. Never open a window, change selection or drive
// the author's playhead. Optional package editors are absent in minimal projects.
internal static partial class PavXLivePreview
{
    const BindingFlags Props=BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly Type timelineEditor=Type.GetType("UnityEditor.Timeline.TimelineEditor, Unity.Timeline.Editor");
    static readonly Type vfxWindow=Type.GetType("UnityEditor.VFX.UI.VFXViewWindow, Unity.VisualEffectGraph.Editor");
    static readonly Type particleTools=typeof(Editor).Assembly.GetType("UnityEditor.ParticleSystemEditorUtils");
    static readonly Type audioInspector=typeof(Editor).Assembly.GetType("UnityEditor.AudioClipInspector");
    static readonly MethodInfo audioTime=typeof(Editor).Assembly.GetType("UnityEditor.AudioUtil")?.GetMethod("GetPreviewClipPosition",Props);
    static readonly Type[] inspectorTypes={
        Type.GetType("UnityEditor.Graphs.AnimationStateMachine.AnimatorStateTransitionInspector, UnityEditor.Graphs"),
        typeof(Editor).Assembly.GetType("UnityEditor.BlendTreeInspector"),
        typeof(Editor).Assembly.GetType("UnityEditor.AnimationClipEditor")
    };
    static readonly List<Editor> inspectors=new();
    static readonly List<AnimatorClipInfo> weights=new();
    static readonly List<MotionSample> sampled=new();
    static readonly HashSet<string> warnings=new();
    static readonly Dictionary<(Type,string),MemberInfo> members=new();
    static AnimationWindow[] windows;
    static GameObject recent;
    static double nextScan,nextObserve;
    static AudioClip searched;
    static AudioSource speaker;
    static double nextAudioSearch;

    static object Read(object target,string key)
    {
        if(target==null || target is Object obj && !obj)return null;
        var type=target as Type ?? target.GetType();
        var instance=target is Type?null:target;
        if(!members.TryGetValue((type,key),out var member))
        {
            member=(MemberInfo)type.GetField(key,Props) ?? type.GetProperty(key,Props);
            members.Add((type,key),member);
        }
        return member is FieldInfo field?field.GetValue(instance):(member as PropertyInfo)?.GetValue(instance);
    }

    static void ResetSources()
    {
        windows=null;recent=null;searched=null;speaker=null;
        nextScan=nextObserve=nextAudioSearch=0;
        inspectors.Clear();warnings.Clear();weights.Clear();sampled.Clear();
    }

    static bool Bound(GameObject go)=>go && GlobalIdManager.IsRegistered(go) &&
        PavXContexts.Contains(go) && PavXContexts.VisibleToLocal(go);

    static bool FollowSource(GameObject target,Kind kind,AnimationClip clip,double seconds,bool playing,double speed,double now,
        bool loop=true,double duration=0,MotionSample[] motions=null,uint seed=0)
    {
        if(!Bound(target) || !double.IsFinite(seconds) || !double.IsFinite(speed) || speed<=0)return false;
        streams.TryGetValue(Local,out var active);
        if(duration<=0)duration=Duration(target,kind,clip);
        if(duration<=0 || !double.IsFinite(duration))return false;
        speed=Math.Clamp(speed,.01,kind==Kind.VFX?40:4);
        seconds=playing && loop?Math.Max(0,seconds)%duration:Math.Clamp(seconds,0,duration);
        if(active==null || active.target!=target || active.frame.kind!=kind ||
           (active.frame.motions?.Length>0)!=(motions?.Length>0) ||
           (kind!=Kind.Particles && active.frame.asset!=Key(Asset(target,kind,clip))) ||
           (seed!=0 && active.frame.seed!=seed))
            return Start(target,kind,clip,duration,speed,loop,seconds,playing,true,motions,seed);

        var f=active.frame;
        if(f.playing!=playing || f.loop!=loop || Math.Abs(f.speed-speed)>.001 || f.duration!=duration ||
            Math.Abs(active.At(now)-seconds)>(playing?.055:.0001) ||
            motions!=null && (playing || !SamePose(f.motions,motions)))
        {
            f.playing=playing;f.time=seconds;f.speed=speed;f.duration=duration;
            f.loop=loop;f.motions=motions;
            active.received=now;
            Broadcast(active);
        }
        return true;
    }

    static bool SamePose(MotionSample[] a,MotionSample[] b)
    {
        if(a==null || a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)if(!a[i].Equals(b[i]))return false;
        return true;
    }

    static bool AudioPreview(GameObject go,double now)
    {
        if(go && go.TryGetComponent<AudioSource>(out var source) && source.isPlaying && source.clip)
            return FollowSource(go,Kind.Audio,null,source.time,true,source.pitch,now,source.loop);
        var inspector=Read(audioInspector,"s_PlayingInstance");
        if(Read(inspector,"playing") is not true || Read(inspector,"m_Clip") is not AudioClip clip ||
           !clip || audioTime?.Invoke(null,null) is not float time)return false;

        // A Project Inspector preview has no scene identity. Prefer the last
        // selected emitter, otherwise use only an unambiguous linked source.
        if(searched!=clip || !speaker && now>=nextAudioSearch || speaker && (speaker.clip!=clip || !Bound(speaker.gameObject)))
        {
            searched=clip;speaker=null;nextAudioSearch=now+1;
            if(Bound(recent) && recent.TryGetComponent<AudioSource>(out var last) && last.clip==clip)speaker=last;
            else foreach(var candidate in Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include))
            {
                if(candidate.clip!=clip || !Bound(candidate.gameObject))continue;
                if(speaker){speaker=null;break;}
                speaker=candidate;
            }
        }
        return speaker && FollowSource(speaker.gameObject,Kind.Audio,null,time,true,1,now,Read(audioInspector,"s_Loop") is true);
    }

    static bool ParticlePreview(GameObject selected,double now)
    {
        var ps=Read(particleTools,"lockedParticleSystem") as ParticleSystem;
        if(!ps && selected)ps=selected.GetComponent<ParticleSystem>();
        if(!ps)return false;
        while(ps.transform.parent && ps.transform.parent.TryGetComponent<ParticleSystem>(out var parent))ps=parent;
        bool playing=ps.isPlaying || Read(particleTools,"playbackIsPlaying") is true;
        bool scrubbing=Read(particleTools,"playbackIsScrubbing") is true;
        if(!playing && !ps.isPaused && !scrubbing && Read(particleTools,"playbackIsPaused") is not true)return false;
        float time=Read(particleTools,"playbackTime") is float elapsed && elapsed>0?elapsed:ps.time;
        var rate=Read(particleTools,"simulationSpeed") is float speed?speed:1;
        return FollowSource(ps.gameObject,Kind.Particles,null,time,playing && !scrubbing && rate>0,rate>0?rate:1,now,
            false,86400,seed:ps.randomSeed);
    }

    static bool EffectPreview(GameObject selected,double now)
    {
        var effect=selected?selected.GetComponent<VisualEffect>():null;
        if(!effect && Read(vfxWindow,"s_VFXWindows") is IEnumerable open)
            foreach(var w in open)
                if(Read(Read(w,"graphView"),"attachedComponent") is VisualEffect attached && attached)
                {effect=attached;break;}
        if(!effect || !effect.visualEffectAsset || !effect.isActiveAndEnabled || Read(effect,"time") is not float t)return false;
        if(effect.pause && t<=0)return false;
        return FollowSource(effect.gameObject,Kind.VFX,null,t,!effect.pause && effect.playRate>0,
            effect.playRate>0?effect.playRate:1,now,false,86400,seed:effect.startSeed);
    }

    static bool TimelinePreview(double now)
    {
        if(Read(timelineEditor,"masterDirector") is not PlayableDirector director || !director ||
           Read(timelineEditor,"state") is not object state || Read(state,"previewMode") is not true)return false;
        var speed=Read(state,"playbackSpeed") is float rate && rate>0?rate:1;
        return FollowSource(director.gameObject,Kind.Timeline,null,director.time,Read(state,"playing") is true,speed,now,false);
    }

    static bool WindowPreview(double now)
    {
        foreach(var w in windows)
        {
            if(!w || !w.previewing || !w.animationClip || w.recording)continue;
            if(Read(Read(w,"state"),"activeRootGameObject") is GameObject go &&
                FollowSource(go,Kind.Animation,w.animationClip,w.time,w.playing,1,now))return true;
        }
        return false;
    }

    static MotionSample[] Pose(Animator preview,Animator owner)
    {
        if(!preview || !preview.isInitialized || preview.layerCount==0 || !owner.runtimeAnimatorController)return null;
        var clips=owner.runtimeAnimatorController.animationClips;
        sampled.Clear();
        void Capture(bool next)
        {
            var state=next?preview.GetNextAnimatorStateInfo(0):preview.GetCurrentAnimatorStateInfo(0);
            if(next)preview.GetNextAnimatorClipInfo(0,weights);else preview.GetCurrentAnimatorClipInfo(0,weights);
            foreach(var item in weights)
            {
                var clip=item.clip;
                if(!clip || item.weight<=0 || sampled.Count>=4)continue;
                int index=Array.IndexOf(clips,clip);
                if(index<0)continue;
                float norm=state.normalizedTime;
                var m=new MotionSample{index=index,seconds=(clip.isLooping?Mathf.Repeat(norm,1):Mathf.Clamp01(norm))*clip.length,
                    rate=state.speed*state.speedMultiplier,weight=Mathf.Clamp01(item.weight)};
                if(m.Valid())sampled.Add(m);
            }
        }
        Capture(false);
        if(preview.IsInTransition(0))Capture(true);
        return sampled.Count>0?sampled.ToArray():null;
    }

    static bool InspectorPreview(double now)
    {
        foreach(var editor in inspectors)
        {
            if(!editor)continue;
            var preview=Read(editor,"m_TransitionPreview") ?? Read(editor,"m_PreviewBlendTree") ?? editor;
            var avatar=Read(preview,"m_AvatarPreview");
            var clock=Read(avatar,"timeControl");
            if(Read(clock,"currentTime") is not float time)continue;
            bool playing=Read(clock,"playing") is true;
            if(!playing && time<=0 && Current(Local)?.kind is not (Kind.Animation or Kind.Animator))continue;
            var owner=Read(avatar,"m_SourceScenePreviewAnimator") as Animator;
            if(!owner && recent)owner=recent.GetComponent<Animator>();
            if(!owner || !Bound(owner.gameObject) || !owner.runtimeAnimatorController)continue;
            float speed=Read(clock,"playbackSpeed") is float rate && rate>0?rate:1;
            if(editor.target is AnimationClip clip)
            {
                if(Array.IndexOf(owner.runtimeAnimatorController.animationClips,clip)>=0 &&
                    FollowSource(owner.gameObject,Kind.Animation,clip,time,playing,speed,now))return true;
                continue;
            }
            var pose=Pose(Read(avatar,"Animator") as Animator,owner);
            if(pose==null)continue;
            double length=Read(clock,"stopTime") is float end && end>0?end:86400;
            if(FollowSource(owner.gameObject,Kind.Animator,null,time,playing,speed,now,
                Read(clock,"loop") is true,length,pose))return true;
        }
        return false;
    }

    static bool TrySource(Func<double,bool> source,double now)
    {
        try{return source(now);}
        catch(Exception e)
        {
            if(warnings.Add(source.Method.Name))
                PavXLogManager.Log(source.Method.Name+" unavailable. "+e.GetBaseException().Message,NetLogType.Warning);
            return false;
        }
    }

    static bool SelectedAudio(double now)=>AudioPreview(Selection.activeGameObject,now);
    static bool SelectedParticles(double now)=>ParticlePreview(Selection.activeGameObject,now);
    static bool SelectedEffect(double now)=>EffectPreview(Selection.activeGameObject,now);

    static void Observe(double now)
    {
        if(now<nextObserve || (streams.TryGetValue(Local,out var active) && !active.native))return;
        nextObserve=now+.04;
        var selected=Selection.activeGameObject;
        if(Bound(selected))recent=selected;
        if(windows==null || now>=nextScan)
        {
            nextScan=now+.3;
            windows=Resources.FindObjectsOfTypeAll<AnimationWindow>();
            inspectors.Clear();
            foreach(var type in inspectorTypes)
                if(type!=null)
                    foreach(var editor in Resources.FindObjectsOfTypeAll(type))
                        if(editor is Editor e)inspectors.Add(e);
        }
        if(TrySource(SelectedAudio,now) || TrySource(TimelinePreview,now) ||
            TrySource(WindowPreview,now) || TrySource(InspectorPreview,now) ||
            TrySource(SelectedParticles,now) || TrySource(SelectedEffect,now))return;
        if(Active(Local))Stop();
    }
}
#endif
