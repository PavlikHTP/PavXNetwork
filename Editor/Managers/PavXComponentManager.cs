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
                ComponentType = comp.GetType().AssemblyQualifiedName, Slot = PavXSerialization.SlotOf(comp),
                PropertyPath = field.propertyPath,
                Value = value
            });
        }
    }

    foreach (var obj in objectsToSync) PavXHierarchyManager.SyncTransform(obj);
    foreach (var obj in statesToSync) PavXHierarchyManager.SyncState(obj);
}

    public static void SyncAllComponents(GameObject go, LiteNetLib.NetPeer targetPeer = null, bool structureOnly = false, bool valuesOnly = false, HashSet<EntityId> existing = null)
{
    string objId = GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick);
    foreach (Component comp in go.GetComponents<Component>())
    {
        if (comp == null || comp is Transform || comp is PavXIdentity || existing?.Contains(comp.GetEntityId())==true) continue;
        var add = new ComponentActionMessage
            {
                ObjectId = objId, ComponentType = comp.GetType().AssemblyQualifiedName,
                Slot = PavXSerialization.SlotOf(comp), Action = ComponentActionMessage.ComponentAction.Add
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
            ComponentType = comp.GetType().AssemblyQualifiedName, Slot = PavXSerialization.SlotOf(comp),
            Action = ComponentActionMessage.ComponentAction.Add
        });
    }
    public static string GetValueAsString(SerializedProperty p) => PavXSerialization.Read(p);
}
#endif
