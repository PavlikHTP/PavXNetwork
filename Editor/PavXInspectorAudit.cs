using System;
using LiteNetLib.Utils;
using UnityEditor;
using UnityEngine;

public static class PavXInspectorAudit
{
    [MenuItem("PavX/Audit Selected Inspector")]
    static void Audit()
    {
        var root = Selection.activeGameObject;
        if (!root || !root.scene.IsValid() || !PavXNetworkCore.Ready)
        {
            Debug.LogWarning("[PavX] Select a scene object in a running session.");
            return;
        }
        int ok = 0, skipped = 0, failed = 0;
        var processor = new NetPacketProcessor(96000);
        ComponentUpdateMessage received = null;
        processor.SubscribeNetSerializable<ComponentUpdateMessage>(m => received = m);
        var writer = new NetDataWriter();
        foreach (var comp in root.GetComponentsInChildren<Component>(true))
        {
            if (!comp || comp is Transform || comp is PavXIdentity) continue;
            using (var source = new SerializedObject(comp))
            using (var scratch = new SerializedObject(comp))
            {
                var p = source.GetIterator();
                bool enter = true;
                var seen = new System.Collections.Generic.HashSet<long>();
                while (p.NextVisible(enter))
                {
                    enter = !PavXFieldTree.Group(p) && PavXFieldTree.Descend(p, seen);
                    if (p.propertyPath == "m_Script" || (p.propertyType == SerializedPropertyType.Generic && !PavXFieldTree.Group(p))) continue;
                    string label = comp.name + "/" + comp.GetType().Name + "." + p.propertyPath;
                    try
                    {
                        if (p.propertyType == SerializedPropertyType.ObjectReference &&
                            p.objectReferenceValue && !EditorUtility.IsPersistent(p.objectReferenceValue))
                        {
                            var go = p.objectReferenceValue as GameObject;
                            if (p.objectReferenceValue is Component c) go = c.gameObject;
                            if (!go || !GlobalIdManager.IsRegistered(go))
                            {
                                skipped++;
                                Debug.LogWarning("[PavX] Unregistered reference " + label);
                                continue;
                            }
                        }
                        var value = PavXComponentManager.GetValueAsString(p);
                        if (value == null)
                        {
                            skipped++;
                            Debug.LogWarning("[PavX] Unsupported " + label + " " + p.propertyType);
                            continue;
                        }
                        writer.Reset();
                        received = null;
                        var message = new ComponentUpdateMessage {
                            ObjectId = "audit", PropertyPath = p.propertyPath,
                            ComponentType = comp.GetType().AssemblyQualifiedName, Value = value
                        };
                        processor.WriteNetSerializable(writer,ref message);
                        processor.ReadAllPackets(new NetDataReader(writer.CopyData()));
                        scratch.Update();
                        var q = scratch.FindProperty(received.PropertyPath);
                        if (received.Value != value) throw new Exception("wire mismatch");
                        PavXPropertyMapper.Apply(q, received.Value);
                        if (!SerializedProperty.DataEquals(p, q)) throw new Exception("value mismatch");
                        ok++;
                    }
                    catch (Exception ex) { failed++; Debug.LogError("[PavX] " + label + " " + ex.Message); }
                    // Never commit the scratch SerializedObject to the scene.
                }
            }
        }
        Debug.Log($"[PavX] Inspector codec audit: {ok} matched, {skipped} skipped, {failed} failed. Transform excluded.");
    }
}
