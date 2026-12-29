using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Threading;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEngine;
using Core=PavXNetworkCore;
using Op=PavXProjectChannel.Op;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXSnapshotTcp
{
    // One immutable disk snapshot can be forwarded to several subscribers.
    internal sealed class Snapshot : IDisposable
    {
        internal readonly string file;
        internal string index=>file+".ids";
        internal Task ready=Task.CompletedTask;
        internal void CopySaved(string source)
        {
            // Pin this revision before returning to the editor.
            var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            Retain();
            ready=Task.Run(()=>{
                try
                {
                    using(input)
                    using(var output=File.Create(file))input.CopyTo(output);
                }
                finally{Dispose();}
            });
        }
        int references=1;
        internal Snapshot()
        {
            string root=Path.GetFullPath("Library/PavX/Transfers");
            Directory.CreateDirectory(root);
            file=Path.Combine(root,Guid.NewGuid().ToString("N")+".unity");
        }
        internal Snapshot Retain(){Interlocked.Increment(ref references);return this;}
        public void Dispose()
        {
            if(Interlocked.Decrement(ref references)!=0)return;
            foreach(string path in new[]{file,index,file+".meta"})
                try{File.Delete(path);}catch(IOException e){Debug.LogWarning(e.Message);}
        }
    }

    sealed class Job
    {
        internal NetPeer peer;
        internal PavXAssetTcp.Pipe pipe;
        internal Snapshot snapshot;
        internal Func<Snapshot,IEnumerator<bool>> install;
        internal IEnumerator<bool> steps;
        internal string basis;
        internal Action cancel;
        internal volatile bool cancelled;
        internal bool started;
        internal long reused;
        internal Task task;
        internal long deferred;
        internal Queue<byte[]> queue=new();
        internal long size,wire,received,reported;
        bool aborted;
        // Exchange a bounded batch of base hashes. A zero payload means reuse
        // the block at this offset. The final digest covers the entire image.
        void TransferBlocks(PavXProjectChannel tcp,Stream stream,Stream original,long length,bool send,HashAlgorithm sha)
        {
            const int batch=32;
            var hashes=new byte[32*batch];
            using var block=SHA256.Create();
            int capacity=tcp.Data.Length;
            for(long offset=0;offset<length;)
            {
                int count=(int)Math.Min(batch,1+(length-offset-1)/capacity);
                int bytes=0;
                if(send)
                {
                    bytes=tcp.Receive(Op.Need);
                    if(bytes==1){aborted=true;return;}
                    if(bytes>count*32 || bytes%32!=0)throw new IOException("Invalid scene block index");
                    Buffer.BlockCopy(tcp.Data,0,hashes,0,bytes);
                }
                else
                {
                    if(cancelled){tcp.Send(Op.Need,1);aborted=true;return;}
                    if(original!=null)
                    {
                        original.Position=offset;
                        for(int i=0;i<count;i++)
                        {
                            int n=(int)Math.Min(length-original.Position,capacity);
                            if(original.Length-original.Position<n)break;
                            PavXProjectChannel.ReadAll(original,tcp.Data,0,n);
                            block.ComputeHash(tcp.Data,0,n).CopyTo(hashes,bytes);
                            bytes+=32;
                        }
                        original.Position=offset;
                    }
                    Buffer.BlockCopy(hashes,0,tcp.Data,0,bytes);
                    tcp.Send(Op.Need,bytes);
                }
                for(int i=0;i<count;i++)
                {
                    pipe.Token.ThrowIfCancellationRequested();
                    int n=(int)Math.Min(length-offset,capacity);
                    if(send)
                    {
                        PavXProjectChannel.ReadAll(stream,tcp.Data,0,n);
                        sha.TransformBlock(tcp.Data,0,n,null,0);
                        bool match=i*32<bytes && hashes.AsSpan(i*32,32).SequenceEqual(block.ComputeHash(tcp.Data,0,n));
                        tcp.Send(Op.Payload,match?0:n);
                    }
                    else
                    {
                        int actual=tcp.Receive(Op.Payload);
                        if(actual==0 && i*32<bytes)
                        {
                            original.Position=offset;
                            PavXProjectChannel.ReadAll(original,tcp.Data,0,n);
                            reused+=n;
                        }
                        else if(actual!=n)throw new IOException("Invalid scene block");
                        sha.TransformBlock(tcp.Data,0,n,null,0);
                        stream.Write(tcp.Data,0,n);
                    }
                    offset+=n;
                    Interlocked.Add(ref received,n);
                }
            }
        }
        internal void Run()
        {
            snapshot.ready.GetAwaiter().GetResult();
            var tcp=pipe.Open();
            bool send=install==null;
            foreach(var path in new[]{snapshot.index,snapshot.file})
            {
                using var sha=SHA256.Create();
                using var stream=send?File.OpenRead(path):new FileStream(path,FileMode.CreateNew,FileAccess.Write);
                long length;
                if(send)
                {
                    length=stream.Length;
                    BitConverter.GetBytes(length).CopyTo(tcp.Data,0);
                    tcp.Send(Op.Index,8);
                }
                else
                {
                    tcp.Receive(Op.Index,8);
                    length=BitConverter.ToInt64(tcp.Data,0);
                    if(length<=0 || length>new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace-64L*1024*1024)throw new IOException("Invalid snapshot length or insufficient disk space");
                }
                Interlocked.Add(ref size,length);
                using var original=!send && path==snapshot.file && File.Exists(basis)
                    ?new FileStream(basis,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete):null;
                TransferBlocks(tcp,stream,original,length,send,sha);
                if(aborted)return;
                sha.TransformFinalBlock(Array.Empty<byte>(),0,0);
                if(send)
                {
                    sha.Hash.CopyTo(tcp.Data,0);
                    tcp.Send(Op.End,32);
                }
                else
                {
                    tcp.Receive(Op.End,32);
                    if(!sha.Hash.SequenceEqual(tcp.Data.Take(32)))throw new IOException("Scene SHA-256 mismatch");
                }
            }
            if(send)tcp.Receive(Op.Receipt,0);
            else tcp.Send(Op.Receipt,0);
            wire=tcp.WireBytes;
        }
    }
    static readonly List<Job> jobs=new();
    static readonly Dictionary<NetPeer,Job> incoming=new();
    internal static long LastReused {get;private set;}
    internal static long LastReceived {get;private set;}
    internal static void Start(NetPeer peer,string token,Snapshot snapshot,Func<Snapshot,IEnumerator<bool>> install=null,string basis=null,Action cancel=null)
    {
        if(!Guid.TryParseExact(token,"N",out _) || !Core.Peers.ContainsKey(peer.Id))throw new IOException("Invalid snapshot route");
        var pipe=PavXAssetTcp.Snapshot(peer,Core.IsServer,Core.SnapshotSecret(peer,token));
        var job=new Job{peer=peer,pipe=pipe,snapshot=snapshot.Retain(),install=install,basis=basis,cancel=cancel};
        if(install!=null)incoming.Add(peer,job);
        jobs.Add(job);
        job.task=Task.Run(job.Run);
    }
    // Preserve ordering with subsequent UDP edits and the initial Loaded marker.
    internal static bool Defer(NetPeer peer,NetDataReader reader)
    {
        if(!incoming.TryGetValue(peer,out var job))return false;
        if((job.deferred+=reader.AvailableBytes)>32*1024*1024 || job.queue.Count>=65536)
            throw new IOException("Too many pending edits during scene transfer");
        job.queue.Enqueue(reader.GetRemainingBytes());
        return true;
    }
    static Job Current=>jobs.FirstOrDefault(x=>x.install!=null)??jobs.FirstOrDefault();
    internal static bool Active=>jobs.Count>0;
    internal static bool CanCancel=>Current is {cancel:not null,started:false,cancelled:false};
    internal static void Cancel(){if(CanCancel)Current.cancelled=true;}
    internal static float Progress
    {
        get
        {
            var job=Current;
            if(job==null)return 0;
            long total=Interlocked.Read(ref job.size);
            return total<=0?0:Math.Min(1f,(float)Interlocked.Read(ref job.received)/total);
        }
    }
    internal static string Status=>Current switch
    {
        null=>"",
        {cancelled:true}=>"Cancelling scene transfer…",
        {started:true}=>"Opening scene and applying edits…",
        {install:null}=>"Sending scene…",
        _=>"Downloading and verifying scene…"
    };
    internal static void Poll()
    {
        if(jobs.Count==0)return;
        foreach(var job in jobs.ToArray())
        {
            if(!jobs.Contains(job))continue;
            long progress=Interlocked.Read(ref job.received);
            if(progress!=job.reported){job.reported=progress;PavXRecovery.Progress();}
            if(!job.task.IsCompleted)continue;
            try
            {
                job.task.GetAwaiter().GetResult();
                if(job.install!=null)
                {
                    if(!job.started)
                    {
                        job.started=true;
                        if(job.cancelled)job.cancel();
                        else
                        {
                            LastReceived=job.size;LastReused=job.reused;
                            Debug.Log($"[PavX] Scene TCP verified {job.size} bytes, wire {job.wire} bytes, reused {job.reused} bytes");
                            job.steps=job.install(job.snapshot);
                        }
                    }
                    if(job.steps!=null && job.steps.MoveNext())continue;
                }
            }
            catch(Exception e)
            {
                Debug.LogWarning("[PavX] Scene transfer failed. "+e.GetBaseException().Message);
                job.peer.Disconnect();
                job.queue.Clear();
            }
            if(!jobs.Remove(job))continue;
            if(job.install!=null)incoming.Remove(job.peer);
            try
            {
                while(job.queue.Count>0)Core.Receive(job.peer,new NetDataReader(job.queue.Dequeue()));
            }
            catch(Exception e){Debug.LogWarning(e.Message);job.peer.Disconnect();}
            finally{Release(job);}
        }
    }
    static void Release(Job job)
    {
        job.steps?.Dispose();
        PavXAssetTcp.Release(job.pipe);
        if(job.task.IsCompleted)job.snapshot.Dispose();
        else job.task.ContinueWith(t=>{_ = t.Exception;job.snapshot.Dispose();});
    }
    internal static void Close(NetPeer peer)
    {
        incoming.Remove(peer);
        foreach(var job in jobs.Where(x=>x.peer==peer).ToArray())if(jobs.Remove(job))Release(job);
    }
    internal static void Reset()
    {
        foreach(var job in jobs)Release(job);
        jobs.Clear();incoming.Clear();LastReceived=LastReused=0;
    }
}
