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

        if (_entityToId.TryGetValue(instId, out string cachedId) && GetObject(cachedId) == obj && obj.TryGetComponent<PavXIdentity>(out var cached) && cached.NetworkId == cachedId)
            return cachedId;

        if (obj.TryGetComponent<PavXIdentity>(out var identity) && Guid.TryParseExact(identity.NetworkId, "D", out _)
            && (GetObject(identity.NetworkId) == null || GetObject(identity.NetworkId) == obj))
        {
            _entityToId[instId] = identity.NetworkId;
            _idToObj[identity.NetworkId] = obj;
            return identity.NetworkId;
        }

        string newGuid = Guid.NewGuid().ToString();
        if (identity == null) identity = obj.AddComponent<PavXIdentity>();

        identity.NetworkId = newGuid;
        identity.OwnerNick = creatorNick;
        UnityEditor.EditorUtility.SetDirty(identity);
        if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(identity))
            UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(identity);

        _entityToId[instId] = newGuid;
        _idToObj[newGuid] = obj;
        return newGuid;
    }

    public static void RegisterCustomId(string id, GameObject obj, string owner)
    {
        if (obj == null || string.IsNullOrEmpty(id)) return;

        if (!obj.TryGetComponent<PavXIdentity>(out var identity))
            identity = obj.AddComponent<PavXIdentity>();
        
        identity.NetworkId = id;
        identity.OwnerNick = owner;

        _idToObj[id] = obj;
        _entityToId[obj.GetEntityId()] = id;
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
