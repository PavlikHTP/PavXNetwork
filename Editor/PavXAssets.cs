#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using LiteNetLib;
using Core=PavXNetworkCore;

// Control messages bypass the scene queue so simultaneous transfers cannot deadlock.
public class PavXFile
{
    public string Op { get; set; }
    public string Id { get; set; }
    public string Ext { get; set; }
    public string Digest { get; set; }
    public int Size { get; set; }
    public int Offset { get; set; }
    public byte[] Bytes { get; set; }
}
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class PavXAssets
{
    public static bool Enabled;
    const int Max=128*1024*1024, Part=16384;
    const string Dir="Assets/PavXShared";
    static readonly HashSet<string> allowed=new HashSet<string>{
        ".prefab",".mat",".png",".jpg",".jpeg",".tga",".fbx",".obj",".wav",".ogg",".mp3",".anim",".controller",".physicmaterial"};
    sealed class Output
    {
        public Queue<object> queue=new Queue<object>();
        public HashSet<string> known=new HashSet<string>();
        public string deferred;
        public int pending;
        public PavXFile offer;
        public byte[] file;
        public int cursor=-1;
        public double deadline;
    }
    sealed class Input
    {
        public string id,ext,digest;
        public byte[] bytes;
        public int count;
    }
    static readonly Dictionary<NetPeer,Output> outputs=new Dictionary<NetPeer,Output>();
    static readonly Dictionary<NetPeer,Input> inputs=new Dictionary<NetPeer,Input>();
    static readonly Dictionary<NetPeer,long> totals=new Dictionary<NetPeer,long>();
    public static long ReceivedBytes {get; private set;}
    public static int Imported {get; private set;}
    public static int Queued => outputs.Values.Sum(o=>o.queue.Count + (o.offer==null?0:1));
    public static int Receiving => inputs.Count;
    public static void Close(NetPeer peer){outputs.Remove(peer);inputs.Remove(peer);totals.Remove(peer);}
    public static void Reset(){outputs.Clear();inputs.Clear();totals.Clear();ReceivedBytes=0;Imported=0;}
    public static string Digest(byte[] bytes)
    {
        using(var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","");
    }
    static bool ValidId(string id) => id!=null && Regex.IsMatch(id,@"\A[a-f0-9]{32}\z");
    static bool Safe(string path)
    {
        if(string.IsNullOrEmpty(path) || !path.StartsWith("Assets/",StringComparison.Ordinal) ||
            !allowed.Contains(Path.GetExtension(path).ToLowerInvariant()) || path.Contains("..") || path.Contains("\\"))return false;
        for(var p=path;p!=null && p!="Assets";p=Path.GetDirectoryName(p)?.Replace('\\','/'))
            if((File.Exists(p)||Directory.Exists(p)) && (File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
    public static byte[] Bundle(string path)
    {
        if(!Safe(path) || !File.Exists(path) || !File.Exists(path+".meta")) return null;
        long size=new FileInfo(path).Length, meta=new FileInfo(path+".meta").Length;
        if(size<1 || meta<1 || meta>4194304 || size+meta+4>Max)return null;
        var result=new byte[checked((int)(size+meta+4))];
        Buffer.BlockCopy(BitConverter.GetBytes((int)meta),0,result,0,4);
        void ReadInto(string file,int start,int length)
        {
            using var input=File.OpenRead(file);
            if(input.Length!=length)throw new IOException("Asset changed: "+file);
            while(length>0)
            {
                int read=input.Read(result,start,length);
                if(read==0)throw new EndOfStreamException();
                start+=read;length-=read;
            }
        }
        ReadInto(path+".meta",4,(int)meta);
        ReadInto(path,4+(int)meta,(int)size);
        return result;
    }
    static string Existing(string id)
    {
        var path=AssetDatabase.GUIDToAssetPath(id);
        // Unity may keep GUID mappings until the next Editor restart after deletion.
        if(!string.IsNullOrEmpty(path) && path.StartsWith("Assets/") && !File.Exists(path) &&
           !File.Exists(path+".meta") && !Directory.Exists(path))return "";
        return path;
    }
    public static string Import(string id,string ext,string digest,byte[] data)
    {
        if(!ValidId(id)||!allowed.Contains(ext)||data==null||data.Length<6||data.Length>Max||Digest(data)!=digest)
            throw new InvalidDataException("Invalid asset");
        var n=BitConverter.ToInt32(data,0);
        if(n<1||n>4194304||n+4>=data.Length)throw new InvalidDataException("Invalid meta size");
        var meta=Encoding.UTF8.GetString(data,4,n);
        var matches=Regex.Matches(meta,@"(?m)^guid: ([0-9a-f]{32})\r?$");
        if(matches.Count!=1 || matches[0].Groups[1].Value!=id || meta.Contains("ScriptedImporter:") ||
           meta.Contains("PluginImporter:") || meta.Contains("folderAsset: yes")) throw new InvalidDataException("Invalid meta");
        string path=Dir+"/"+id+ext;
        if(!Safe(path))throw new IOException("Unsafe import path");
        string old=Existing(id);
        var stamp="Library/PavXHashes/"+id;
        bool update=old==path && File.Exists(stamp);
        if(update)
        {
            var current=Bundle(path);
            if(current==null || Digest(current)!=File.ReadAllText(stamp))throw new IOException("Local asset was edited");
        }
        else if(!string.IsNullOrEmpty(old)||File.Exists(path)||File.Exists(path+".meta"))
            throw new IOException("Local asset conflict");
        if(!AssetDatabase.IsValidFolder(Dir))
        {
            if(Directory.Exists(Dir)) AssetDatabase.Refresh();
            else AssetDatabase.CreateFolder("Assets","PavXShared");
            if(!AssetDatabase.IsValidFolder(Dir) || !Safe(path))throw new IOException("Cannot create asset directory");
        }
        Directory.CreateDirectory("Library/PavXHashes");
        string tmp="Library/PavXHashes/"+Guid.NewGuid().ToString("N");
        using(var file=File.Create(tmp))file.Write(data,n+4,data.Length-n-4);
        using(var file=File.Create(tmp+".meta"))file.Write(data,4,n);
        bool wroteMeta=false,wroteBody=false;
        try
        {
            if(update)File.Replace(tmp+".meta",path+".meta",tmp+".oldmeta");
            else File.Move(tmp+".meta",path+".meta");
            wroteMeta=true;
            if(update)File.Replace(tmp,path,tmp+".old");
            else File.Move(tmp,path);
            wroteBody=true;
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            if(AssetDatabase.AssetPathToGUID(path)!=id || !AssetDatabase.LoadMainAssetAtPath(path))
                throw new IOException("Import failed");
            File.WriteAllText(stamp,Digest(Bundle(path)));
        }
        catch
        {
            if(wroteBody){if(update)File.Replace(tmp+".old",path,null);else File.Delete(path);}
            if(wroteMeta){if(update)File.Replace(tmp+".oldmeta",path+".meta",null);else File.Delete(path+".meta");}
            AssetDatabase.Refresh();
            throw;
        }
        return path;
    }
    internal static void Retry(NetPeer peer)
    {
        if(outputs.TryGetValue(peer,out var output)) output.known.Clear();
    }
    public static void Invalidate(string path)
    {
        foreach(var output in outputs.Values) output.known.Remove(path);
    }
    public static void Enqueue(NetPeer peer,object message,byte[] packet)
    {
        if(!Enabled){Core.Raw(peer,packet);return;}
        if(!outputs.TryGetValue(peer,out var o)) outputs[peer]=o=new Output();
        string path=null;
        if(message is ObjectSpawnMessage spawn && spawn.AssetPath?.StartsWith("root:")==true)
            path=AssetDatabase.GUIDToAssetPath(spawn.AssetPath.Substring(5));
        if(message is ComponentUpdateMessage field && field.Value?.StartsWith("GlobalObjectId_V1-")==true &&
            GlobalObjectId.TryParse(field.Value,out var global))path=AssetDatabase.GUIDToAssetPath(global.assetGUID.ToString());
        if(message is PavXPrefab operation && operation.Op=="apply")path=AssetDatabase.GUIDToAssetPath(operation.Guid);
        void Offer(string asset)
        {
            if(string.IsNullOrEmpty(asset) || o.known.Contains(asset) || !Safe(asset)) return;
            foreach(var dep in AssetDatabase.GetDependencies(asset,true).Where(x=>x!=asset).Concat(new[]{asset}))
                if(Safe(dep) && o.known.Add(dep)) o.queue.Enqueue(dep);
        }
        Offer(path);
        if(message is ComponentUpdateMessage update && update.Value?.StartsWith(PavXFieldTree.Prefix,StringComparison.Ordinal)==true)
        {
            try { foreach(var dep in PavXFieldTree.Dependencies(update.Value)) Offer(dep); }
            catch(FormatException) { }
            catch(ArgumentException) { }
        }
        if(o.offer==null && o.deferred==null && o.queue.Count==0){Core.Raw(peer,packet);return;}
        if(message is CameraMessage)return;
        if((o.pending+=packet.Length)>128*1024*1024){peer.Disconnect();return;}
        o.queue.Enqueue(packet);
    }
    public static void Tick(double now)
    {
        foreach(var pair in outputs.ToArray())
        {
            var peer=pair.Key;var o=pair.Value;
            try
            {
                if(o.offer!=null)
                {
                    if(now>o.deadline)throw new TimeoutException("Asset timeout");
                    for(int i=0;i<4 && o.cursor>=0;i++)
                    {
                        int n=Math.Min(Part,o.file.Length-o.cursor);
                        var bytes=new byte[n];Buffer.BlockCopy(o.file,o.cursor,bytes,0,n);
                        Core.Control(peer,new PavXFile{Op="part",Id=o.offer.Id,Offset=o.cursor,Bytes=bytes});
                        o.cursor+=n;
                        o.deadline=now+600;
                        if(o.cursor==o.file.Length)o.cursor=-1;
                    }
                    continue;
                }
                for(int i=0;i<256 && (o.deferred!=null || o.queue.Count>0);i++)
                {
                    var item=o.deferred ?? o.queue.Dequeue();
                    if(item is byte[] data){o.pending-=data.Length;Core.Raw(peer,data);continue;}
                    var path=(string)item;
                    if(outputs.Values.Sum(item=>(long)(item.file?.Length??0))>384L*1024*1024)
                    {
                        o.deferred=path;
                        break;
                    }
                    o.deferred=null;
                    o.file=Bundle(path);
                    if(o.file==null){PavXLogManager.Log("Skipped missing or oversized asset: "+path,NetLogType.Warning);continue;}
                    o.offer=new PavXFile {Op="offer",Id=AssetDatabase.AssetPathToGUID(path),Ext=Path.GetExtension(path).ToLowerInvariant(),
                        Size=o.file.Length,Digest=Digest(o.file)};
                    o.deadline=now+600;
                    Core.Control(peer,o.offer);
                    break;
                }
            }
            catch(Exception e){Debug.LogWarning(e.Message);Close(peer);peer.Disconnect();}
        }
    }
    public static void Receive(PavXFile f,NetPeer peer)
    {
        if(!ValidId(f.Id)) throw new InvalidDataException("Invalid asset id");
        void Reply(string op)=>Core.Control(peer,new PavXFile{Op=op,Id=f.Id});
        if(f.Op=="offer")
        {
            if(!Enabled || (Core.IsServer && PavXGuard.ReadOnly.Contains(peer.Id))){Reply("skip");return;}
            if(inputs.ContainsKey(peer)||!allowed.Contains(f.Ext)||f.Size<6||f.Size>Max||f.Digest?.Length!=64)
                throw new InvalidDataException("Invalid asset offer");
            var path=Existing(f.Id);
            if(!string.IsNullOrEmpty(path))
            {
                var old=Bundle(path);
                if(old!=null && Digest(old)==f.Digest){Reply("skip");return;}
                if(Core.IsServer || path!=Dir+"/"+f.Id+f.Ext)
                {
                    Debug.LogWarning("[PavX] Keeping local version of "+path);
                    Reply("skip");return;
                }
            }
            totals.TryGetValue(peer,out var total);
            if(total+f.Size>8L*1024*1024*1024 || inputs.Values.Sum(i=>(long)i.bytes.Length)+f.Size>512L*1024*1024)
            {
                PavXLogManager.Log("Asset skipped: session or memory limit reached",NetLogType.Warning);
                Reply("skip");return;
            }
            totals[peer]=total+f.Size;
            inputs[peer]=new Input{id=f.Id,ext=f.Ext,digest=f.Digest,bytes=new byte[f.Size]};
            Reply("get");return;
        }
        if(f.Op=="part")
        {
            if(!Enabled || (Core.IsServer && PavXGuard.ReadOnly.Contains(peer.Id)) || !inputs.TryGetValue(peer,out var x)||x.id!=f.Id||f.Offset!=x.count||
                f.Bytes==null||f.Bytes.Length==0||f.Bytes.Length>Part||x.count+f.Bytes.Length>x.bytes.Length)
                throw new InvalidDataException("Bad asset chunk");
            Buffer.BlockCopy(f.Bytes,0,x.bytes,x.count,f.Bytes.Length);x.count+=f.Bytes.Length;ReceivedBytes+=f.Bytes.Length;PavXRecovery.Progress();
            if(x.count==x.bytes.Length)
            {
                inputs.Remove(peer);
                var path=Import(x.id,x.ext,x.digest,x.bytes);
                Invalidate(path);
                Imported++;
                Reply("done");
            }
            return;
        }
        if(!outputs.TryGetValue(peer,out var output) || output.offer?.Id!=f.Id)throw new InvalidDataException("Unexpected file response");
        if(f.Op=="get")output.cursor=0;
        else if(f.Op=="skip"||f.Op=="done"){output.offer=null;output.file=null;output.cursor=-1;}
        else throw new InvalidDataException("Unknown file message");
    }
}
#endif
