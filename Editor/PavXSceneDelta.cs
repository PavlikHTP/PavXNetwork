using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using LiteNetLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXSceneDelta
{
    internal static bool ForceSnapshot;
    internal static int Bound,Bytes;
    internal static double Started;
    const int Max=128*1024*1024;
    static readonly Dictionary<NetPeer,Dictionary<string,string>> bases=new();
    static MemoryStream pending;
    static string context;
    internal static void Clear(){bases.Clear();pending=null;Bound=Bytes=0;}
    internal static void Close(NetPeer peer){bases.Remove(peer);if(!Core.IsServer)pending=null;}
    internal static void Prepare(NetPeer peer,Dictionary<string,string> paths)
    {
        bases[peer]=paths;
        Started=EditorApplication.timeSinceStartup;
        Bound=Bytes=0;
    }

    // Unity text scenes consist of independently serialized YAML documents.
    // Index their offsets, verifying matches byte for byte before reusing a range.
    static IEnumerable<(int offset,int size,uint key)> Blocks(byte[] data)
    {
        int start=0;
        uint key=2166136261;
        for(int i=0;i<data.Length;i++)
        {
            if(i>start && data[i]==45 && data[i-1]==10 && i+4<data.Length && data[i+1]==45 && data[i+2]==45 && data[i+4]==33)
            {
                yield return (start,i-start,key);
                start=i;key=2166136261;
            }
            key=unchecked((key^data[i])*16777619);
        }
        if(start<data.Length)yield return (start,data.Length-start,key);
    }
    static void Patch(BinaryWriter w,byte[] source,byte[] target)
    {
        var index=new Dictionary<(int,uint),int>();
        foreach(var b in Blocks(source))index[(b.size,b.key)]=b.offset;
        int offset=-1,size=0;
        void Flush(){if(size>0){w.Write(size);w.Write(offset);}size=0;}
        foreach(var b in Blocks(target))
        {
            if(index.TryGetValue((b.size,b.key),out int found) &&
                source.AsSpan(found,b.size).SequenceEqual(target.AsSpan(b.offset,b.size)))
            {
                if(offset+size!=found){Flush();offset=found;}
                size+=b.size;
            }
            else{Flush();w.Write(-b.size);w.Write(target,b.offset,b.size);}
        }
        Flush();w.Write(0);
    }
    static GameObject[] Objects(Scene scene)=>scene.GetRootGameObjects()
        .SelectMany(root=>root.GetComponentsInChildren<Transform>(true))
        .Select(t=>t.gameObject).Where(go=>go.hideFlags==HideFlags.None && !go.name.StartsWith(PavXTags.RemoteCameraPrefix)).ToArray();
    static byte[] Shape(GameObject[] all)
    {
        using var buffer=new MemoryStream();
        using var w=new BinaryWriter(buffer,Encoding.UTF8,true);
        foreach(var go in all){w.Write(go.name);w.Write(go.transform.childCount);w.Write(go.transform is RectTransform);}
        using var sha=SHA256.Create();
        buffer.Position=0;
        return sha.ComputeHash(buffer);
    }
    static byte[] Digest(byte[] bytes){using var sha=SHA256.Create();return sha.ComputeHash(bytes);}
    static byte[] Build(Scene scene,string hash)
    {
        var all=Objects(scene);
        using var buffer=new MemoryStream();
        using var w=new BinaryWriter(buffer);
        w.Write(scene.path);
        w.Write(hash);
        w.Write(scene.isDirty);
        if(scene.isDirty)
        {
            string temp="Assets/PavX-copy-"+Guid.NewGuid().ToString("N")+".unity";
            try
            {
                if(!EditorSceneManager.SaveScene(scene,temp,true) || new FileInfo(temp).Length>Max)return null;
                var saved=File.ReadAllBytes(PavXTeam.Blob(PavXTeam.Root,hash));
                var current=File.ReadAllBytes(temp);
                w.Write(Digest(current));
                Patch(w,saved,current);
                if(buffer.Length>Math.Max(65536,current.Length/2))return null;
            }
            finally{if(File.Exists(temp))AssetDatabase.DeleteAsset(temp);}
        }
        w.Write(Shape(all));
        w.Write(all.Length);
        foreach(var go in all)w.Write(Guid.Parse(GlobalIdManager.GetId(go,Core.LocalUser.Nick)).ToByteArray());
        return buffer.Length<=Max?buffer.ToArray():null;
    }
    internal static bool Send(NetPeer peer,Scene scene,string key,bool primary)
    {
        if(ForceSnapshot || !bases.TryGetValue(peer,out var paths) || !paths.TryGetValue(scene.path,out var hash))return false;
        byte[] bytes;
        try
        {
            if(new FileInfo(scene.path).Length>Max)return false;
            bytes=Build(scene,hash);
        }
        catch(Exception ex){Debug.LogWarning("[PavX] Using full snapshot. "+ex.Message);return false;}
        if(bytes==null)return false;
        for(int i=0;i<bytes.Length;i+=18000)
        {
            int length=Math.Min(18000,bytes.Length-i);
            Core.SendToPeer(peer,new PavXContextMessage{Op="sceneDelta",Key=key,Actor=i,
                Text=Convert.ToBase64String(bytes,i,length)});
        }
        Core.SendToPeer(peer,new PavXContextMessage{Op=primary?"openPrimary":"openScene",Key=key,Actor=bytes.Length});
        return true;
    }
    internal static void Append(PavXContextMessage m)
    {
        if(!PavXRecovery.Receiving || !PavXTeam.Enabled || Core.IsServer)return;
        if(m.Actor==0){pending=new MemoryStream();context=m.Key;}
        if(pending==null || context!=m.Key || pending.Length!=m.Actor || m.Text.Length>24000)throw new IOException("Invalid scene range");
        var chunk=Convert.FromBase64String(m.Text);
        if(pending.Length+chunk.Length>Max)throw new IOException("Oversized scene patch");
        pending.Write(chunk,0,chunk.Length);
        PavXRecovery.Progress();
    }
    static byte[] Restore(BinaryReader r,byte[] source)
    {
        byte[] digest=r.ReadBytes(32);
        using var output=new MemoryStream();
        for(int size;(size=r.ReadInt32())!=0;)
        {
            if(output.Length+Math.Abs((long)size)>Max)throw new IOException("Invalid scene size");
            if(size>0)output.Write(source,r.ReadInt32(),size);
            else output.Write(r.ReadBytes(-size),0,-size);
        }
        var result=output.ToArray();
        if(!Digest(result).SequenceEqual(digest))throw new IOException("Invalid scene patch");
        return result;
    }
    internal static Scene Open(NetPeer peer,PavXContextMessage m,out string title)
    {
        if(!PavXRecovery.Receiving || pending==null || context!=m.Key || pending.Length!=m.Actor ||
            !bases.TryGetValue(peer,out var paths))throw new IOException("Unexpected scene patch");
        using var stream=pending;
        pending=null;
        stream.Position=0;
        using var r=new BinaryReader(stream);
        title=r.ReadString();
        if(!paths.TryGetValue(title,out var hash) || hash!=r.ReadString())throw new IOException("Scene base unavailable");
        var blob=PavXTeam.Blob(PavXTeam.Root,hash);
        if(new FileInfo(blob).Length>Max)throw new IOException("Oversized scene");
        var source=File.ReadAllBytes(blob);
        if(!BitConverter.ToString(Digest(source)).Replace("-","").Equals(hash,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Scene base changed");
        var data=r.ReadBoolean()?Restore(r,source):source;
        var shape=r.ReadBytes(32);
        int count=r.ReadInt32();
        if(count<0 || stream.Length-stream.Position!=count*16L)throw new IOException("Invalid ID table");
        string path=AssetDatabase.GenerateUniqueAssetPath("Assets/PavX-"+Path.GetFileName(title));
        using(var file=new FileStream(path,FileMode.CreateNew))file.Write(data,0,data.Length);
        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
        var scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
        var all=Objects(scene);
        if(all.Length!=count || !Shape(all).SequenceEqual(shape))
        {
            EditorSceneManager.CloseScene(scene,true);
            throw new IOException("Scene hierarchy differs from host");
        }
        foreach(var go in all)
        {
            string id=new Guid(r.ReadBytes(16)).ToString();
            if(GlobalIdManager.GetObject(id))throw new IOException("Duplicate scene ID");
            GlobalIdManager.RegisterCustomId(id,go,"");
        }
        Bound+=count;Bytes+=m.Actor;
        return scene;
    }
}
