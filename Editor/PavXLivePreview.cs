#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.VFX;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static partial class PavXLivePreview
{
    internal enum Kind { Animation, Animator, Timeline, Particles, Audio, VFX }
    internal const int Local=-2;
    static readonly string preference="PavX.Preview."+Hash128.Compute(Application.dataPath)+".";
    static int muted=EditorPrefs.GetInt(preference+"muted",0);
    static bool automatic=EditorPrefs.GetBool(preference+"automatic",true);
    static readonly Dictionary<int,Stream> streams=new();
    static readonly Dictionary<int,double> throttle=new();
    static readonly List<int> actors=new();
    static double nextFrame,nextSend;
    static string feedback="";
    internal static string Feedback=>feedback;
    internal static double Now=>EditorApplication.timeSinceStartup;

    // Clip indices refer only to the Animator Controller already assigned to the object.
    [Serializable] internal struct MotionSample
    {
        public int index;
        public float seconds,weight,rate;
        internal bool Valid()=>index>=0 && seconds>=0 && seconds<=86400 && weight>0 && weight<=1 && Math.Abs(rate)<=100;
    }

    [Serializable] internal sealed class Frame
    {
        public string id,asset;
        public Kind kind;
        public bool playing,loop,stop;
        public double time,duration,speed;
        public uint seed;
        public long sent;
        public MotionSample[] motions;
        internal void Advance(double t)
        {
            if(motions!=null)
                for(int i=0;i<motions.Length;i++)
                    motions[i].seconds=Math.Max(0,motions[i].seconds+(float)(t-time)*motions[i].rate);
            time=t;
        }
        public double Position(double elapsed)
        {
            double t=time+(playing?Math.Max(0,elapsed)*speed:0);
            return loop && playing?t%duration:Math.Min(t,duration);
        }
        internal bool Valid()=>Guid.TryParseExact(id,"D",out _) && kind>=Kind.Animation && kind<=Kind.VFX &&
            (stop || (asset!=null && asset.Length<=160 && duration>0 && duration<=86400 &&
            time>=0 && time<=duration && speed>=.01 && speed<=(kind==Kind.VFX?40:4) &&
            (motions==null || motions.Length==0 || kind==Kind.Animator && motions.Length<=4 && motions.All(m=>m.Valid()))));
    }

    sealed class Stream : IDisposable
    {
        internal GameObject target;
        internal Frame frame;
        internal string room;
        internal double received;
        internal bool native;
        internal PavXPreviewStage stage;
        internal double At(double now)=>frame.Position(now-received);
        public void Dispose()=>stage?.Dispose();
    }

    internal static bool Enabled(Kind kind)=>(muted & (1<<(int)kind))==0;
    internal static void Enable(Kind kind,bool enabled)
    {
        int flag=1<<(int)kind;
        muted=enabled?muted&~flag:muted|flag;
        EditorPrefs.SetInt(preference+"muted",muted);
        if(!enabled)
            foreach(var pair in streams.ToArray())
                if(pair.Key!=Local && pair.Value.frame.kind==kind)Drop(pair.Key);
    }
    static void Drop(int actor)
    {
        if(streams.Remove(actor,out var s))s.Dispose();
    }
    internal static void Left(int actor){Drop(actor);throttle.Remove(actor);}
    internal static void Clear()
    {
        foreach(var s in streams.Values)s.Dispose();
        streams.Clear();throttle.Clear();
        nextFrame=nextSend=0;feedback="";
        ResetSources();
    }

    internal static bool Active(int actor)=>streams.ContainsKey(actor);
    internal static Frame Current(int actor)=>streams.TryGetValue(actor,out var s)?s.frame:null;
    internal static double Position(int actor)=>streams.TryGetValue(actor,out var s)?s.At(Now):0;
    internal static GameObject Mirror(int actor)=>streams.TryGetValue(actor,out var s)?s.stage?.Root:null;

    internal static AnimationClip[] Clips(GameObject go)=>go?AnimationUtility.GetAnimationClips(go)
        .Where(c=>c).Distinct().ToArray():Array.Empty<AnimationClip>();

    static string Key(UnityEngine.Object asset)=>asset && EditorUtility.IsPersistent(asset)
        ?GlobalObjectId.GetGlobalObjectIdSlow(asset).ToString():"";

    static UnityEngine.Object Asset(GameObject go,Kind kind,AnimationClip clip)=>kind switch
    {
        Kind.Animation=>clip,
        Kind.Animator=>go.GetComponent<Animator>()?.runtimeAnimatorController,
        Kind.Timeline=>go.GetComponent<PlayableDirector>()?.playableAsset,
        Kind.Audio=>go.GetComponent<AudioSource>()?.clip,
        Kind.VFX=>go.GetComponent<VisualEffect>()?.visualEffectAsset,
        Kind.Particles=>go.GetComponent<ParticleSystem>(),
        _=>null
    };

    internal static double Duration(GameObject go,Kind kind,AnimationClip clip)
    {
        if(!go)return 0;
        var asset=Asset(go,kind,clip);
        if(!asset)return 0;
        return asset switch
        {
            AnimationClip c=>c.length,
            AudioClip a=>a.length,
            PlayableAsset p=>p.duration,
            RuntimeAnimatorController c=>Math.Max(1,c.animationClips.Where(x=>x).Select(x=>x.length).DefaultIfEmpty(1).Max()),
            ParticleSystem ps=>Math.Max(.1,ps.main.duration),
            _=>5
        };
    }

    internal static bool Start(GameObject go,Kind kind,AnimationClip clip=null,double duration=0,
        double speed=1,bool loop=true,double time=0,bool playing=true,bool native=false,MotionSample[] motions=null,uint seed=0)
    {
        feedback="";
        if(!Core.Ready || (!Core.IsServer && PavXGuard.GuestsReadOnly) || !go ||
            !GlobalIdManager.IsRegistered(go) || !PavXContexts.Contains(go) || !PavXContexts.VisibleToLocal(go) ||
            PavXSelectionHandler.IsObjectLocked(go.GetEntityId(),out _))
        {feedback="Select an unlocked object in a connected scene.";return false;}
        var asset=Asset(go,kind,clip);
        if(!asset){feedback="Missing component or asset on "+go.name;return false;}
        if(duration<=0)duration=Duration(go,kind,clip);
        var f=new Frame{id=GlobalIdManager.GetId(go,Core.LocalUser.Nick),kind=kind,
            asset=kind==Kind.Particles?"":Key(asset),time=Math.Clamp(time,0,Math.Max(0,duration)),
            speed=speed,duration=duration,playing=playing,loop=loop,motions=motions,seed=seed!=0?seed:(uint)Guid.NewGuid().GetHashCode()|1u};
        if(!f.Valid() || (kind!=Kind.Particles && f.asset==""))
        {feedback="Choose a saved asset with a valid duration.";return false;}
        Stop();
        if(!Open(Local,go,PavXContexts.Id(go),f,native))return false;
        Broadcast(streams[Local]);
        return true;
    }

    static bool Open(int actor,GameObject go,string room,Frame f,bool native)
    {
        Drop(actor);
        var s=new Stream{target=go,frame=f,received=Now,room=room,native=native};
        try
        {
            if(!native)
            {
                if(streams.Values.Any(x=>x.target==go && x.frame.kind==f.kind))
                {
                    if(actor==Local)feedback="This preview is already playing on another editor.";
                    return false;
                }
                AnimationClip clip=null;
                if(f.kind==Kind.Animation)
                    clip=Clips(go).FirstOrDefault(c=>Key(c)==f.asset);
                var asset=Asset(go,f.kind,clip);
                if(!asset || (f.kind!=Kind.Particles && Key(asset)!=f.asset))
                {
                    if(actor==Local)feedback="Choose an asset linked to the selected object.";
                    return false;
                }
                s.stage=new PavXPreviewStage();
                s.stage.Build(go,f,clip);
                s.stage.Sample(f.time,f);
            }
            if(actor==Local)s.received=Now;
            streams.Add(actor,s);
            return true;
        }
        catch(Exception e)
        {
            s.Dispose();
            feedback="Preview unavailable. "+e.GetBaseException().Message;
            PavXLogManager.Log(feedback,NetLogType.Warning);
            return false;
        }
    }

    internal static void Control(double time,bool playing,double speed,bool loop)
    {
        if(!streams.TryGetValue(Local,out var s) || s.native || !double.IsFinite(time) || !double.IsFinite(speed))return;
        var f=s.frame;
        f.time=Math.Clamp(time,0,f.duration);f.playing=playing;f.speed=Math.Clamp(speed,.05,4);f.loop=loop;
        s.received=Now;
        Broadcast(s);
    }
    internal static void Stop()
    {
        if(!streams.TryGetValue(Local,out var s))return;
        s.frame.stop=true;
        if(Core.Ready)Broadcast(s);
        Drop(Local);
    }
    static void Broadcast(Stream s)
    {
        nextSend=Now+.5;
        s.frame.sent=DateTime.UtcNow.Ticks;
        var msg=new PavXContextMessage{Op="preview",Actor=-1,Key=s.room,Text=JsonUtility.ToJson(s.frame)};
        Send(msg,-1);
    }
    static void Send(PavXContextMessage msg,int except)
    {
        foreach(int id in Core.Peers.Keys)
            if(id!=except && Core.Manager.GetPeerById(id) is NetPeer peer && PavXContexts.Subscribed(peer,msg.Key))
                Core.SendToPeer(peer,msg);
    }

    // LiteNetLib's Ping is half the round trip. Advance once per hop, never on a paused seek.
    internal static void Compensate(Frame f,int ping)=>f.Advance(f.Position(Math.Clamp(ping,0,1500)*.001));

    internal static void Receive(PavXContextMessage msg,NetPeer peer)
    {
        if(msg.Text.Length>1024 || string.IsNullOrEmpty(msg.Key))return;
        Frame f;
        try{f=JsonUtility.FromJson<Frame>(msg.Text);}catch(ArgumentException){return;}
        if(f==null || !f.Valid())return;
        int actor=Core.IsServer?peer.Id:msg.Actor;
        if(actor< -1)return;
        var go=GlobalIdManager.GetObject(f.id);
        double now=Now;
        // A reliable packet may wait behind earlier traffic. Use the peer clock
        // once synchronized, with one-way latency as the initial fallback.
        double age=(DateTime.UtcNow.Ticks+(double)peer.RemoteTimeDelta-f.sent)/TimeSpan.TicksPerMillisecond;
        Compensate(f,peer.RemoteTimeDelta!=0 && age>=0 && age<=1500?(int)Math.Round(age):peer.Ping);
        if(Core.IsServer)
        {
            if(!PavXContexts.Subscribed(peer,msg.Key) || (!f.stop && (PavXGuard.ReadOnly.Contains(actor) ||
                !PavXSession.Allow(actor,f.id) || !(go?PavXContexts.Id(go)==msg.Key:PavXContexts.RemoteObject(f.id,actor)))))return;
            if(!f.stop && throttle.TryGetValue(actor,out var next) && now<next)return;
            if(f.stop)throttle.Remove(actor);else throttle[actor]=now+.008;
            f.sent=DateTime.UtcNow.Ticks;
            Send(new PavXContextMessage{Op="preview",Actor=actor,Key=msg.Key,Text=JsonUtility.ToJson(f)},actor);
        }
        if(f.stop){Drop(actor);return;}
        if(!Enabled(f.kind) || !go || !PavXContexts.VisibleToLocal(go) || PavXContexts.Id(go)!=msg.Key)
        {Drop(actor);return;}
        if(streams.TryGetValue(actor,out var s) && s.target==go && s.frame.kind==f.kind &&
            s.frame.asset==f.asset && s.frame.seed==f.seed)
        {
            double predicted=s.At(now);
            if(f.playing && s.frame.playing && s.frame.speed==f.speed && f.duration==s.frame.duration &&
                Math.Abs(predicted-f.time)<.025)f.Advance(predicted);
            s.frame=f;s.received=now;
        }
        else Open(actor,go,msg.Key,f,false);
    }

    internal static void Tick(double now)
    {
        if(!Core.Ready || EditorApplication.isCompiling || EditorApplication.isUpdating || now<nextFrame)return;
        nextFrame=now+1.0/60;
        if(automatic && Core.Peers.Count>0 && (Core.IsServer || !PavXGuard.GuestsReadOnly))Observe(now);
        if(streams.Count==0)return;
        actors.Clear();actors.AddRange(streams.Keys);
        foreach(var actor in actors)
        {
            if(!streams.TryGetValue(actor,out var s))continue;
            var f=s.frame;
            bool local=actor==Local;
            if(!s.target || !PavXContexts.Contains(s.target) || PavXContexts.Id(s.target)!=s.room ||
                !PavXContexts.VisibleToLocal(s.target) ||
                (local?(!Core.IsServer && PavXGuard.GuestsReadOnly) || PavXSelectionHandler.IsObjectLocked(s.target.GetEntityId(),out _)
                       :now-s.received>3))
            {
                if(local)Stop();else Drop(actor);
                continue;
            }
            double t=s.At(now);
            if(!s.native && f.playing && !f.loop && t>=f.duration)
            {
                if(local)Stop();else Drop(actor);
                continue;
            }
            try
            {
                s.stage?.Sample(t,f);
                if(local && now>=nextSend)
                {
                    f.Advance(t);s.received=now;
                    Broadcast(s);
                }
            }
            catch(Exception e)
            {
                feedback="Preview stopped. "+e.GetBaseException().Message;
                if(local)Stop();else Drop(actor);
            }
        }
    }
}
#endif
