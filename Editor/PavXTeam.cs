#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteNetLib;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Op=PavXProjectChannel.Op;
using Paths=PavXProjectPaths;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXTeam
{
    internal static bool Enabled;
    internal static void Configure(bool collaborative)
    {
        Enabled=collaborative;
        PavXGuard.AllowScripts=collaborative;
    }
    internal const string Warning="Share saved Assets, Packages and ProjectSettings from the host. Editors share saved Assets back. Files can be replaced or deleted. Review differences before joining. Code and package changes require approval. Use trusted copies only.";
    internal static string Root=>Directory.GetParent(Application.dataPath).FullName;
    internal static string Store(string root)=>Path.Combine(root,"PavXBackups","Project");
    internal static string Blob(string root,string hash)
    {
        if(hash.Length!=64 || !hash.All(Uri.IsHexDigit))throw new IOException("Invalid project hash");
        return Path.Combine(Store(root),"objects",hash);
    }
    static readonly object journal=new();
    static readonly ConcurrentQueue<Action> jobs=new();
    static Paths.Ignore rules;
    internal static bool Ignored(string path)=>rules?.Skips(path)==true;
    [InitializeOnLoadMethod]
    static void InitializeLocalFolders()
    {
        EditorApplication.delayCall+=()=>
        {
            try
            {
                if(Paths.CreateLocalFolders(Root))AssetDatabase.Refresh();
            }
            catch(Exception e){Debug.LogWarning("[PavX] Cannot prepare Assets/NotSync. "+e.Message);}
        };
    }

    static string projectId,sharedRules;
    internal static void Begin(bool hosting=false)
    {
        rules=Paths.Ignore.Load(Root,sharedRules??"");
        if(!hosting || sharedRules!=null)return;
        string folder=Store(Root);
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,"project.id");
        if(!File.Exists(file))File.WriteAllText(file,Guid.NewGuid().ToString("N"));
        projectId=Guid.ParseExact(File.ReadAllText(file),"N").ToString("N");
    }
    static long received,sentBytes;
    internal static long ReceivedBytes=>Interlocked.Read(ref received);
    internal static string Stats=>$"Project TCP   ↓ {ReceivedBytes/1048576d:N1} MiB   ↑ {Interlocked.Read(ref sentBytes)/1048576d:N1} MiB";
    internal static void Stop()
    {
        resolutions.Clear();
        rules=null;
        if(!PavXMigration.Promoting)sharedRules=projectId=null;
        Status="";
        Interlocked.Exchange(ref received,0);
        Interlocked.Exchange(ref sentBytes,0);
    }
    internal static string Status="";
    internal static void Tick()
    {
        while(jobs.TryDequeue(out var job))job();
    }

    internal static string[] ReadHistory()
    {
        string path=Path.Combine(Store(Root),"history.tsv");
        lock(journal)return File.Exists(path)?File.ReadAllLines(path):Array.Empty<string>();
    }

    internal static void SharedRow(string row)
    {
        lock(journal)
        {
            Directory.CreateDirectory(Store(Root));
            File.AppendAllText(Path.Combine(Store(Root),"team.tsv"),row+"\n");
        }
    }
    internal static string[][] Timeline()
    {
        var path=Path.Combine(Store(Root),"team.tsv");
        lock(journal)return File.Exists(path)?File.ReadAllLines(path).Distinct().Select(s=>s.Split('\t'))
            .Where(x=>x.Length==5).Reverse().ToArray():Array.Empty<string[]>();
    }
    internal static readonly Dictionary<string,Action<bool>> resolutions=new();

    static void Record(string root,string kind,string path,string hash)
    {
        lock(journal)
        {
            Directory.CreateDirectory(Store(root));
            File.AppendAllText(Path.Combine(Store(root),"history.tsv"),
                $"{DateTime.UtcNow:O}\t{kind}\t{path}\t{hash}\n");
        }
    }

    static string Hash(string file)
    {
        using var sha=SHA256.Create();
        using var input=File.OpenRead(file);
        return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
    }
    static void SaveBlob(string root,string temp,string hash)
    {
        string dest=Blob(root,hash);
        lock(journal)
        {
            if(!File.Exists(dest))File.Move(temp,dest);
        }
    }
    static string Archive(string root,string path)
    {
        string file=Paths.CheckedPath(root,path,false);
        Directory.CreateDirectory(Path.Combine(Store(root),"objects"));
        string temp=Path.Combine(Store(root),Guid.NewGuid().ToString("N"));
        try
        {
            string hash=Hash(file);
            if(File.Exists(Blob(root,hash)))return hash;
            File.Copy(file,temp);
            if(Hash(temp)!=hash)throw new IOException("File changed during archive: "+path);
            SaveBlob(root,temp,hash);
            return hash;
        }
        finally{File.Delete(temp);}
    }

    internal static bool Generated(string path)=>path.StartsWith("Assets/PavX-") || path.StartsWith("Assets/PavX Recovered") || path.StartsWith("Assets/PavXWork-") ||
        path.StartsWith("Assets/PavX Terrain");

    static string Asset(string path)=>path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)?path.Substring(0,path.Length-5):path;
    static bool Review(string path)
    {
        if(!path.StartsWith("Assets/"))return true;
        switch(Path.GetExtension(Asset(path)).ToLowerInvariant())
        {
            case ".unity": case ".prefab": case ".mat": case ".asset": case ".anim":
            case ".lighting": case ".terrainlayer": case ".controller": case ".physicmaterial": case ".physicsmaterial2d":
            case ".txt": case ".json": case ".png": case ".jpg": case ".jpeg":
            case ".wav": case ".ogg": case ".mp3": case ".fbx": case ".tga":
            case ".psd": case ".exr": case ".hdr": case ".obj": case ".mp4": return false;
            default:return true;
        }
    }
    static bool Busy(string path,bool resolving=false)
    {
        path=Asset(path);
        if(!path.StartsWith("Assets/"))return false;
        if(SceneManager.GetSceneByPath(path).isLoaded || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath==path)return true;
        return PavXAssetSync.HasDirtyObjects(path,resolving);
    }

    // Replace from a sibling temp file so an interrupted copy never truncates the original.
    static void Install(string root,string path,string hash)
    {
        string dest=Paths.CheckedPath(root,path,true);
        if(File.Exists(dest))Paths.CheckedPath(root,path,false);
        if(hash==""){File.Delete(dest);return;}
        string temp=dest+"."+Guid.NewGuid().ToString("N")+"~";
        try
        {
            File.Copy(Blob(root,hash),temp);
            if(File.Exists(dest))File.Replace(temp,dest,null);
            else File.Move(temp,dest);
        }
        finally{File.Delete(temp);}
    }
    internal static void Restore(string path,string hash)
    {
        string root=Root;
        if(Busy(path))throw new IOException("Save and close this asset first");
        if(hash!="" && Hash(Blob(root,hash))!=hash)throw new IOException("Damaged backup");
        if(File.Exists(path))Record(root,"Before restore",path,Archive(root,path));
        Install(root,path,hash);
        Record(root,"Restored",path,hash);
        AssetDatabase.Refresh();
    }

    sealed class Revision
    {
        internal string path,hash,prior;
        internal long stamp,length;
        internal bool folder,accepted;
    }

    static Dictionary<string,Revision> Scan(string root,Paths.Ignore ignore,Dictionary<string,Revision> previous,
        CancellationToken token,string label=null,bool verify=false,bool live=false)
    {
        var next=new Dictionary<string,Revision>();
        var paths=Paths.Roots.SelectMany(dir=>Paths.Walk(root,dir,ignore)).Where(p=>!Generated(p));
        // A live scan can see a new file before Unity writes its GUID. Keep the
        // previous pair until both entries appear or both disappear.
        HashSet<string> snapshot=null;
        if(live)
        {
            snapshot=new HashSet<string>(paths);
            paths=snapshot;
        }
        foreach(string path in paths)
        {
            token.ThrowIfCancellationRequested();
            if(live && path.StartsWith("Assets/"))
            {
                string asset=Asset(path);
                string meta=asset+".meta";
                bool incomplete=path==asset ? !snapshot.Contains(meta) && !ignore.Skips(meta)
                    : !snapshot.Contains(asset) && !Directory.Exists(Path.Combine(root,asset));
                if(incomplete)
                {
                    if(previous.TryGetValue(asset,out var body))next[asset]=body;
                    if(previous.TryGetValue(meta,out var metadata))next[meta]=metadata;
                    continue;
                }
            }
            var info=new FileInfo(Path.Combine(root,path));
            previous.TryGetValue(path,out var old);
            var file=new Revision{path=path,stamp=info.LastWriteTimeUtc.Ticks,length=info.Length};
            file.folder=path.EndsWith(".meta") && Directory.Exists(Path.Combine(root,Asset(path)));
            if(!verify && old!=null && old.stamp==file.stamp && old.length==file.length)file.hash=old.hash;
            else
            {
                file.hash=Archive(root,path);
                info.Refresh();
                if(!info.Exists || info.LastWriteTimeUtc.Ticks!=file.stamp || info.Length!=file.length)
                    throw new IOException("File changed during scan: "+path);
            }
            next.Add(path,file);
            if(label!=null || old?.hash!=file.hash)Record(root,label??"Saved",path,file.hash);
        }
        foreach(string p in previous.Keys)if(!next.ContainsKey(p))Record(root,"Deleted",p,"");
        return next;
    }
    internal static Task Checkpoint(string root)
    {
        var ignore=Paths.Ignore.Load(root);
        return Task.Run(()=>
        {
            string id=DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
            var snapshot=Scan(root,ignore,new(),CancellationToken.None,"Checkpoint "+id);
            string folder=Path.Combine(Store(root),"checkpoints");
            Directory.CreateDirectory(folder);
            string manifest=Path.Combine(folder,id+".tsv");
            File.WriteAllLines(manifest+".tmp",snapshot.Values.Select(x=>x.path+"\t"+x.hash+"\t"+(x.folder?"1":"0")));
            File.Move(manifest+".tmp",manifest);
        });
    }

    internal static Task Export(string root,string manifest,string destination)
    {
        PavXLocalCopy.ValidateDestination(root,destination);
        if(Directory.Exists(destination) || File.Exists(destination))throw new IOException("Destination already exists");
        return Task.Run(()=>
        {
            string stage=destination+"-"+Guid.NewGuid().ToString("N")+".partial";
            Directory.CreateDirectory(stage);
            foreach(string line in File.ReadLines(manifest))
            {
                var parts=line.Split('\t');
                if(parts.Length!=3)throw new IOException("Incomplete checkpoint");
                string path=Paths.CheckedPath(stage,parts[0],true);
                if(parts[2]=="1" && path.EndsWith(".meta"))Directory.CreateDirectory(Asset(path));
                File.Copy(Blob(root,parts[1]),path);
                if(Hash(path)!=parts[1])throw new IOException("Damaged backup for "+parts[0]);
            }
            Directory.Move(stage,destination);
        });
    }

    internal static void Close(NetPeer peer)
    {
        foreach(string key in resolutions.Keys.Where(key=>key.StartsWith(peer.Id+" · ")).ToArray())resolutions.Remove(key);
    }
    internal static void Start(NetPeer peer,bool host,Action<string> ready)
    {
        var link=new Link{preferred=host?"":PavXMigration.Preferred??SceneManager.GetActiveScene().path,root=Root,peer=peer,host=host,ignore=rules,pipe=PavXAssetTcp.Get(peer)};
        Status="Comparing saved project files…";
        Task.Run(()=>link.Run(ready));
    }

    sealed class Link
    {
        internal string root,preferred;
        internal NetPeer peer;
        internal bool host;
        internal Paths.Ignore ignore;
        internal PavXAssetTcp.Pipe pipe;
        PavXProjectChannel tcp;
        CancellationToken Token=>pipe.Token;
        Dictionary<string,Revision> files=new();
        readonly Dictionary<string,string> sent=new();
        readonly HashSet<string> blocked=new();
        bool viewer,joined;
        readonly HashSet<string> skippedScenes=new();
        void Finish(Action<string> ready)
        {
            var scenes=files.Values.Where(f=>f.path.StartsWith("Assets/") && f.path.EndsWith(".unity") && !skippedScenes.Contains(f.path))
                .ToDictionary(f=>f.path,f=>f.hash);
            if(!scenes.ContainsKey(preferred))preferred="";
            Main(()=>{PavXSceneDelta.Prepare(peer,scenes);ready(preferred);});
        }
        readonly ConcurrentQueue<Action> decisions=new();
        readonly Dictionary<string,string> publishAgainst=new();
        void Resolve(string path,Revision[] changes)
        {
            string key=peer.Id+" · "+path;
            resolutions[key]=accept=>decisions.Enqueue(()=>{
                if(Token.IsCancellationRequested || PavXCollab.Locked(path))return;
                blocked.Remove(path);
                if(accept)
                {
                    foreach(var x in changes)x.prior=files.TryGetValue(x.path,out var old)?old.hash:"";
                    Apply(changes.ToList(),false,true,true);
                    if(!changes.All(x=>x.accepted))return;
                }
                else foreach(var x in changes)publishAgainst[x.path]=x.hash;
                resolutions.Remove(key);
                pending=Math.Max(0,pending-changes.Length);
                Status=pending==0?"Collaborative Project active":pending+" changes for review";
            });
        }

        readonly Dictionary<string,string> common=new();
        int pending;
        void Main(Action action)
        {
            var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            jobs.Enqueue(()=>{
                if(Token.IsCancellationRequested)return;
                try{action();done.SetResult(true);}
                catch(Exception e){done.SetException(e);}
            });
            done.Task.Wait(Token);
        }
        void Text(Op op,string data)=>tcp.Send(op,Encoding.UTF8.GetBytes(data,0,data.Length,tcp.Data,0));
        string Read(Op op)=>Encoding.UTF8.GetString(tcp.Data,0,tcp.Receive(op));

        internal void Run(Action<string> ready)
        {
            try
            {
                tcp=pipe.Open();
                if(host){Text(Op.Summary,projectId);Text(Op.Summary,sharedRules??ignore.Team);}
                else
                {
                    string id=Guid.ParseExact(Read(Op.Summary),"N").ToString("N");
                    string exclusions=Read(Op.Summary);
                    ignore=Paths.Ignore.Load(root,exclusions);
                    Main(()=>{rules=ignore;sharedRules=exclusions;projectId=id;});
                }
                bool first=true;
                do
                {
                    try{files=Scan(root,ignore,files,Token,live:joined);}
                    catch(IOException){Token.WaitHandle.WaitOne(400);files=Scan(root,ignore,files,Token,live:joined);}
                    if(!decisions.IsEmpty)Main(()=>{while(decisions.TryDequeue(out var resolve))resolve();});
                    if(host)
                    {
                        Main(()=>viewer=PavXGuard.ReadOnly.Contains(peer.Id));
                        Text(Op.Summary,viewer?"viewer":"editor");
                        Send();
                        if(first)
                        {
                            var current=Scan(root,ignore,files,Token);
                            if(current.Count!=files.Count || current.Any(x=>!files.TryGetValue(x.Key,out var old) || x.Value.hash!=old.hash))
                                throw new IOException("Host files changed during alignment. Rejoin to check the latest revision.");
                        }
                        Receive();
                        if(first){preferred=Read(Op.Receipt);Finish(ready);}
                    }
                    else
                    {
                        viewer=Read(Op.Summary)!="editor";
                        if(first || viewer)Remember();
                        Receive(first);
                        Send();
                        if(first){Finish(ready);Text(Op.Receipt,preferred);}
                    }
                    if(first || pending>0)Main(()=>Status=pending==0?"Collaborative Project active":$"{pending} changes for review in Project History");
                    joined=true;first=false;
                }while(!Token.WaitHandle.WaitOne(1500));
            }
            catch(Exception e)
            {
                if(!Token.IsCancellationRequested)jobs.Enqueue(()=>{
                    if(Token.IsCancellationRequested)return;
                    Status="Project sync stopped: "+e.GetBaseException().Message;
                    Debug.LogWarning("[PavX] "+Status);
                    PavXNetworkCore.Manager.DisconnectPeer(peer);
                });
            }
        }
        void Remember()
        {
            sent.Clear();
            foreach(var pair in files)sent[pair.Key]=pair.Value.hash;
        }
        static bool IsFolderMeta(string file)=>new FileInfo(file).Length<65536 && File.ReadLines(file).Any(s=>s.Trim()=="folderAsset: yes");
        void Send()
        {
            var changes=new List<Revision>();
            if(host || !viewer)
            foreach(string path in files.Keys.Union(sent.Keys).Union(publishAgainst.Keys))
            {
                if((joined && PavXCollab.Paused(path)) || blocked.Contains(Asset(path)) || (!host && !path.StartsWith("Assets/")))continue;
                string hash=files.TryGetValue(path,out var f)?f.hash:"";
                string prior=sent.TryGetValue(path,out var before)?before:"";
                if(publishAgainst.TryGetValue(path,out var other))prior=other;
                if(hash!=prior)changes.Add(new Revision{path=path,hash=hash,prior=prior,length=f?.length??0,folder=f?.folder??(path.EndsWith(".meta") && File.Exists(Blob(root,prior)) && IsFolderMeta(Blob(root,prior)))});
            }
            publishAgainst.Clear();
            if(host && joined && changes.Count>0)Main(()=>{
                foreach(var x in changes)PavXCollab.Observe(x.path,x.prior,x.hash);
            });
            Text(Op.Summary,changes.Count.ToString());
            for(int i=0;i<changes.Count;i+=96)
            {
                var chunk=changes.GetRange(i,Math.Min(96,changes.Count-i));
                Text(Op.Index,string.Join("\n",chunk.Select(x=>$"{x.path}\t{x.hash}\t{x.prior}\t{x.length}\t{(x.folder?1:0)}")));
                string needs=Read(Op.Need);
                if(needs.Length!=chunk.Count)throw new IOException("Invalid project request");
                for(int j=0;j<chunk.Count;j++)
                {
                    var x=chunk[j];
                    if(!joined && needs[j]=='2' && x.path.EndsWith(".unity"))skippedScenes.Add(x.path);
                    if(needs[j]!='1' || x.hash=="")continue;
                    using var input=File.OpenRead(Blob(root,x.hash));
                    int n;
                    while((n=input.Read(tcp.Data,0,tcp.Data.Length))>0)
                    {
                        tcp.Send(Op.Payload,n);
                        Interlocked.Add(ref sentBytes,n);
                    }
                }
            }
            // The guest advances its reconnect baseline only for uploads accepted on disk.
            tcp.Receive(Op.End,host?0:(changes.Count+7)/8);
            if(!host && changes.Count>0)
            {
                for(int i=0;i<changes.Count;i++)
                {
                    var x=changes[i];
                    if((tcp.Data[i/8] & (1<<(i%8)))==0)continue;
                    if(x.hash=="")common.Remove(x.path);
                    else common[x.path]=x.hash;
                }
            }
            // A paused asset may change on disk during field editing. It has not
            // been offered over TCP, so keep its last advertised revision.
            foreach(var change in changes)
            {
                if(change.hash=="")sent.Remove(change.path);
                else sent[change.path]=change.hash;
            }
        }
        void Download(Revision x)
        {
            Directory.CreateDirectory(Path.Combine(Store(root),"objects"));
            string temp=Path.Combine(Store(root),Guid.NewGuid().ToString("N"));
            try
            {
                using(var output=File.Create(temp))
                {
                    long left=x.length;
                    while(left>0)
                    {
                        int n=tcp.Receive(Op.Payload);
                        if(n<=0 || n>left)throw new IOException("Invalid project payload");
                        output.Write(tcp.Data,0,n);
                        Interlocked.Add(ref received,n);
                        left-=n;
                    }
                }
                if(Hash(temp)!=x.hash)throw new IOException("Invalid project content");
                SaveBlob(root,temp,x.hash);
            }
            finally{File.Delete(temp);}
        }
        void Receive(bool initial=false)
        {
            if(!int.TryParse(Read(Op.Summary),out int left) || left<0 || left>2000000 || (host && viewer && left!=0))
                throw new IOException("Invalid project change count");
            var incoming=new List<Revision>();
            var offered=new List<Revision>();
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while(left>0)
            {
                string[] lines=Read(Op.Index).Split('\n');
                if(lines.Length>128 || lines.Length>left)throw new IOException("Invalid project index");
                left-=lines.Length;
                var needs=new StringBuilder();
                var downloads=new List<Revision>();
                foreach(string line in lines)
                {
                    var p=line.Split('\t');
                    if(p.Length!=5 || !long.TryParse(p[3],out long size) || size<0 || !names.Add(p[0]))
                        throw new IOException("Invalid project entry");
                    Paths.ValidateName(p[0]);
                    var x=new Revision{path=p[0],hash=p[1],prior=p[2],length=size,folder=p[4]=="1"};
                    if(host)offered.Add(x);
                    if(host && !x.path.StartsWith("Assets/"))throw new IOException("Host controls project settings");
                    if(x.folder && !x.path.EndsWith(".meta"))throw new IOException("Invalid folder entry");
                    bool skip=Generated(x.path) || ignore.Skips(x.path);
                    if(!host && !skip)
                    {
                        if(x.hash=="")common.Remove(x.path);
                        else common[x.path]=x.hash;
                    }
                    x.accepted=!skip && (files.TryGetValue(x.path,out var existing)?existing.hash==x.hash:x.hash=="");
                    if(skip || x.accepted)
                    {
                        needs.Append(skip?'2':'0');
                        continue;
                    }
                    incoming.Add(x);
                    bool need=x.hash!="" && !File.Exists(Blob(root,x.hash));
                    needs.Append(need?'1':'0');
                    if(need)downloads.Add(x);
                }
                Text(Op.Need,needs.ToString());
                foreach(var x in downloads)Download(x);
            }
            if(initial)
            {
                foreach(var f in files.Values)
                    if(!common.ContainsKey(f.path))
                        incoming.Add(new Revision{path=f.path,prior=f.hash,hash="",folder=f.folder});
            }
            foreach(var x in incoming)
                if(x.folder && x.hash!="" && !IsFolderMeta(Blob(root,x.hash)))throw new IOException("Invalid folder metadata");
            if(incoming.Count>0)
            {
                var confirm=initial?incoming:incoming.Where(x=>Executable(x.path)).ToList();
                bool approved=false;
                if(confirm.Count>0)
                {
                    var items=confirm.Select(x=>{
                        string old=files.TryGetValue(x.path,out var file)?file.hash:"";
                        return (x.hash==""?"Remove":old==""?"Add":"Replace")+"\t"+x.path+"\t"+x.hash+"\t"+old;
                    }).ToArray();
                    Task<bool> answer=null;
                    Main(()=>answer=PavXReview.Ask(items,initial,Token));
                    answer.Wait(Token);
                    approved=answer.Result;
                    if(initial && !approved)throw new OperationCanceledException("Project alignment declined");
                }
                if(initial)
                {
                    foreach(var x in incoming)
                    {
                        Token.ThrowIfCancellationRequested();
                        if(files.TryGetValue(x.path,out var f) && Hash(Paths.CheckedPath(root,x.path,false))!=f.hash)
                            throw new IOException("Changed during review: "+x.path);
                    }
                }
                Main(()=>Apply(incoming,initial,approved));
            }
            if(initial)
            {
                if(incoming.Any(x=>Executable(x.path)))
                {
                    bool waiting=true;
                    UnityEditor.PackageManager.Requests.ListRequest packages=null;
                    if(incoming.Any(x=>x.path.StartsWith("Packages/")))
                        Main(()=>packages=UnityEditor.PackageManager.Client.List(true,true));
                    while(waiting)
                    {
                        Token.WaitHandle.WaitOne(250);
                        Main(()=>{
                            waiting=EditorApplication.isCompiling || EditorApplication.isUpdating || (packages!=null && !packages.IsCompleted);
                            if(waiting)return;
                            if(EditorUtility.scriptCompilationFailed)throw new IOException("Compile errors. Fix scripts before joining.");
                            if(packages!=null && packages.Error!=null)throw new IOException(packages.Error.message);
                        });
                    }
                }
                var verified=Scan(root,ignore,files,Token,verify:true);
                string different=verified.Keys.Union(common.Keys).FirstOrDefault(p=>
                    !verified.TryGetValue(p,out var local) || !common.TryGetValue(p,out var expected) || local.hash!=expected);
                if(different!=null)throw new IOException("Project still differs after import: "+different+". Review changes and reconnect.");
                files=verified;
                Remember();
            }
            int bytes=(offered.Count+7)/8;
            Array.Clear(tcp.Data,0,bytes);
            for(int i=0;i<offered.Count;i++)
                if(offered[i].accepted)tcp.Data[i/8]|=(byte)(1<<(i%8));
            tcp.Send(Op.End,bytes);
        }

        bool Conflict(Revision x)
        {
            var info=new FileInfo(Path.Combine(root,x.path));
            if(!files.TryGetValue(x.path,out var old))return info.Exists || x.prior!="";
            return old.hash!=x.prior || !info.Exists || info.Length!=old.length || info.LastWriteTimeUtc.Ticks!=old.stamp;
        }
        static bool Executable(string path)
        {
            if(path.StartsWith("Packages/"))return true;
            switch(Path.GetExtension(Asset(path)).ToLowerInvariant())
            {
                case ".cs": case ".asmdef": case ".asmref": case ".dll": case ".rsp":return true;
                default:return false;
            }
        }
        void Apply(List<Revision> changes,bool initial,bool approved,bool resolving=false)
        {
            if(host && PavXGuard.ReadOnly.Contains(peer.Id))return;
            if(initial)
            {
                if(PavXContexts.HasDirtyScenes() || PrefabStageUtility.GetCurrentPrefabStage()!=null)
                    throw new IOException("Save your scenes and close Prefab Mode before alignment.");
                if(changes.Any(x=>SceneManager.GetSceneByPath(Asset(x.path)).isLoaded))
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                foreach(var x in changes)
                {
                    x.prior=files.TryGetValue(x.path,out var prior)?prior.hash:"";
                    if(Conflict(x) || Busy(x.path))throw new IOException("Save or close "+x.path+" before joining");
                }
            }
            bool refresh=false;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach(var group in changes.GroupBy(x=>Asset(x.path)).OrderBy(g=>g.All(x=>x.hash=="")?-g.Key.Length:g.Key.Length))
                {
                    bool denied=host && (PavXCollab.Locked(group.Key,peer.Id) || PavXCollab.Editing(group.Key));
                    bool conflict=denied || blocked.Contains(group.Key) || group.Any(Conflict) || Busy(group.Key,resolving);
                    bool review=conflict || group.Any(x=>!x.path.StartsWith("Assets/") || (!x.folder && Review(x.path)));
                    if(!conflict && approved && (initial || resolving || group.All(x=>Executable(x.path))))review=false;
                    if(group.Any(x=>x.folder && x.hash=="") && Directory.Exists(group.Key) &&
                        Directory.EnumerateFileSystemEntries(group.Key).Any())review=true;
                    if(review)
                    {
                        blocked.Add(group.Key);
                        if(!initial && !denied)Resolve(group.Key,group.ToArray());
                    }
                    foreach(var x in group)
                    {
                        if(review)
                        {
                            Record(root,conflict?"Conflict":"Review",x.path,x.hash);
                            pending++;
                            continue;
                        }
                        if(x.folder)
                        {
                            string directory=Paths.CheckedPath(root,group.Key,true);
                            if(Directory.Exists(directory))Paths.CheckedPath(root,group.Key,false);
                            if(x.hash!="")Directory.CreateDirectory(directory);
                            else if(Directory.Exists(directory))Directory.Delete(directory,false);
                        }
                        Install(root,x.path,x.hash);
                        x.accepted=true;
                        if(host && !initial)PavXCollab.Publish(x.path,x.prior,x.hash,peer.Id);
                        Record(root,"Received",x.path,x.hash);
                        refresh=true;
                        if(x.hash==""){sent.Remove(x.path);files.Remove(x.path);}
                        else
                        {
                            x.stamp=File.GetLastWriteTimeUtc(Path.Combine(root,x.path)).Ticks;
                            files[x.path]=x;
                            sent[x.path]=x.hash;
                        }
                    }
                }
            }
            finally{AssetDatabase.StopAssetEditing();}
            if(refresh)
            {
                if(changes.Any(x=>x.accepted && x.path.StartsWith("Packages/")))
                    UnityEditor.PackageManager.Client.Resolve();
                AssetDatabase.Refresh();
            }
        }
    }
}
#endif
