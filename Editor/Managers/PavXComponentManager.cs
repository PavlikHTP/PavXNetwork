#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using LiteNetLib;
using System.Collections.Generic;

public static class PavXComponentManager
{
    public static UndoPropertyModification[] OnUndoRedoPerformed(UndoPropertyModification[] modifications)
{
    if (!PavXNetworkCore.Ready || 
        PavXNetworkCore.IsInternalHierarchyChange || PavXNetworkCore.IsApplyingRemoteChange) 
        return modifications;

    PavXUndo.Record(modifications);
    SendChanges(modifications);
    return modifications;
}

internal static void SendChanges(UndoPropertyModification[] modifications)
{
    HashSet<GameObject> objectsToSync = new HashSet<GameObject>();
    HashSet<GameObject> statesToSync = new HashSet<GameObject>();

    var sent = new HashSet<(EntityId,string)>();
    foreach (UndoPropertyModification mod in modifications)
    {
        Object target = mod.currentValue.target;
        if (target == null) continue;

        if (target is GameObject go)
        {
            if (!PavXContexts.Contains(go) || go.name.StartsWith(PavXTags.RemoteCameraPrefix)) continue;
            statesToSync.Add(go);
        }
        else if (target is Transform t)
        {
            if(PavXContexts.Contains(t.gameObject)) objectsToSync.Add(t.gameObject);
        }
        else if (target is Component comp && !(comp is PavXIdentity))
        {
            if (!PavXContexts.Contains(comp.gameObject)) continue;
            if (comp is MonoBehaviour && !PavXGuard.AllowScripts) continue;
            using var so = new SerializedObject(comp);
            string path = mod.currentValue.propertyPath;
            if (string.IsNullOrEmpty(path)) continue;
            int dot = path.IndexOf('.');
            var root = dot > 0 && comp is MonoBehaviour ? so.FindProperty(path.Substring(0,dot)) : null;
            var field = PavXFieldTree.Group(root) ? root : so.FindProperty(path);
            if (field == null || !sent.Add((comp.GetEntityId(),field.propertyPath))) continue;
            if (!PavXGuard.Field(field)) continue;
            var value = GetValueAsString(field);
            if (value == null) continue;
            PavXNetworkCore.SendMessage(new ComponentUpdateMessage {
                ObjectId = GlobalIdManager.GetId(comp.gameObject, PavXNetworkCore.LocalUser.Nick),
                ComponentType = comp.GetType().AssemblyQualifiedName, Slot = SlotOf(comp),
                PropertyPath = field.propertyPath,
                Value = value
            });
        }
    }

    foreach (var obj in objectsToSync) PavXHierarchyManager.SyncTransform(obj);
    foreach (var obj in statesToSync) PavXHierarchyManager.SyncState(obj);
}

private static int SlotOf(Component comp) =>
        System.Array.IndexOf(comp.gameObject.GetComponents(comp.GetType()), comp);

    public static void SyncAllComponents(GameObject go, LiteNetLib.NetPeer targetPeer = null, bool structureOnly = false, bool valuesOnly = false, HashSet<EntityId> existing = null)
{
    string objId = GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick);
    foreach (Component comp in go.GetComponents<Component>())
    {
        if (comp == null || comp is Transform || comp is PavXIdentity || existing?.Contains(comp.GetEntityId())==true) continue;
        var add = new ComponentActionMessage
            {
                ObjectId = objId, ComponentType = comp.GetType().AssemblyQualifiedName,
                Slot = SlotOf(comp), Action = ComponentActionMessage.ComponentAction.Add
            };
            if (!valuesOnly)
            {
                if (targetPeer != null) PavXNetworkCore.SendToPeer(targetPeer, add);
                else PavXNetworkCore.SendMessage(add);
            }
            if (structureOnly || (comp is MonoBehaviour && !PavXGuard.AllowScripts)) continue;

        using var so = new SerializedObject(comp);
        so.Update();
        void SendField(SerializedProperty field)
        {
            if (!PavXGuard.Field(field)) return;
            string value = GetValueAsString(field);
            if (value == null) return;
            var msg = new ComponentUpdateMessage {
                ObjectId = objId, ComponentType = add.ComponentType, Slot = add.Slot,
                PropertyPath = field.propertyPath, Value = value
            };
            if (targetPeer != null) PavXNetworkCore.SendToPeer(targetPeer, msg);
            else PavXNetworkCore.SendMessage(msg);
        }

        var materials = comp is Renderer ? so.FindProperty("m_Materials") : null;
        bool sendSlots = materials != null && materials.isArray;
        if (sendSlots)
        {
            SendField(so.FindProperty("m_Materials.Array.size"));
            for (int i = 0; i < materials.arraySize; i++)
                SendField(materials.GetArrayElementAtIndex(i));
        }

        SerializedProperty prop = so.GetIterator();
        bool enter = true;
        var seen = new HashSet<long>();
        while (prop.NextVisible(enter))
        {
            enter = !PavXFieldTree.Group(prop) && PavXFieldTree.Descend(prop, seen);
            if (sendSlots && prop.propertyPath.StartsWith("m_Materials.", System.StringComparison.Ordinal)) continue;
            SendField(prop);
        }
    }
}

    public static void OnComponentAdded(Component comp)
    {
        if (PavXNetworkCore.IsInternalHierarchyChange || PavXNetworkCore.IsApplyingRemoteChange || 
            comp == null || comp is PavXIdentity || comp is Transform || !PavXNetworkCore.Ready) return;
            
        GameObject go = comp.gameObject;
        if (go.name.StartsWith(PavXTags.RemoteCameraPrefix)) return;
        
        string id = GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick);
        PavXNetworkCore.SendMessage(new ComponentActionMessage {
            ObjectId = id,
            ComponentType = comp.GetType().AssemblyQualifiedName, Slot = SlotOf(comp),
            Action = ComponentActionMessage.ComponentAction.Add
        });
    }
    public static string GetValueAsString(SerializedProperty p)
    {
        if (PavXFieldTree.Group(p))
        {
            try { return PavXFieldTree.Pack(p); }
            catch (System.Exception e)
            {
                PavXLogManager.Log($"[FIELD] Skipped {p.propertyPath}. {e.Message}", NetLogType.Warning);
                return null;
            }
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        switch (p.propertyType)
        {
            case SerializedPropertyType.RenderingLayerMask: return p.uintValue.ToString(inv);
            case SerializedPropertyType.Integer: return p.longValue.ToString(inv);
            case SerializedPropertyType.ArraySize:
            case SerializedPropertyType.Character:
            case SerializedPropertyType.LayerMask:
            case SerializedPropertyType.Enum: return p.intValue.ToString(inv);
            case SerializedPropertyType.Float: return p.doubleValue.ToString("R", inv);
            case SerializedPropertyType.Boolean: return p.boolValue ? "1" : "0";
            case SerializedPropertyType.String: return p.stringValue ?? "";
            case SerializedPropertyType.Hash128: return p.hash128Value.ToString();
            case SerializedPropertyType.ObjectReference:
                var obj = p.objectReferenceValue;
                if (!obj) return p.objectReferenceEntityIdValue == default ? "" : null;
                if (EditorUtility.IsPersistent(obj)) return GlobalObjectId.GetGlobalObjectIdSlow(obj).ToString();
                if (obj is GameObject go && go.scene.IsValid()) return "go:" + GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick);
                if (obj is Component c && c.gameObject.scene.IsValid())
                    return "comp:" + GlobalIdManager.GetId(c.gameObject, PavXNetworkCore.LocalUser.Nick) + "|" + SlotOf(c) + "|" + c.GetType().AssemblyQualifiedName;
                return null;
            case SerializedPropertyType.Color: return PavXPropertyMapper.Pack(p.colorValue);
            case SerializedPropertyType.AnimationCurve: return PavXPropertyMapper.Pack(p.animationCurveValue);
            case SerializedPropertyType.Gradient: return PavXPropertyMapper.ReadGradient(p);
            case SerializedPropertyType.Vector2: return PavXPropertyMapper.Pack(p.vector2Value);
            case SerializedPropertyType.Vector3: return PavXPropertyMapper.Pack(p.vector3Value);
            case SerializedPropertyType.Vector4: return PavXPropertyMapper.Pack(p.vector4Value);
            case SerializedPropertyType.Quaternion: return PavXPropertyMapper.Pack(p.quaternionValue);
            case SerializedPropertyType.Rect: return PavXPropertyMapper.Pack(p.rectValue);
            case SerializedPropertyType.Bounds: return PavXPropertyMapper.Pack(p.boundsValue);
            case SerializedPropertyType.Vector2Int: return PavXPropertyMapper.Pack(p.vector2IntValue);
            case SerializedPropertyType.Vector3Int: return PavXPropertyMapper.Pack(p.vector3IntValue);
            case SerializedPropertyType.RectInt: return PavXPropertyMapper.Pack(p.rectIntValue);
            case SerializedPropertyType.BoundsInt: return PavXPropertyMapper.Pack(p.boundsIntValue);
            default: return null;
        }
    }
}
#endif
