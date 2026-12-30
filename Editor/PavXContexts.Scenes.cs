using System;
using System.IO;
using Snapshot=PavXSnapshotTcp.Snapshot;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Core=PavXNetworkCore;
using SM=UnityEngine.SceneManagement.SceneManager;
using Msg=PavXContextMessage;

internal static partial class PavXContexts
{
    // A room may have subscribers without any Unity scene on the server.
    // The first editor opens the synchronized file. Later subscribers receive
    // a point-in-time working copy, including transient object IDs.
    const int Local=-1, None=-2;
    sealed class Transfer
    {
        internal readonly HashSet<int> waiting=new();
        internal int source=None;
        internal double expires;
        internal string token;
    }
    static readonly HashSet<int> entering=new();
    static readonly Dictionary<string,Transfer> transfers=new();
    static readonly Dictionary<string,string> remoteObjects=new();
    static NetPeer Peer(int id)=>Core.Manager?.GetPeerById(id) as NetPeer;
    static bool Independent(Room r)=>PavXTeam.Enabled && !r.prefab;
    static void ClearRemote(string key)
    {
        foreach(var id in remoteObjects.Where(x=>x.Value==key).Select(x=>x.Key).ToArray())
            remoteObjects.Remove(id);
    }
    internal static bool RemoteObject(string id,int actor)
        =>id!=null && remoteObjects.TryGetValue(id,out var key) && rooms.TryGetValue(key,out var r)
          && !r.loaded && (actor<0 || r.members.Contains(actor));
    internal static bool Subscribed(NetPeer peer,string key)
        =>!Core.IsServer || !PavXTeam.Enabled || (rooms.TryGetValue(key,out var room) && room.members.Contains(peer.Id));

    internal static bool ForwardDetached<T>(NetPeer sender,T msg) where T:class,LiteNetLib.Utils.INetSerializable,new()
    {
        if(!PavXTeam.Enabled || string.IsNullOrEmpty(Receiving) || !rooms.TryGetValue(Receiving,out var room) ||
            room.loaded || room.prefab)return false;
        string id=PavXGuard.Key(msg);
        bool Known(string key)=>key!=null && remoteObjects.TryGetValue(key,out var context) && context==room.key;
        if(!room.members.Contains(sender.Id) || !Guid.TryParseExact(id,"D",out _))return true;
        if(msg is ObjectSpawnMessage spawn)
        {
            if(spawn.Context!=room.key || remoteObjects.ContainsKey(id) || GlobalIdManager.GetObject(id) ||
               (!string.IsNullOrEmpty(spawn.ParentId) && !Known(spawn.ParentId)))return true;
        }
        else if(!Known(id))return true;
        if(msg is HierarchyMoveObjectMessage move && (move.Context!=room.key || move.ObjId==move.ParentId ||
           (!string.IsNullOrEmpty(move.ParentId) && !Known(move.ParentId))))return true;
        if(PavXGuard.Rejection(sender.Id,msg,out _)!=null)return true;
        if(msg is ObjectSpawnMessage)remoteObjects[id]=room.key;
        if(msg is ObjectDestroyMessage){remoteObjects.Remove(id);PavXSession.Forget(id);}
        PavXGuard.Commit(sender.Id,msg);
        foreach(int actor in room.members)
            if(actor!=sender.Id && Peer(actor) is NetPeer target)Core.SendToPeer(target,msg);
        return true;
    }

    static void Announce(Room r)
    {
        foreach(var p in Peers())Send(p,"catalog",r.key,r.title);
    }
    static void Catalog(string key,string title)
    {
        if(!key.StartsWith("s") || key.Length!=33 || rooms.ContainsKey(key))return;
        rooms.Add(key,new Room{key=key,title=title});revision++;
    }
    static void Subscribe(Room r,int actor)
    {
        if(actor>=0 && r.members.Contains(actor))return;
        if(!transfers.TryGetValue(r.key,out var t))transfers[r.key]=t=new Transfer();
        t.waiting.Add(actor);
        if(t.source!=None)return;
        t.expires=EditorApplication.timeSinceStartup+90;
        t.token=Guid.NewGuid().ToString("N");
        if(r.loaded)
        {
            try{using var snapshot=PackScene(r.scene);Deliver(r,t,snapshot);}
            catch(Exception e){Failed(r,e.Message);}
            return;
        }
        var provider=r.members.FirstOrDefault(id=>Peer(id)!=null && !PavXGuard.ReadOnly.Contains(id));
        if(r.members.Contains(provider) && !PavXGuard.ReadOnly.Contains(provider))
        {
            t.source=provider;
            Send(Peer(provider),"captureScene",r.key,t.token);
        }
        else if(r.members.Count==0 && actor>=0 && !PavXGuard.ReadOnly.Contains(actor))
        {
            t.source=actor;
            Send(Peer(actor),"seedScene",r.key,t.token);
        }
        else Failed(r,"No editable copy available.");
    }

    // A dirty scene can change again without Unity incrementing its dirty
    // counter. Reuse it only for delta fallback within the same join call.
    static Scene cachedScene;
    static Snapshot cached;
    static bool cachedDirty;
    static string cachedPath;
    static long cachedLength;
    static void ReleaseDirtyImage(){if(cachedDirty)DropImage();}
    static DateTime cachedWrite;
    internal static void InvalidateImage(string context)
    {
        if(cached!=null && context!="" && SceneKey(cachedScene)==context)DropImage();
    }
    static void DropImage()
    {
        cached?.Dispose();cached=null;cachedScene=default;
    }
    internal static Snapshot PackScene(Scene scene,bool preparingDelta=false)
    {
        var source=scene.path;
        bool dirty=scene.isDirty || !File.Exists(source);
        var write=dirty?default:File.GetLastWriteTimeUtc(source);
        long length=dirty?0:new FileInfo(source).Length;
        if(cached!=null && cachedScene==scene && cachedDirty==dirty && cachedWrite==write &&
            cachedPath==source && cachedLength==length && !cached.ready.IsFaulted &&
            File.Exists(cached.index) && (!cached.ready.IsCompleted || File.Exists(cached.file)))
            return cached.Retain();
        DropImage();
        var snapshot=new Snapshot();
        try
        {
            if(dirty)
            {
                string relative="Library/PavX/Transfers/"+Path.GetFileName(snapshot.file);
                if(!EditorSceneManager.SaveScene(scene,relative,true))throw new IOException("Cannot snapshot this scene");
            }
            else snapshot.CopySaved(source);
            var objects=PavXSceneDelta.Objects(scene);
            using(var writer=new BinaryWriter(File.Create(snapshot.index)))
            {
                writer.Write(objects.Length);
                writer.Write(PavXSceneDelta.Shape(objects));
                foreach(var go in objects)writer.Write(Guid.Parse(GlobalIdManager.GetId(go,Core.LocalUser.Nick)).ToByteArray());
            }
            if(dirty && !preparingDelta)return snapshot;
            cachedPath=source;cachedLength=length;
            cachedScene=scene;cachedWrite=write;cachedDirty=dirty;
            cached=snapshot.Retain();
            return snapshot;
        }
        catch{snapshot.Dispose();throw;}
    }

    static void StreamScene(NetPeer peer,Room r,Snapshot snapshot,string token)
    {
        PavXSnapshotTcp.Start(peer,token,snapshot);
        Send(peer,"sceneBegin",r.key,token);
    }

    static void Deliver(Room r,Transfer t,Snapshot snapshot)
    {
        var table=ReadIds(snapshot,out _);
        if(!r.loaded && table.Any(id=>GlobalIdManager.GetObject(id) ||
            (remoteObjects.TryGetValue(id,out var other) && other!=r.key)))throw new IOException("Overlapping workspace IDs");
        if(t.waiting.Contains(Local))InstallScene(r,snapshot);
        transfers.Remove(r.key);
        foreach(int id in t.waiting)
        {
            if(id<0 || Peer(id)==null)continue;
            if(id!=t.source)StreamScene(Peer(id),r,snapshot,t.token);
            r.members.Add(id);
            if(r.loaded)PavXTerrain.Snapshot(Peer(id),r.scene);
            if(entering.Remove(id))Core.SendToPeer(Peer(id),new PavXLoaded{Count=table.Length});
        }
        if(!r.loaded)
        {
            ClearRemote(r.key);
            foreach(string id in table)remoteObjects[id]=r.key;
        }
        PavXSession.Publish();
        revision++;
    }
    static string[] ReadIds(Snapshot snapshot,out byte[] shape)
    {
        using var reader=new BinaryReader(File.OpenRead(snapshot.index));
        int count=reader.ReadInt32();
        if(count<0 || reader.BaseStream.Length!=36L+count*16L)throw new IOException("Invalid scene object table");
        shape=reader.ReadBytes(32);
        var ids=new string[count];
        for(int i=0;i<count;i++)ids[i]=new Guid(reader.ReadBytes(16)).ToString();
        if(ids.Distinct().Count()!=count)throw new IOException("Duplicate scene IDs");
        return ids;
    }
    internal static bool SaveWorkspace(Scene scene)
    {
        var room=Find(scene);
        if(!Core.Ready || room==null || !Independent(room) || !SharedPath(room.title) ||
           (!Core.IsServer && PavXGuard.GuestsReadOnly) || PavXCollab.Locked(room.title))return false;
        PavXProjectPaths.CheckedPath(PavXTeam.Root,room.title,false);
        if(scene.path!=room.title && SM.GetSceneByPath(room.title).isLoaded)return false;
        return EditorSceneManager.SaveScene(scene,room.title,scene.path!=room.title);
    }
    static void SwitchTo(Room r)
    {
        var old=SM.GetActiveScene();
        if(!SM.SetActiveScene(r.scene))throw new IOException("Cannot activate scene");
        PavXRecovery.SetLive(r.scene);
        PavXEnvironment.Baseline(r.key);
        wantedScene="";
        if(old!=r.scene && Find(old) is Room previous && !previous.prefab)
        {
            if(old.isDirty && !PavXRecovery.Backup(old,"workspace"))return;
            EditorSceneManager.CloseScene(old,true);
        }
        revision++;
    }
    static void InstallScene(Room r,Snapshot snapshot)
    {
        using var steps=InstallSteps(r,snapshot,false);
        while(steps.MoveNext()){}
    }
    static IEnumerator<bool> InstallSteps(Room r,Snapshot snapshot,bool staged)
    {
        if(r.loaded || !SharedPath(r.title))throw new IOException("Scene unavailable locally");
        byte[] shape=null;
        string[] ids=snapshot==null?null:ReadIds(snapshot,out shape);
        string source=snapshot?.file??r.title;
        if(!PavXAssets.DiskSpace(new FileInfo(source).Length))throw new IOException("Insufficient space for scene import");
        var path=AssetDatabase.GenerateUniqueAssetPath("Assets/PavX-"+Path.GetFileName(r.title));
        Scene scene=default;
        bool committed=false;
        try
        {
            // A guest owns its download exclusively. A relaying host must keep
            // the source available until the last outgoing pipe finishes.
            if(staged)File.Move(source,path);
            else File.Copy(source,path);
            AssetDatabase.ImportAsset(path,staged?ImportAssetOptions.Default:ImportAssetOptions.ForceSynchronousImport);
            if(staged)yield return true;
            scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
            if(!scene.isLoaded)throw new IOException("Cannot open scene");
            if(staged)yield return true;
            var objects=PavXSceneDelta.Objects(scene);
            if(ids!=null && (objects.Length!=ids.Length || !PavXSceneDelta.Shape(objects).SequenceEqual(shape) ||
                ids.Any(id=>GlobalIdManager.GetObject(id))))
                throw new IOException("Scene hierarchy or ID mismatch");
            if(ids!=null)
            {
                double until=EditorApplication.timeSinceStartup+.003;
                for(int i=0;i<ids.Length;i++)
                {
                    if(!objects[i] || GlobalIdManager.GetObject(ids[i]))throw new IOException("Scene changed during binding");
                    GlobalIdManager.RegisterCustomId(ids[i],objects[i],"");
                    if(staged && (i&127)==127 && EditorApplication.timeSinceStartup>=until)
                    {
                        yield return true;
                        until=EditorApplication.timeSinceStartup+.003;
                    }
                }
            }
            if(!rooms.TryGetValue(r.key,out var current) || current!=r)throw new IOException("Workspace closed");
            r.scene=scene;
            committed=true;
        }
        finally
        {
            if(!committed)
            {
                if(scene.isLoaded)EditorSceneManager.CloseScene(scene,true);
                if(File.Exists(path))AssetDatabase.DeleteAsset(path);
            }
        }
        ClearRemote(r.key);
        PavXHierarchyManager.RefreshCache();
        if(PavXRecovery.Receiving)
        {
            PavXRecovery.UseScene(scene);
            PavXEnvironment.Baseline(r.key);
            wantedScene="";
        }
        else SwitchTo(r);
    }
    static void Failed(Room r,string reason)
    {
        if(transfers.Remove(r.key,out var t) && Core.IsServer)
            foreach(int id in t.waiting)if(id>=0 && Peer(id)!=null)
            {
                if(entering.Remove(id))Peer(id).Disconnect();
                else Send(Peer(id),"sceneUnavailable",r.key);
            }
        wantedScene="";
        Debug.LogWarning("[PavX] Workspace transfer failed. "+reason);
    }
    static void Leave(Room r,int id)
    {
        r.members.Remove(id);
        if(transfers.TryGetValue(r.key,out var t))
        {
            t.waiting.Remove(id);
            if(t.source==id)Failed(r,"Source left the scene.");
        }
        if(!r.loaded && r.members.Count==0 && !transfers.ContainsKey(r.key))Remove(r);
    }

    static bool SceneControl(Msg m,NetPeer peer)
    {
        if(!PavXTeam.Enabled)return false;
        if(!Core.IsServer && m.Op=="catalog"){Catalog(m.Key,m.Text);return true;}
        if(!rooms.TryGetValue(m.Key,out var r) || r.prefab)return false;
        if(!Core.IsServer && m.Op=="initialRoom" && PavXRecovery.Receiving)
        {
            wantedScene=AssetDatabase.AssetPathToGUID(r.title);
            return true;
        }
        if(Core.IsServer && m.Op=="leaveScene"){Leave(r,peer.Id);return true;}
        if(!Core.IsServer && (m.Op=="seedScene" || m.Op=="captureScene"))
        {
            try
            {
                if(m.Op=="seedScene")
                {
                    if(PavXMigration.Retained(r.title,out var working))
                    {
                        r.scene=working;
                        PavXRecovery.UseScene(working);
                        PavXHierarchyManager.RefreshCache();
                        wantedScene="";
                    }
                    else InstallScene(r,null);
                }
                if(!r.loaded || PavXGuard.GuestsReadOnly)throw new IOException("No writable scene");
                using var snapshot=PackScene(r.scene);
                StreamScene(peer,r,snapshot,m.Text);
            }
            catch(Exception e){Send(peer,"captureFailed",r.key,m.Text);Failed(r,e.Message);}
            return true;
        }
        if(m.Op!="sceneBegin" && m.Op!="captureFailed")return false;
        transfers.TryGetValue(r.key,out var t);
        if(Core.IsServer && (t==null || t.source!=peer.Id || t.token!=m.Text || PavXGuard.ReadOnly.Contains(peer.Id)))return true;
        if(m.Op=="captureFailed"){Failed(r,"No snapshot");return true;}
        if(!Core.IsServer && (r.loaded || wantedScene!=AssetDatabase.AssetPathToGUID(r.title)))
            throw new IOException("Unexpected scene");
        if(t!=null)t.expires=double.PositiveInfinity;
        using var input=new Snapshot();
        if(!SharedPath(r.title))throw new IOException("Unknown scene path");
        IEnumerator<bool> Apply(Snapshot snapshot)
        {
            if(!rooms.TryGetValue(r.key,out var current) || current!=r)yield break;
            if(Core.IsServer)
            {
                if(transfers.TryGetValue(r.key,out var pendingTransfer) && pendingTransfer==t &&
                   !PavXGuard.ReadOnly.Contains(peer.Id))Deliver(r,t,snapshot);
                yield break;
            }
            using var steps=InstallSteps(r,snapshot,true);
            while(steps.MoveNext())yield return true;
        }
        void CancelSwitch()
        {
            wantedScene="";
            Send(peer,"leaveScene",r.key);
        }
        PavXSnapshotTcp.Start(peer,m.Text,input,Apply,Path.GetFullPath(r.title),
            !Core.IsServer && !PavXRecovery.Receiving?(Action)CancelSwitch:null);
        return true;
    }
}
