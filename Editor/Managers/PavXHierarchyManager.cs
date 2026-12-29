#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class PavXHierarchyManager
{
    private static HashSet<string> _knownHierarchyIds = new HashSet<string>();
    private static Dictionary<string, (string parentId, int index, string context)> _hierarchyStateCache = new();
    internal static string ContextOf(string id)=>!string.IsNullOrEmpty(id) && _hierarchyStateCache.TryGetValue(id,out var state)?state.context:"";
    public static int Count => _knownHierarchyIds.Count;
    static readonly HashSet<EntityId> dirty = new HashSet<EntityId>();
    static readonly Dictionary<EntityId,string> reverse = new Dictionary<EntityId,string>();
    static bool queued;
    public static GameObject[] SceneObjects()
    {

        var list=new List<GameObject>();
        foreach(var scene in PavXContexts.Scenes)
        foreach(var root in scene.GetRootGameObjects())
            foreach(var t in root.GetComponentsInChildren<Transform>(true))
                if(Eligible(t.gameObject))list.Add(t.gameObject);
        return list.ToArray();
    }
    static bool Eligible(GameObject go) => go && PavXContexts.Contains(go) &&
        go.hideFlags==HideFlags.None && !go.name.StartsWith(PavXTags.RemoteCameraPrefix);

    public static void Track(ref ObjectChangeEventStream stream)
    {
        if(!PavXNetworkCore.Ready)return;
        for(int i=0;i<stream.length;i++)
        {
            switch(stream.GetEventType(i))
            {
                case ObjectChangeKind.CreateGameObjectHierarchy:
                    stream.GetCreateGameObjectHierarchyEvent(i,out var add);
                    dirty.Add(add.entityId);break;
                case ObjectChangeKind.DestroyGameObjectHierarchy:
                    stream.GetDestroyGameObjectHierarchyEvent(i,out var del);
                    dirty.Add(del.entityId);break;
                case ObjectChangeKind.ChangeGameObjectParent:
                    stream.GetChangeGameObjectParentEvent(i,out var move);
                    dirty.Add(move.entityId);break;
                case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                    stream.GetChangeGameObjectStructureHierarchyEvent(i,out var tree);
                    dirty.Add(tree.entityId);break;
                case ObjectChangeKind.UpdatePrefabInstances:
                    stream.GetUpdatePrefabInstancesEvent(i,out var prefabs);
                    foreach(var id in prefabs.entityIds)dirty.Add(id);
                    break;
            }
        }
        Schedule();
    }
    public static void Schedule()
    {
        if(queued || dirty.Count==0)return;
        queued=true;
        EditorApplication.delayCall+=CheckHierarchyChanges;
    }
    public static void Mark(GameObject go)
    {
        if(Eligible(go))dirty.Add(go.GetEntityId());
    }
    public static void UpdatePosition(GameObject go,string id)
    {
        var t=go.transform;
        var parent=t.parent?GlobalIdManager.GetId(t.parent.gameObject,PavXNetworkCore.LocalUser.Nick):"";
        _hierarchyStateCache[id]=(parent,t.GetSiblingIndex(),PavXContexts.Id(go));
    }

    public static void Order(GameObject[] all)
    {
        int Depth(Transform t) { int d = 0; while (t.parent) { d++; t = t.parent; } return d; }
        System.Array.Sort(all, (a,b) => {
            int diff = Depth(a.transform).CompareTo(Depth(b.transform));
            return diff != 0 ? diff : a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex());
        });
    }

    public static string PrefabKey(GameObject go)
    {
        var root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
        if (!root) return "";
        if (root == go)
            return "root:" + AssetDatabase.AssetPathToGUID(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go));
        var source = PrefabUtility.GetCorrespondingObjectFromSource(go);
        return source ? "child:" + GlobalObjectId.GetGlobalObjectIdSlow(source) : "";
    }

    public static GameObject ResolveSpawn(ObjectSpawnMessage msg)
    {
        string key = msg.AssetPath ?? "";
        if (key.StartsWith("root:"))
        {
            var path = AssetDatabase.GUIDToAssetPath(key.Substring(5));
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset) return (GameObject)PrefabUtility.InstantiatePrefab(asset,PavXContexts.SceneFor(msg.Context));
            Debug.LogWarning("[PavX] Missing prefab " + key + ". Check Assets and .meta files.");
        }
        if (key.StartsWith("child:"))
        {
            var parent = GlobalIdManager.GetObject(msg.ParentId);
            if (parent)
                foreach (Transform child in parent.transform)
                    if (PrefabKey(child.gameObject) == key && !GlobalIdManager.IsRegistered(child.gameObject))
                        return child.gameObject;
        }
        return msg.UI?new GameObject("Remote_Object",typeof(RectTransform)):new GameObject("Remote_Object");
    }

    public static void RefreshCache()
    {
        _knownHierarchyIds.Clear();
        _hierarchyStateCache.Clear();
        GameObject[] all = SceneObjects();
        Order(all);
        reverse.Clear();

        foreach (GameObject go in all)
        {
            if (go == null || go.name.StartsWith(PavXTags.RemoteCameraPrefix)) continue;
            string id = GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick);
            _knownHierarchyIds.Add(id);
            reverse[go.GetEntityId()]=id;
            PavXSession.Remember(go);
            string pId = go.transform.parent ? GlobalIdManager.GetId(go.transform.parent.gameObject, PavXNetworkCore.LocalUser.Nick) : "";
            _hierarchyStateCache[id] = (pId, go.transform.GetSiblingIndex(),PavXContexts.Id(go));
        }
    }

   public static void CheckHierarchyChanges()
{
    queued=false;
    if (!PavXNetworkCore.Ready || dirty.Count==0) return;
    var changed=new HashSet<GameObject>();
    var deleted=new List<string>();
    foreach(EntityId inst in dirty)
    {
        var obj=EditorUtility.EntityIdToObject(inst) as GameObject;
        if(Eligible(obj))
        {
            foreach(var t in obj.GetComponentsInChildren<Transform>(true))
                if(Eligible(t.gameObject))changed.Add(t.gameObject);
        }
        else if(reverse.TryGetValue(inst,out var oldId) && !GlobalIdManager.GetObject(oldId))
            deleted.Add(oldId);
    }
    dirty.Clear();
    foreach(var id in deleted)
        PavXNetworkCore.SendMessage(new ObjectDestroyMessage{GlobalId=id});
    if(deleted.Count!=0)
    {
        var stale=new List<EntityId>();
        foreach(var pair in reverse)
            if(!GlobalIdManager.GetObject(pair.Value))
            {
                stale.Add(pair.Key);
                _knownHierarchyIds.Remove(pair.Value);
                _hierarchyStateCache.Remove(pair.Value);
            }
        foreach(var key in stale){reverse.Remove(key);GlobalIdManager.ClearCache(key);}
    }
    var all=new List<GameObject>(changed).ToArray();
    Order(all);
    var created=new List<GameObject>();
    foreach (GameObject go in all)
    {
        if (go == null || go.name.StartsWith(PavXTags.RemoteCameraPrefix) || go.hideFlags != HideFlags.None || !go.scene.IsValid()) continue;

        string id = GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick);
        string currentParentId = go.transform.parent ? GlobalIdManager.GetId(go.transform.parent.gameObject, PavXNetworkCore.LocalUser.Nick) : "";
        int currentIndex = go.transform.GetSiblingIndex();

        if (_knownHierarchyIds.Add(id))
        {
            _hierarchyStateCache[id] = (currentParentId, currentIndex,PavXContexts.Id(go));
            reverse[go.GetEntityId()]=id;
            PavXSession.Remember(go);
            PavXUndo.Created(go);
            SendSpawn(go);
            created.Add(go);
            continue;
        }

        if (_hierarchyStateCache.TryGetValue(id, out var lastState))
        {
            if (lastState.parentId != currentParentId || lastState.index != currentIndex || lastState.context!=PavXContexts.Id(go))
            {
                PavXNetworkCore.SendMessage(new HierarchyMoveObjectMessage { Context=PavXContexts.Id(go), ObjId = id, ParentId = currentParentId, SiblingIndex = currentIndex });
                _hierarchyStateCache[id] = (currentParentId, currentIndex,PavXContexts.Id(go));
            }
        }
    }

    foreach (var item in created)
        if (item) PavXComponentManager.SyncAllComponents(item, null, false, true);
}

private static void SendSpawn(GameObject go)
{
    Transform t = go.transform;
    string path = PrefabKey(go);

    PavXNetworkCore.SendMessage(new ObjectSpawnMessage
    {
        Context = PavXContexts.Id(go),
        GlobalId = GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick),
        AssetPath = path,
        ParentId = t.parent ? GlobalIdManager.GetId(t.parent.gameObject, PavXNetworkCore.LocalUser.Nick) : string.Empty,
        SiblingIndex = t.GetSiblingIndex(),
        OwnerNick = PavXNetworkCore.LocalUser.Nick,
        PX = t.position.x, PY = t.position.y, PZ = t.position.z,
        RX = t.rotation.x, RY = t.rotation.y, RZ = t.rotation.z, RW = t.rotation.w
    });
    
    SyncObjectState(go);
    PavXComponentManager.SyncAllComponents(go, null, true);
}

    public static void SyncObjectState(GameObject obj)
    {
        SyncTransform(obj);
        SyncState(obj);
    }

    internal static void SyncTransform(GameObject obj)
    {
        string objId = GlobalIdManager.GetId(obj, PavXNetworkCore.LocalUser.Nick);
        Transform t = obj.transform;

        PavXNetworkCore.SendMessage(new TransformMessage
        {
            Id = objId,
            PX = t.position.x, PY = t.position.y, PZ = t.position.z,
            RX = t.rotation.x, RY = t.rotation.y, RZ = t.rotation.z, RW = t.rotation.w,
            SX = t.localScale.x, SY = t.localScale.y, SZ = t.localScale.z
        });

    }

    internal static void SyncState(GameObject obj)
    {
        string objId = GlobalIdManager.GetId(obj, PavXNetworkCore.LocalUser.Nick);
        PavXNetworkCore.SendMessage(new ObjectStateMessage
        {
            Id = objId,
            Name = obj.name,
            Tag = PavXGuard.OutgoingTag(objId,obj.tag),
            Layer = obj.layer,
            IsActive = obj.activeSelf,
            StaticFlags = (int)GameObjectUtility.GetStaticEditorFlags(obj)
        });
    }
    
    
    public static void RegisterObject(string globalId, GameObject go, string parentId, int index)
    {
        if (string.IsNullOrEmpty(globalId) || go == null) return;

        _knownHierarchyIds.Add(globalId);
        _hierarchyStateCache[globalId] = (parentId ?? "", index,PavXContexts.Id(go));
        PavXSession.Remember(go);
        reverse[go.GetEntityId()]=globalId;
    }
    
    internal static void Detach(string context,bool keepLocks=false)
    {
        foreach(var pair in new List<KeyValuePair<EntityId,string>>(reverse))
        {
            if(!_hierarchyStateCache.TryGetValue(pair.Value,out var state) || state.context!=context)continue;
            dirty.Remove(pair.Key);
            _knownHierarchyIds.Remove(pair.Value);
            _hierarchyStateCache.Remove(pair.Value);
            reverse.Remove(pair.Key);
            GlobalIdManager.ClearCache(pair.Key);
            PavXSession.Detach(pair.Key,pair.Value,keepLocks);
        }
    }

    public static void RemoveObject(string globalId)
    {
        GameObject obj = GlobalIdManager.GetObject(globalId);
        if (obj != null)
        {
            foreach(var t in obj.GetComponentsInChildren<Transform>(true))
            {
                EntityId instId=t.gameObject.GetEntityId();
                if(!reverse.TryGetValue(instId,out var id))continue;
                _knownHierarchyIds.Remove(id);_hierarchyStateCache.Remove(id);
                reverse.Remove(instId);GlobalIdManager.ClearCache(instId);
            }
            Object.DestroyImmediate(obj);
            
        }
    }
    
    public static void Clear()
    {
        _knownHierarchyIds.Clear();
        _hierarchyStateCache.Clear();
        EditorApplication.delayCall -= CheckHierarchyChanges;
        dirty.Clear();reverse.Clear();queued=false;
    }
}
#endif
