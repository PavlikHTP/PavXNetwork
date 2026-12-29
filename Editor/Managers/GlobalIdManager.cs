#if UNITY_EDITOR
using UnityEngine;
using System.Collections.Generic;
using System;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class GlobalIdManager
{
    private static readonly Dictionary<string, GameObject> _idToObj = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    private static readonly Dictionary<EntityId, string> _entityToId = new Dictionary<EntityId, string>();
    
    public static string GetId(GameObject obj, string creatorNick)
    {
        if (obj == null) return string.Empty;
        EntityId instId = obj.GetEntityId();

        if(_entityToId.TryGetValue(instId,out var cached) && GetObject(cached)==obj)return cached;
        string id=Guid.NewGuid().ToString();
        RegisterCustomId(id,obj,creatorNick);
        return id;
    }

    public static void RegisterCustomId(string id,GameObject obj,string owner)
    {
        if(!obj || string.IsNullOrEmpty(id))return;
        if(_idToObj.TryGetValue(id,out var prior) && prior && prior!=obj)_entityToId.Remove(prior.GetEntityId());
        ClearCache(obj.GetEntityId());
        _idToObj[id]=obj;
        _entityToId[obj.GetEntityId()]=id;
    }

    public static GameObject GetObject(string globalId)
    {
        if (string.IsNullOrEmpty(globalId)) return null;
        _idToObj.TryGetValue(globalId, out GameObject obj);
        return obj;
    }
    
    public static bool IsRegistered(GameObject go) =>
        _entityToId.TryGetValue(go.GetEntityId(), out var id) && GetObject(id) == go;

    public static void Reset()
    {
        _entityToId.Clear();
        _idToObj.Clear();
    }

    public static void ClearCache(EntityId instId)
    {
        if (_entityToId.Remove(instId, out string id))
        {
            _idToObj.Remove(id);
        }
    }
}
#endif
