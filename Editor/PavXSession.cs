#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEditor;
using UnityEngine;
using Core = PavXNetworkCore;

public class PavXLoaded : INetSerializable
{
    public int Count {get;set;}
    public void Serialize(NetDataWriter w) => w.Put(Count);
    public void Deserialize(NetDataReader r) => Count = r.GetInt();
}

public class PavXStructure : INetSerializable
{
    public string Id {get;set;}
    public string[] Types {get;set;}
    public void Serialize(NetDataWriter w) { w.Put(Id); w.PutArray(Types); }
    public void Deserialize(NetDataReader r) { Id=r.GetString(); Types=r.GetStringArray(); }
}

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class PavXSession
{
    // Host uses -1. Only the server changes ownership.
    static readonly Dictionary<string,int> owners = new Dictionary<string,int>();
    static readonly Dictionary<EntityId,List<Entry>> entries = new Dictionary<EntityId,List<Entry>>();
    public static bool Loaded;

    struct Entry
    {
        public EntityId instance;
        public Type type;
        public int slot;
    }

    internal static void Detach(EntityId key,string id,bool keepLocks)
    {
        entries.Remove(key);
        if(!keepLocks) owners.Remove(id);
    }
    public static void Forget(string id)
    {
        PavXGuard.ForgetTag(id);
        if (Core.IsServer && owners.Remove(id)) Publish();
    }

    static Component[] Components(GameObject go) => go.GetComponents<Component>()
        .Where(c => c && !(c is Transform) && !(c is PavXIdentity)).ToArray();

    public static void SendStructure(GameObject go,NetPeer peer)
    {
        Core.SendToPeer(peer,new PavXStructure {
            Id=GlobalIdManager.GetId(go,Core.LocalUser.Nick),
            Types=Components(go).Select(c=>c.GetType().AssemblyQualifiedName).ToArray()
        });
    }

    public static void Trim(GameObject go,string[] types)
    {
        var wanted=types.GroupBy(t=>t).ToDictionary(g=>g.Key,g=>g.Count());
        var extras=new List<Component>();
        foreach(var c in Components(go))
        {
            var name=c.GetType().AssemblyQualifiedName;
            if(wanted.TryGetValue(name,out var count) && count>0) wanted[name]=count-1;
            else extras.Add(c);
        }
        extras.Reverse();
        foreach(var c in extras) if(c && (!(c is MonoBehaviour) || PavXGuard.AllowScripts)) UnityEngine.Object.DestroyImmediate(c);
    }

    public static void Correct(NetPeer peer,object message)
    {
        string id = message switch {
            ComponentActionMessage a => a.ObjectId, ComponentUpdateMessage u => u.ObjectId,
            TransformMessage t => t.Id, ObjectStateMessage s => s.Id,
            HierarchyMoveObjectMessage h => h.ObjId, _ => null
        };
        var go=GlobalIdManager.GetObject(id);
        if (!go) return;
        var tr=go.transform;
        Core.SendToPeer(peer,new HierarchyMoveObjectMessage { Context=PavXContexts.Id(go), ObjId=id, ParentId=tr.parent ?
            GlobalIdManager.GetId(tr.parent.gameObject,Core.LocalUser.Nick) : "", SiblingIndex=tr.GetSiblingIndex() });
        Core.SendToPeer(peer,new TransformMessage { Id=id,PX=tr.position.x,PY=tr.position.y,PZ=tr.position.z,
            RX=tr.rotation.x,RY=tr.rotation.y,RZ=tr.rotation.z,RW=tr.rotation.w,
            SX=tr.localScale.x,SY=tr.localScale.y,SZ=tr.localScale.z });
        Core.SendToPeer(peer,new ObjectStateMessage { Id=id,Name=go.name,Tag=go.tag,Layer=go.layer,
            IsActive=go.activeSelf,StaticFlags=(int)GameObjectUtility.GetStaticEditorFlags(go) });
        if (message is ComponentActionMessage || message is ComponentUpdateMessage)
        {
            SendStructure(go,peer);
            PavXComponentManager.SyncAllComponents(go,peer);
        }
    }

    public static void Reset()
    {
        owners.Clear();
        entries.Clear();
        PavXTerrain.Reset();
        Loaded = false;
    }

    internal static bool Owns(int actor,string id)=>owners.TryGetValue(id,out var owner) && owner==actor;

    public static void Select(int actor, string[] ids)
    {
        if (!Core.IsServer) return;
        foreach (var id in owners.Where(x => x.Value == actor || (!GlobalIdManager.GetObject(x.Key) && !PavXContexts.RemoteObject(x.Key,x.Value))).Select(x => x.Key).ToArray())
            owners.Remove(id);
        foreach (var id in ids ?? Array.Empty<string>())
            if (!owners.ContainsKey(id) && (PavXContexts.RemoteObject(id,actor) || (GlobalIdManager.GetObject(id) is GameObject go && go && PavXContexts.CanSelect(actor,go) && !go.TryGetComponent<Terrain>(out _)))) owners.Add(id,actor);
        if (actor >= 0)
            PavXSelectionHandler.UpdateRemoteSelection(actor, owners.Where(x => x.Value == actor).Select(x => x.Key).ToArray());
        Publish();
    }

    public static void Publish()
    {
        var groups = owners.GroupBy(pair => pair.Value).ToArray();
        foreach (var id in Core.Peers.Keys)
        {
            if (Core.Manager.GetPeerById(id) is not NetPeer peer) continue;
            bool first = true;
            foreach (var group in groups)
            {
                if (group.Key == id) continue;
                var info = group.Key == -1 ? Core.LocalUser :
                    Core.Peers.TryGetValue(group.Key, out var owner) ? owner.Info : null;
                if (info == null) continue;
                Core.SendToPeer(peer, new SelectionMessage {
                    Reset=first, Owner=group.Key, Nick=info.Nick, Active=info.IsActive,
                    R=info.R, G=info.G, B=info.B, GlobalIds=group.Select(x=>x.Key).ToArray()
                });
                first=false;
            }
            if (first) Core.SendToPeer(peer,new SelectionMessage {Reset=true,GlobalIds=Array.Empty<string>()});
        }
    }

    public static bool Allow(int actor, string id, bool subtree = false)
    {
        if (!Core.IsServer || string.IsNullOrEmpty(id)) return true;
        if (PavXTerrain.Busy(id,actor,subtree)) return false;
        if (owners.TryGetValue(id,out var owner) && owner != actor) return false;
        if (!subtree) return true;
        var root = GlobalIdManager.GetObject(id);
        if (!root) return true;
        foreach (var pair in owners)
        {
            var child = GlobalIdManager.GetObject(pair.Key);
            if (pair.Value != actor && child && child.transform.IsChildOf(root.transform)) return false;
        }
        return true;
    }

    public static bool AllowMessage(int actor, object msg)
    {
        switch (msg)
        {
            case ComponentActionMessage a: return Allow(actor,a.ObjectId);
            case ComponentUpdateMessage u: return Allow(actor,u.ObjectId);
            case TransformMessage t: return Allow(actor,t.Id);
            case ObjectStateMessage s: return Allow(actor,s.Id);
            case ObjectDestroyMessage d: return Allow(actor,d.GlobalId,true);
            case ObjectSpawnMessage p: return Allow(actor,p.ParentId);
            case HierarchyMoveObjectMessage h: return Allow(actor,h.ObjId,true) && Allow(actor,h.ParentId);
            default: return true;
        }
    }

    public static void Remember(GameObject go, bool notify = false)
    {
        if (!go || !GlobalIdManager.IsRegistered(go)) return;
        var key = go.GetEntityId();
        var next = new List<Entry>();
        var counts = new Dictionary<Type,int>();
        foreach (var c in go.GetComponents<Component>())
        {
            if (!c || c is Transform || c is PavXIdentity) continue;
            var type = c.GetType();
            counts.TryGetValue(type,out int n);
            next.Add(new Entry{instance=c.GetEntityId(),type=type,slot=n});
            counts[type] = n+1;
        }
        entries.TryGetValue(key,out var old);
        entries[key] = next;
        if (!notify || old == null) return;
        var id = GlobalIdManager.GetId(go,Core.LocalUser.Nick);
        var remaining = new HashSet<EntityId>(next.Select(e=>e.instance));
        // Remove high slots first so earlier indices stay valid.
        for(int i=old.Count-1;i>=0;i--)
        {
            var e=old[i];
            if (remaining.Contains(e.instance)) continue;
            Core.SendMessage(new ComponentActionMessage {
                ObjectId=id, ComponentType=e.type.AssemblyQualifiedName, Slot=e.slot,
                Action=ComponentActionMessage.ComponentAction.Remove
            });
        }
        var previous = new HashSet<EntityId>(old.Select(e=>e.instance));
        if (next.Any(e=>!previous.Contains(e.instance)))
        {
            foreach(var c in Components(go))if(!previous.Contains(c.GetEntityId()))PavXUndo.Created(c);
            PavXComponentManager.SyncAllComponents(go,existing:previous);
        }
    }

    public static void Changed(ref ObjectChangeEventStream stream)
    {
        if (!Core.Ready || Core.IsApplyingRemoteChange || Core.IsInternalHierarchyChange) return;
        for (int i=0;i<stream.length;i++)
        {
            if (stream.GetEventType(i)!=ObjectChangeKind.ChangeGameObjectStructure) continue;
            stream.GetChangeGameObjectStructureEvent(i,out var change);
            Remember(EditorUtility.EntityIdToObject(change.entityId) as GameObject,true);
        }
    }
}
#endif
