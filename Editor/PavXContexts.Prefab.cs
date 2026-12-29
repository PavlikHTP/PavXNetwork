using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LiteNetLib;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Core=PavXNetworkCore;
using Msg=PavXContextMessage;

internal static partial class PavXContexts
{
    const int Part=24000, Window=16;
    sealed class Upload
    {
        internal string key,hash;
        internal long offset,length;
        internal int batch;
    }
    static readonly Dictionary<int,Upload> uploads=new();
    sealed class Download
    {
        internal string key,hash,temp;
        internal long length;
        internal FileStream file;
        internal int batch;
        internal bool request;
        internal double next;
        internal List<string> ids=new();
    }
    static void ClearDownload()
    {
        pending=null;
        var d=download;
        download=null;
        if(d==null)return;
        d.file?.Dispose();
        if(d.temp!=null)File.Delete(d.temp);
    }
    static Download download;
    static readonly HashSet<string> backgrounds=new();
    static readonly Dictionary<string,string> saved=new();
    static string pending;
    static void InitStages()
    {
        PrefabStage.prefabStageOpened+=Opened;
        PrefabStage.prefabStageClosing+=Closing;
        PrefabStage.prefabSaving+=root=>{
            if(Core.IsServer && Find(root.scene) is Room r && r.prefab)BackupPrefab(r.path);
        };
        PrefabStage.prefabSaved+=root=>{
            if(Core.IsServer && Find(root.scene) is Room r && r.prefab)Saved(r);
        };
    }
    static void Saved(Room r)
    {
        saved[r.key]=Digest(r.path);
        All("saved",r.key,saved[r.key]);
        revision++;
    }
    static string Digest(string path)
    {
        if(!File.Exists(path))return "";
        using var file=File.OpenRead(path);
        using var hash=System.Security.Cryptography.SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(file)).Replace("-","");
    }
    static void BackupPrefab(string path)
    {
        if(!File.Exists(path))return;
        Directory.CreateDirectory(PavXRecovery.Folder);
        File.Copy(path,Path.Combine(PavXRecovery.Folder,Guid.NewGuid().ToString("N")+".prefab"));
    }
    static void ResetStages()
    {
        foreach(var key in backgrounds.ToArray())
            if(rooms.TryGetValue(key,out var r) && r.root)
            {
                if(r.Dirty)
                {
                    var copy=AssetDatabase.GenerateUniqueAssetPath("Assets/PavX Recovered.prefab");
                    PrefabUtility.SaveAsPrefabAsset(r.root,copy);
                    Debug.LogWarning("[PavX] Recovered background edits in "+copy);
                }
                PrefabUtility.UnloadPrefabContents(r.root);
            }
        backgrounds.Clear();saved.Clear();uploads.Clear();ClearDownload();
    }
    static Transform[] Nodes(GameObject root)=>root.GetComponentsInChildren<Transform>(true);
    static string[] Ids(Room r)=>Nodes(r.root).Select(t=>GlobalIdManager.GetId(t.gameObject,Core.LocalUser.Nick)).ToArray();
    static void Bind(Room r,GameObject root,string[] ids=null)
    {
        var nodes=Nodes(root);
        if(ids!=null && (nodes.Length!=ids.Length || ids.Distinct().Count()!=ids.Length ||
            ids.Any(x=>!Guid.TryParseExact(x,"D",out _) || GlobalIdManager.GetObject(x))))
            throw new InvalidDataException("Prefab hierarchy does not match the host");
        r.root=root; r.scene=root.scene;
        for(int i=0;i<nodes.Length;i++)
        {
            var t=nodes[i];
            string id=ids==null?GlobalIdManager.GetId(t.gameObject,Core.LocalUser.Nick):ids[i];
            if(ids!=null)GlobalIdManager.RegisterCustomId(id,t.gameObject,Core.LocalUser.Nick);
            string parent=t==root.transform?"":GlobalIdManager.GetId(t.parent.gameObject,Core.LocalUser.Nick);
            PavXHierarchyManager.RegisterObject(id,t.gameObject,parent,t.GetSiblingIndex());
        }
        revision++;
    }
    static void Opened(PrefabStage stage)
    {
        if(!Core.Ready || !Core.IsServer || !stage.assetPath.StartsWith("Assets/") ||
            !stage.assetPath.EndsWith(".prefab"))return;
        string path=stage.assetPath;
        if(PavXTeam.Ignored(path))return;
        var old=rooms.Values.FirstOrDefault(x=>x.prefab && x.path==path);
        if(old!=null)
        {
            if(!backgrounds.Contains(old.key) || old.Dirty)
            {
                Debug.LogWarning("[PavX] Save the background prefab from People before reopening it.");
                return;
            }
            var ids=Ids(old);
            backgrounds.Remove(old.key);
            PavXHierarchyManager.Detach(old.key,true);
            PrefabUtility.UnloadPrefabContents(old.root);
            Bind(old,stage.prefabContentsRoot,ids);
            return;
        }
        var r=new Room{key="p"+Guid.NewGuid().ToString("N"),path=path,title=path};
        rooms.Add(r.key,r);
        Bind(r,stage.prefabContentsRoot);
        saved[r.key]=Digest(path);
        All("prefab",r.key,path);
    }
    static void Closing(PrefabStage stage)
    {
        var r=Find(stage.scene);
        if(r==null || !r.prefab)return;
        if(Core.IsServer)
        {
            // Keep a saved stage alive for guests when the host returns to the main scene.
            if(r.members.Count>0 && !stage.scene.isDirty && File.Exists(r.path))
            {
                PavXHierarchyManager.CheckHierarchyChanges();
                var ids=Ids(r);
                var root=PrefabUtility.LoadPrefabContents(r.path);
                if(root && Nodes(root).Length==ids.Length)
                {
                    PavXHierarchyManager.Detach(r.key,true);
                    Bind(r,root,ids); r.modified=false; backgrounds.Add(r.key);
                    return;
                }
                if(root)PrefabUtility.UnloadPrefabContents(root);
            }
            Remove(r);
        }
        else
        {
            All("leave",r.key);
            PavXHierarchyManager.Detach(r.key);
            r.root=null;r.scene=default;revision++;
        }
    }
    internal static void ShareBackground(string path)
    {
        if(PavXTeam.Ignored(path) || !Core.IsServer || !path.StartsWith("Assets/") || !path.EndsWith(".prefab") ||
            rooms.Values.Any(x=>x.path==path))return;
        var root=PrefabUtility.LoadPrefabContents(path);
        if(!root)return;
        var r=new Room{key="p"+Guid.NewGuid().ToString("N"),path=path,title=path};
        rooms.Add(r.key,r);backgrounds.Add(r.key);
        Bind(r,root);saved[r.key]=Digest(path);
        All("prefab",r.key,path);
    }
    static void TickStages()
    {
        if(!Core.IsServer && download!=null && download.request && EditorApplication.timeSinceStartup>=download.next)
        {
            download.request=false;
            download.next=EditorApplication.timeSinceStartup+0.02;
            All("more",download.key,actor:download.batch);
        }
        if(!Core.IsServer)return;
        foreach(var r in rooms.Values)
            if(r.prefab && r.loaded && !r.root)
            {
                backgrounds.Remove(r.key);Remove(r);break;
            }
    }
    static void StageButtons(Room r,VisualElement row)
    {
        if(!backgrounds.Contains(r.key))return;
        var save=new Button(()=>SaveBackground(r)){text="Save shared prefab"};
        save.SetEnabled(r.modified);row.Add(save);
        var close=new Button(()=>{
            if(r.modified || r.members.Count!=0)return;
            backgrounds.Remove(r.key);Remove(r);
            if(r.root)PrefabUtility.UnloadPrefabContents(r.root);
        }){text="Stop sharing"};
        close.SetEnabled(!r.modified && r.members.Count==0);row.Add(close);
    }
    internal static void SaveShared(string key)=>SaveBackground(rooms[key]);
    static void SaveBackground(Room r)
    {
        if(!Core.IsServer || !backgrounds.Contains(r.key) || !r.root)return;
        if(Digest(r.path)!=saved[r.key] || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath==r.path)
        {
            Debug.LogWarning("[PavX] Original prefab changed or is open. Close it and resolve the conflict first.");return;
        }
        BackupPrefab(r.path);
        PrefabUtility.SaveAsPrefabAsset(r.root,r.path,out bool ok);
        if(ok){r.modified=false;Saved(r);}
    }
    static void JoinStage(Room r)
    {
        if(Core.IsServer)
        {
            if(backgrounds.Contains(r.key) && r.Dirty){Debug.LogWarning("Save the background edits first.");return;}
            PrefabStageUtility.OpenPrefab(r.path);return;
        }
        if(pending!=null)return;
        if(!Application.isBatchMode && !EditorUtility.DisplayDialog("Join shared Prefab Mode?",
            "Import a working copy of "+r.title+" into Assets. Only join a trusted host. Local Auto Save affects the copy. The host saves the original.","Join","Cancel"))return;
        if(PrefabStageUtility.GetCurrentPrefabStage()!=null)StageUtility.GoToMainStage();
        if(PrefabStageUtility.GetCurrentPrefabStage()!=null)return;
        pending=r.key;
        All("join",r.key);
    }
    static void StageRequest(Msg m,NetPeer peer)
    {
        if(!rooms.TryGetValue(m.Key,out var r) || !r.prefab)return;
        if(m.Op=="leave")
        {
            if(uploads.TryGetValue(peer.Id,out var current) && current.key==r.key)uploads.Remove(peer.Id);
            r.members.Remove(peer.Id);revision++;PavXSession.Select(peer.Id,Array.Empty<string>());return;
        }
        try
        {
            if(m.Op=="join" && r.root && !r.members.Contains(peer.Id) && !uploads.ContainsKey(peer.Id))
            {
                if(r.Dirty || !File.Exists(r.path) || Digest(r.path)!=saved[r.key])
                    throw new IOException("Host must save this prefab first.");
                var u=new Upload{key=r.key,hash=saved[r.key],length=new FileInfo(r.path).Length};
                uploads.Add(peer.Id,u);
                Send(peer,"start",r.key,u.length.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+u.hash);
                return;
            }
            if(m.Op!="more" || !uploads.TryGetValue(peer.Id,out var item) || item.key!=r.key || item.batch!=m.Actor)return;
            if(!r.root || r.Dirty || saved[r.key]!=item.hash)
                throw new IOException("Prefab changed during transfer. Save and join again.");
            if(item.offset<item.length)
            {
                using var input=File.OpenRead(r.path);
                if(input.Length!=item.length)throw new IOException("Prefab size changed. Join again.");
                input.Position=item.offset;
                var buffer=new byte[Part];
                for(int i=0;i<Window && item.offset<item.length;i++)
                {
                    int n=input.Read(buffer,0,buffer.Length);
                    if(n==0)throw new EndOfStreamException();
                    Send(peer,"chunk",r.key,Convert.ToBase64String(buffer,0,n),item.batch);
                    item.offset+=n;
                }
                Send(peer,"continue",r.key,actor:++item.batch);
                return;
            }
            if(Digest(r.path)!=item.hash)throw new IOException("Prefab changed on disk. Join again.");
            PavXHierarchyManager.CheckHierarchyChanges();
            var ids=Ids(r);
            if(ids.Length>100000)throw new IOException("Prefab exceeds 100,000 objects.");
            for(int i=0;i<ids.Length;i+=500)
                Send(peer,"ids",r.key,string.Join(",",ids.Skip(i).Take(500)));
            Send(peer,"open",r.key);
            uploads.Remove(peer.Id);
            r.members.Add(peer.Id); revision++; PavXSession.Publish();
        }
        catch(Exception ex)
        {
            uploads.Remove(peer.Id);
            Send(peer,"wait",r.key,ex.Message);
        }
    }
    static void StageReply(Msg m,NetPeer peer)
    {
        if(!rooms.TryGetValue(m.Key,out var r) || !r.prefab)return;
        if(m.Op=="saved")
        {
            if(r.loaded)PavXLogManager.Log("[Prefab] Host saved "+r.title);
            return;
        }
        if(pending!=m.Key)return;
        try
        {
            if(m.Op=="wait"){ClearDownload(); Debug.LogWarning("[PavX] "+m.Text);return;}
            if(m.Op=="start")
            {
                var fields=m.Text.Split(':');
                if(download!=null || fields.Length!=2 || fields[1].Length!=64 ||
                    !long.TryParse(fields[0],out long length) || length<=0 || !PavXAssets.DiskSpace(length))
                    throw new IOException("Invalid prefab size or insufficient disk space.");
                download=new Download{key=r.key,length=length,hash=fields[1]};
                string temp=Path.Combine("Library","PavX-"+Guid.NewGuid().ToString("N")+".tmp");
                download.file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                download.temp=temp;
                Send(peer,"more",r.key,actor:0);
                return;
            }
            if(download==null || download.key!=r.key)return;
            if(m.Op=="chunk")
            {
                var chunk=Convert.FromBase64String(m.Text);
                if(chunk.Length==0 || chunk.Length>Part || chunk.Length>download.length-download.file.Position)
                    throw new InvalidDataException("Invalid prefab chunk");
                download.file.Write(chunk,0,chunk.Length);
            }
            if(m.Op=="continue")
            {
                download.batch=m.Actor;
                download.request=true;
            }
            if(m.Op=="ids")
            {
                download.ids.AddRange(m.Text.Split(','));
                if(download.ids.Count>100000)throw new InvalidDataException("Prefab hierarchy too large");
            }
            if(m.Op!="open")return;
            download.file.Dispose();
            if(new FileInfo(download.temp).Length!=download.length || Digest(download.temp)!=download.hash ||
                PrefabStageUtility.GetCurrentPrefabStage()!=null)throw new InvalidDataException("Cannot open prefab snapshot");
            var folder="PavXWork-"+Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets",folder);
            string name=Path.GetFileName(r.title);
            if(!name.EndsWith(".prefab") || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new InvalidDataException("Invalid prefab name");
            r.path="Assets/"+folder+"/"+name;
            File.Move(download.temp,r.path);
            download.temp=null;
            AssetDatabase.ImportAsset(r.path,ImportAssetOptions.ForceSynchronousImport);
            var stage=PrefabStageUtility.OpenPrefab(r.path);
            if(stage==null)throw new InvalidDataException("Could not enter Prefab Mode");
            Bind(r,stage.prefabContentsRoot,download.ids.ToArray());
            ClearDownload();
            PavXLogManager.Log("[Prefab] Joined "+r.title);
        }
        catch(Exception ex)
        {
            ClearDownload();Send(peer,"leave",r.key);
            Debug.LogError("[PavX] "+ex.Message);
        }
    }
}
