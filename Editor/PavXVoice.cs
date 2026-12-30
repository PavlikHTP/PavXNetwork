using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using System.Threading;
using UnityEditor;
using LiteNetLib;
using Concentus.Structs;
using Concentus.Enums;
using Core=PavXNetworkCore;
#if UNITY_EDITOR_WIN
using NAudio.Wave;
#endif

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static partial class PavXVoice
{
    internal const int Rate=16000, Samples=320;
    internal static OpusEncoder Encoder()
    {
        var codec=OpusEncoder.Create(Rate,1,OpusApplication.OPUS_APPLICATION_VOIP);
        codec.Bitrate=20000;
        codec.Complexity=5;
        codec.UseDTX=true;
        return codec;
    }
    static readonly HashSet<int> listeners=new();
    internal static void Listen(int id,bool on)
    {
        if(on)listeners.Add(id);else listeners.Remove(id);
    }
    static readonly Dictionary<int,(double start,int count)> limits=new();
    static double Now=>EditorApplication.timeSinceStartup;
    internal static bool Enabled {get;private set;}
    internal static bool Talking {get;private set;}
    internal static bool Muted {get;private set;}
    internal static void Mute(bool value)
    {
        Muted=value;
        Subscribe(Enabled && !Muted);
    }
    internal static void Subscribe(bool value)
    {
        if(!Core.IsServer && Core.Ready)
            foreach(int id in Core.Peers.Keys)
                if(Core.Manager.GetPeerById(id) is NetPeer peer)
                    Core.SendToPeer(peer,new PavXContextMessage{Op="listenVoice",Actor=value?1:0});
    }
    internal static volatile string Error="";
    internal static string Speaker="";
    static double until;
    internal static string Status=>Error!=""?Error:Testing?"Local mic test · not sending":Talking?"Transmitting":Now<until?Speaker+" speaking":Enabled?Prompt:"Voice off";
    internal static int Frames;
    internal static void Receive(NetPeer peer,byte[] packet)
    {
        if(!Core.Peers.TryGetValue(peer.Id,out var user) || packet.Length<9 || packet.Length>248)return;
        if(Core.IsServer)
        {
            limits.TryGetValue(peer.Id,out var limit);
            if(Now-limit.start>1)limit=(Now,0);
            if(limit.count>=75)return;
            limits[peer.Id]=(limit.start,limit.count+1);
            BitConverter.GetBytes(peer.Id).CopyTo(packet,0);
            Broadcast(packet,peer.Id);
        }
        int actor=BitConverter.ToInt32(packet,0);
        Frames++;
#if UNITY_EDITOR_WIN
        if(!Enabled || Muted || !Core.Ready || Error!="")return;
        Speaker=Core.IsServer?user.Info.Nick:(PavXPresence.Name(actor)??PavXChat.Name(actor));
        until=Now+.35;
        if(!players.TryGetValue(actor,out var p))
        {
            if(players.Count>=16)return;
            players[actor]=p=new Player{gain=Volume(actor)};
        }
        p.last=Now;
        p.Push(packet);
#endif
    }
    static void Broadcast(byte[] data,int except)
    {
        foreach(int id in Core.Peers.Keys)
            if(id!=except && (!Core.IsServer || listeners.Contains(id)) && Core.Manager.GetPeerById(id) is NetPeer peer)Core.Audio(peer,data);
    }
    internal static void Send(byte[] packet)=>Broadcast(packet,-1);

#if UNITY_EDITOR_WIN
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    static bool Focused()
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out var pid);
        return pid==processId;
    }
    static readonly int processId=System.Diagnostics.Process.GetCurrentProcess().Id;
    static readonly WaveFormat format=new(Rate,16,1);
    static readonly Dictionary<int,Player> players=new();
    static Mic input;
    static double nextSweep;
    sealed class Mic : IDisposable
    {
        readonly WaveInEvent device=new(){WaveFormat=format,BufferMilliseconds=20,NumberOfBuffers=3};
        readonly OpusEncoder encoder=Encoder();
        readonly short[] pcm=new short[Samples];
        readonly byte[] encoded=new byte[240];
        internal readonly ConcurrentQueue<byte[]> pending=new();
        internal volatile bool live;
        readonly bool test=Testing,automatic=automaticMode;
        internal volatile float level=-80;
        internal volatile bool active;
        int sequence,hang;
        internal bool Allowed()=>Focused() && (test || automatic || Down(binding));
        internal void Start()
        {
            device.DeviceNumber=DeviceIndex(true);
            device.DataAvailable+=Capture;
            device.RecordingStopped+=(s,e)=>{if(live && e.Exception!=null)Error=e.Exception.Message;};
            live=true;
            device.StartRecording();
        }
        void Capture(object sender,WaveInEventArgs e)
        {
            if(!live || !Allowed())return;
            try
            {
                for(int pos=0;pos+Samples*2<=e.BytesRecorded;pos+=Samples*2)
                {
                    Buffer.BlockCopy(e.Buffer,pos,pcm,0,Samples*2);
                    level=Adjust(pcm,Samples,inputGain);
                    if(test)continue;
                    active=!automatic || Gate(level,threshold,ref hang);
                    if(!active || inputGain==0)continue;
                    int n=encoder.Encode(pcm,0,Samples,encoded,0,encoded.Length);
                    if(n<=2)continue;
                    var packet=new byte[n+8];
                    BitConverter.GetBytes(-1).CopyTo(packet,0);
                    BitConverter.GetBytes(++sequence).CopyTo(packet,4);
                    Buffer.BlockCopy(encoded,0,packet,8,n);
                    while(pending.Count>=4)pending.TryDequeue(out _);
                    pending.Enqueue(packet);
                }
            }
            catch(Exception ex){Error=ex.Message;}
        }
        public void Dispose()
        {
            live=false;
            device.DataAvailable-=Capture;
            ThreadPool.QueueUserWorkItem(_=>{try{device.Dispose();}catch(Exception){}});
        }
    }

    sealed class Player : IDisposable
    {
        readonly ConcurrentQueue<byte[]> queue=new();
        readonly object gate=new();
        readonly int outputDevice=DeviceIndex(false);
        int running,previous;
        bool closed;
        WaveOutEvent output;
        BufferedWaveProvider buffer;
        OpusDecoder decoder;
        readonly short[] pcm=new short[Samples];
        readonly byte[] bytes=new byte[Samples*2];
        internal volatile int gain;
        internal double last;
        internal void Push(byte[] packet)
        {
            while(queue.Count>=5)queue.TryDequeue(out _);
            queue.Enqueue(packet);
            Schedule();
        }
        void Schedule()
        {
            if(Interlocked.Exchange(ref running,1)==0)ThreadPool.QueueUserWorkItem(Drain);
        }
        void Drain(object state)
        {
            try
            {
                lock(gate)
                {
                    if(closed){queue.Clear();return;}
                    if(output==null)
                    {
                        decoder=OpusDecoder.Create(Rate,1);
                        buffer=new BufferedWaveProvider(format){BufferLength=Samples*2*6,DiscardOnBufferOverflow=true};
                        output=new WaveOutEvent{DeviceNumber=outputDevice,DesiredLatency=60,NumberOfBuffers=3};
                        output.Init(buffer);
                        output.Play();
                    }
                    while(queue.TryDequeue(out var packet))
                    {
                        int seq=BitConverter.ToInt32(packet,4);
                        if(buffer.BufferedBytes>Samples*2*4)buffer.ClearBuffer();
                        if(previous>0 && seq==previous+2)Decode(null,0,0);
                        previous=seq;
                        Decode(packet,8,packet.Length-8);
                    }
                }
            }
            catch(Exception ex){Error=ex.Message;queue.Clear();}
            finally{Interlocked.Exchange(ref running,0);if(!queue.IsEmpty)Schedule();}
        }
        void Decode(byte[] packet,int offset,int length)
        {
            int n=decoder.Decode(packet,offset,length,pcm,0,Samples,false);
            Adjust(pcm,n,outputGain*gain/100);
            Buffer.BlockCopy(pcm,0,bytes,0,n*2);
            buffer.AddSamples(bytes,0,n*2);
        }
        public void Dispose()=>ThreadPool.QueueUserWorkItem(_=>{
            lock(gate){closed=true;try{output?.Dispose();}catch(Exception){}}
        });
    }
    static void StopMic()
    {
        input?.Dispose();input=null;Talking=false;
    }
#endif
    internal static void Enable(bool value)
    {
        bool changed=Enabled!=value;
        Enabled=value;Error="";
#if UNITY_EDITOR_WIN
        if(changed)Subscribe(value && !Muted);
        if(!value)
        {
            StopTest();StopMic();
            foreach(var p in players.Values)p.Dispose();
            players.Clear();
        }
#else
        Enabled=false;
#endif
    }
    internal static void Tick()
    {
#if UNITY_EDITOR_WIN
        if(!Enabled || Testing)return;
        if(Error!="" || bindingNow || !Focused() || !WantsMic())
            StopMic();
        else if(input==null)
        {
            try{input=new Mic();input.Start();}
            catch(Exception e){Error=e.Message;StopMic();}
        }
        Talking=input!=null && input.active && inputGain>0;
        if(input!=null && input.Allowed())while(input.pending.TryDequeue(out var frame))Send(frame);
        if(players.Count>0 && Now>=nextSweep)
        {
            nextSweep=Now+1;
            foreach(var p in players.Where(x=>Now-x.Value.last>3).ToArray())
            {players.Remove(p.Key);p.Value.Dispose();}
        }
#endif
    }
    static readonly Dictionary<int,int> volumes=new();
    internal static int Volume(int actor)=>volumes.TryGetValue(actor,out int value)?value:100;
    internal static void SetVolume(int actor,int value)
    {
        volumes[actor]=Math.Clamp(value,0,200);
#if UNITY_EDITOR_WIN
        if(players.TryGetValue(actor,out var player))player.gain=volumes[actor];
#endif
    }
    internal static void Forget(int actor)
    {
        volumes.Remove(actor);
#if UNITY_EDITOR_WIN
        if(players.Remove(actor,out var player))player.Dispose();
#endif
    }
    internal static void Close(int id)
    {
        if(!Core.IsServer){Reset();return;}
        listeners.Remove(id);
        limits.Remove(id);
        Forget(id);
    }
    internal static void Reset(){volumes.Clear();Enabled=false;Enable(false);listeners.Clear();limits.Clear();Frames=0;until=0;Muted=false;}
}
