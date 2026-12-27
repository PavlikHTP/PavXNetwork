#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEditor;
using UnityEngine;
using Core=PavXNetworkCore;

public class PavXPrefab : INetSerializable
{
    public string Op {get;set;}="";
    public string Id {get;set;}="";
    public string Guid {get;set;}="";
    public void Serialize(NetDataWriter w){w.Put(Op);w.Put(Id);w.Put(Guid);}
    public void Deserialize(NetDataReader r){Op=r.GetString();Id=r.GetString();Guid=r.GetString();}
}

public static class PavXPrefabs
{
    [MenuItem("PavX/Prefab/Apply all (host)")] static void Apply()=>Request("apply");
    [MenuItem("PavX/Prefab/Revert all")] static void Revert()=>Request("revert");
    [MenuItem("PavX/Prefab/Unpack outermost")] static void Unpack()=>Request("unpack");
    [MenuItem("PavX/Prefab/Unpack completely")] static void Flatten()=>Request("flatten");
    [MenuItem("PavX/Resync clients (host)")]
    static void Resync()
    {
        if(!Core.Ready || !Core.IsServer)return;
        foreach(var peer in Core.Peers.Keys.ToArray())
            if(Core.Manager.GetPeerById(peer) is NetPeer p)Core.Resync(p);
    }

    static void Request(string op)
    {
        if(!Core.Ready || !Selection.activeGameObject)return;
        var root=PrefabUtility.GetOutermostPrefabInstanceRoot(Selection.activeGameObject);
        if(!root || root.scene!=PavXRecovery.Live){Debug.LogWarning("Select a live prefab instance.");return;}
        var m=new PavXPrefab{Op=op,Id=GlobalIdManager.GetId(root,Core.LocalUser.Nick)};
        if(Core.IsServer) Execute(m,-1);
        else if(op!="apply")Core.SendMessage(m);
        else Debug.LogWarning("Only the host can apply prefab assets.");
    }
    public static void Receive(PavXPrefab m,NetPeer peer)
    {
        if(Core.IsServer)
        {
            if(m.Op=="apply" || m.Op=="reload" || PavXGuard.ReadOnly.Contains(peer.Id))return;
            if(m.Op=="revert" || m.Op=="unpack" || m.Op=="flatten")
                Execute(m,peer.Id);
            return;
        }
        if(m.Op=="reload" && PavXSession.Loaded)
        {
            if(!PavXRecovery.StartIncoming())throw new IOException("Unable to stage resync");
            PavXSession.Reset();
            PavXSelectionHandler.Clear();
            GlobalIdManager.Reset();
            PavXHierarchyManager.Clear();
        }
    }

    public static bool Execute(PavXPrefab m,int actor)
    {
        var root=GlobalIdManager.GetObject(m.Id);
        if(!Core.IsServer || !root || root.scene!=PavXRecovery.Live ||
           root!=PrefabUtility.GetOutermostPrefabInstanceRoot(root) ||
           !PavXSession.Allow(actor,m.Id,true) || PavXGuard.ReadOnly.Contains(actor))return false;
        string path=PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root);
        if(m.Op=="apply" && (actor!=-1 || !path.StartsWith("Assets/") || !path.EndsWith(".prefab")))return false;
        if(!PavXRecovery.Backup(root.scene,"prefab"))return false;
        var before=root.GetComponentsInChildren<PavXIdentity>(true)
            .Select(x=>(go:x.gameObject,id:x.NetworkId,nick:x.OwnerNick)).ToArray();
        Core.IsInternalHierarchyChange=Core.IsApplyingRemoteChange=true;
        try
        {
            switch(m.Op)
            {
                case "apply":
                    File.Copy(path,Path.Combine(PavXRecovery.Folder,Guid.NewGuid()+".prefab"));
                    foreach(var x in before)
                    {
                        var identity=x.go.GetComponent<PavXIdentity>();
                        if(identity && !PrefabUtility.GetCorrespondingObjectFromSource(identity))
                            UnityEngine.Object.DestroyImmediate(identity);
                    }
                    PrefabUtility.ApplyPrefabInstance(root,InteractionMode.AutomatedAction);
                    PavXAssets.Invalidate(path);
                    Core.SendMessage(new PavXPrefab{Op="apply",Guid=AssetDatabase.AssetPathToGUID(path)});
                    break;
                case "revert":
                    PrefabUtility.RevertPrefabInstance(root,InteractionMode.AutomatedAction);
                    var source=PrefabUtility.GetCorrespondingObjectFromSource(root);
                    if(source && root.name!=source.name)root.name=source.name;
                    break;
                case "unpack": case "flatten":
                    PrefabUtility.UnpackPrefabInstance(root,m.Op=="flatten"?PrefabUnpackMode.Completely:PrefabUnpackMode.OutermostRoot,InteractionMode.AutomatedAction);break;
                default:return false;
            }
        }
        finally
        {
            Core.IsInternalHierarchyChange=Core.IsApplyingRemoteChange=false;
            foreach(var x in before) if(x.go)GlobalIdManager.RegisterCustomId(x.id,x.go,x.nick);
            PavXHierarchyManager.RefreshCache();
        }
        PavXGuard.Commit(actor,new ObjectStateMessage{Id=m.Id});
        Resync();
        return true;
    }
}
#endif
