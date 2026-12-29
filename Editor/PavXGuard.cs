#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using LiteNetLib;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class PavXGuard
{
    public static bool AllowScripts;
    static readonly Dictionary<string,(string remote,string local)> missingTags = new Dictionary<string,(string,string)>();
    static readonly HashSet<string> warnedTags = new HashSet<string>();
    static bool KnownTag(string tag) => tag=="Untagged" || UnityEditorInternal.InternalEditorUtility.tags.Contains(tag);

    // Bound persistent project changes from a remote session.
    const int MaxNewTags = 128;
    static readonly HashSet<string> attemptedTags = new HashSet<string>();

    static bool EnsureLocalTag(string tag)
    {
        if(KnownTag(tag)) return true;
        if(string.IsNullOrWhiteSpace(tag) || tag.Length > 255 || tag.Any(char.IsControl) ||
           attemptedTags.Count >= MaxNewTags || !attemptedTags.Add(tag)) return false;
        try
        {
            var settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if(settings.Length == 0 || !settings[0]) return false;
            UnityEditorInternal.InternalEditorUtility.AddTag(tag);
            AssetDatabase.SaveAssetIfDirty(settings[0]);
            return KnownTag(tag);
        }
        catch(Exception ex)
        {
            Debug.LogWarning("[PavX] Cannot add project tag: " + ex.Message);
            return false;
        }
    }

    public static void ApplyTag(GameObject go, ObjectStateMessage state)
    {
        if(Core.IsServer || EnsureLocalTag(state.Tag))
        {
            go.tag=state.Tag;
            missingTags.Remove(state.Id);
            return;
        }
        missingTags[state.Id]=(state.Tag,go.tag);
        if(warnedTags.Count < MaxNewTags && warnedTags.Add(state.Tag))
            PavXLogManager.Log("[TAG] Could not register a host tag. Kept the local tag and applied other fields.", NetLogType.Warning);
    }

    public static string OutgoingTag(string id,string local)
    {
        if(!Core.IsServer && missingTags.TryGetValue(id,out var saved) && local==saved.local)
            return saved.remote;
        return local;
    }

    public static void ForgetTag(string id) => missingTags.Remove(id);
    public static bool GuestsReadOnly;
    public static readonly HashSet<int> ReadOnly=new HashSet<int>();
    static Dictionary<string,Type> types;
    static readonly Dictionary<string,(long revision,int author)> changes=new Dictionary<string,(long,int)>();
    public static long Revision, Received;
    public static void Reset(){ReadOnly.Clear();changes.Clear();missingTags.Clear();warnedTags.Clear();attemptedTags.Clear();Revision=Received=0;}
    public static void Disconnect(int peer)
    {
        ReadOnly.Remove(peer);
        foreach(var key in changes.Where(p=>p.Value.author==peer).Select(p=>p.Key).ToArray())
            changes[key]=(changes[key].revision,-2);
    }
    public static Type Resolve(string name)
    {
        if(string.IsNullOrEmpty(name)||name.Length>1024)return null;
        if(types==null)
        {
            types=new Dictionary<string,Type>();
            foreach(var t in TypeCache.GetTypesDerivedFrom<Component>())
                if(!t.IsAbstract&&!t.ContainsGenericParameters&&t!=typeof(PavXIdentity)&&!typeof(Transform).IsAssignableFrom(t)
                    && t.AssemblyQualifiedName!=null)types[t.AssemblyQualifiedName]=t;
        }
        if(!types.TryGetValue(name,out var type))return null;
        if(typeof(MonoBehaviour).IsAssignableFrom(type) && !AllowScripts)return null;
        return type;
    }
    public static bool Field(SerializedProperty p)
    {
        if(p==null || !p.editable || p.propertyPath.Length>1024)return false;
        string path=p.propertyPath;
        if(path=="m_TerrainData" && (p.serializedObject.targetObject is Terrain || p.serializedObject.targetObject is TerrainCollider))return false;
        if(path.StartsWith("m_Prefab") || path.StartsWith("m_CorrespondingSource") ||
           path.StartsWith("m_GameObject") || path.StartsWith("m_ObjectHideFlags") ||
           path.Contains("m_Script") || path.Contains("m_PersistentCalls"))return false;
        return true;
    }
    public static bool Finite(params float[] values) => values.All(x=>!float.IsNaN(x)&&!float.IsInfinity(x)&&Math.Abs(x)<1e9f);
    public static string Key(object msg) => msg switch {
        TransformMessage t=>t.Id, ObjectStateMessage s=>s.Id, ObjectDestroyMessage d=>d.GlobalId,
        HierarchyMoveObjectMessage h=>h.ObjId, ObjectSpawnMessage p=>p.GlobalId,
        ComponentActionMessage a=>a.ObjectId, ComponentUpdateMessage u=>u.ObjectId, _=>null
    };
    public static bool Valid(object msg)
    {
        if(!Guid.TryParseExact(Key(msg),"D",out _))return false;
        bool Parent(string id)=>string.IsNullOrEmpty(id)||GlobalIdManager.GetObject(id)||PavXContexts.RemoteObject(id,-1);
        switch(msg)
        {
            case TransformMessage t: return Finite(t.PX,t.PY,t.PZ,t.RX,t.RY,t.RZ,t.RW,t.SX,t.SY,t.SZ);
            case ObjectStateMessage s: return s.Layer>=0&&s.Layer<32&&s.Name!=null&&s.Name.Length<=1024&&
                !string.IsNullOrEmpty(s.Tag) && s.Tag.Length<=1024 && (!Core.IsServer || KnownTag(s.Tag));
            case ObjectSpawnMessage o:
                return Parent(o.ParentId) && o.SiblingIndex>=0 && o.SiblingIndex<1000000 &&
                    Finite(o.PX,o.PY,o.PZ,o.RX,o.RY,o.RZ,o.RW) && (string.IsNullOrEmpty(o.AssetPath) ||
                    (o.AssetPath.StartsWith("root:") && Guid.TryParseExact(o.AssetPath.Substring(5),"N",out _)) ||
                    (o.AssetPath.StartsWith("child:") && o.AssetPath.Length<256));
            case HierarchyMoveObjectMessage h:
                var obj=GlobalIdManager.GetObject(h.ObjId);var parent=GlobalIdManager.GetObject(h.ParentId);
                return (obj || PavXContexts.RemoteObject(h.ObjId,-1)) && Parent(h.ParentId) && (!parent||!parent.transform.IsChildOf(obj.transform)) &&
                    h.SiblingIndex>=0&&h.SiblingIndex<1000000;
            case ComponentUpdateMessage u:return u.Slot>=0&&u.Slot<1024&&u.PropertyPath!=null&&u.PropertyPath.Length<=1024&&u.Value!=null;
            case ComponentActionMessage a:return a.Slot>=0&&a.Slot<1024&&
                (a.Action==ComponentActionMessage.ComponentAction.Add||a.Action==ComponentActionMessage.ComponentAction.Remove);
            default:return true;
        }
    }
    public static string Rejection(int actor,object msg, out bool valid)
    {
        valid=Valid(msg);
        if(!valid)
        {
            if(!Guid.TryParseExact(Key(msg),"D",out _))return "invalid object GUID";
            if(msg is ObjectSpawnMessage s && !string.IsNullOrEmpty(s.ParentId) && !GlobalIdManager.GetObject(s.ParentId))
                return "missing parent";
            if(msg is ObjectStateMessage state)
            {
                if(state.Layer<0 || state.Layer>=32)return $"invalid layer {state.Layer}";
                if(state.Name==null || state.Name.Length>1024)return "invalid object name";
                return "invalid or unknown tag";
            }
            return "invalid message fields";
        }
        if(!Core.IsServer)return null;
        if(ReadOnly.Contains(actor))return "read-only peer";
        if(!PavXSession.AllowMessage(actor,msg))return "object or hierarchy locked";
        if(Received>Revision)return "future revision";
        if(msg is ObjectSpawnMessage spawn && !string.IsNullOrEmpty(spawn.AssetPath) && spawn.AssetPath.StartsWith("root:"))
        {
            var path=AssetDatabase.GUIDToAssetPath(spawn.AssetPath.Substring(5));
            if(!path.StartsWith("Assets/") || !AssetDatabase.LoadAssetAtPath<GameObject>(path))return "unavailable prefab";
        }
        var id=Key(msg);
        return changes.TryGetValue(id,out var prior) && prior.author!=actor && prior.revision>Received
            ? "stale revision" : null;
    }
    public static void Commit(int actor,object msg)
    {
        var key=Key(msg);
        if(Core.IsServer && !string.IsNullOrEmpty(key))changes[key]=(++Revision,actor);
    }
}
#endif
