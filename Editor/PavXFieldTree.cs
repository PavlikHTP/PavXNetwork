using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Kind = UnityEditor.SerializedPropertyType;

internal static class PavXFieldTree
{
    internal const string Prefix = "pavx-tree/1:";
    const int MaxNodes = 4096;
    const int MaxBytes = 96000;

    [Serializable]
    sealed class Tree { public List<Node> nodes = new(); }
    [Serializable]
    sealed class Node
    {
        public string path, value, binding;
        public Kind kind;
    }

    internal static bool Group(SerializedProperty p) => p != null &&
        p.serializedObject.targetObject is MonoBehaviour &&
        (p.propertyType == Kind.Generic || p.propertyType == Kind.ManagedReference);

    internal static bool Descend(SerializedProperty p, HashSet<long> references) =>
        p.depth < 32 && (p.propertyType == Kind.Generic ||
            (p.propertyType == Kind.ManagedReference && p.managedReferenceId >= 0 && references.Add(p.managedReferenceId)));

    // Only scalar arguments of the same installed listener may change.
    static string Binding(SerializedProperty p)
    {
        const string part = ".m_PersistentCalls.m_Calls.Array.data[";
        var path = p.propertyPath;
        int pos = path.IndexOf(part, StringComparison.Ordinal);
        if (pos < 0) return null;
        int close = path.IndexOf(']', pos + part.Length);
        if (close < 0) return null;
        int mode = path.Substring(close + 1) switch {
            ".m_Arguments.m_IntArgument" => 3,
            ".m_Arguments.m_FloatArgument" => 4,
            ".m_Arguments.m_StringArgument" => 5,
            ".m_Arguments.m_BoolArgument" => 6,
            _ => -1
        };
        if (mode < 0) return null;
        var call = p.serializedObject.FindProperty(path.Substring(0, close + 1));
        if (call?.FindPropertyRelative("m_Mode")?.intValue != mode) return null;
        var target = call.FindPropertyRelative("m_Target");
        string method = call.FindPropertyRelative("m_MethodName")?.stringValue;
        if (target == null || !target.objectReferenceValue || string.IsNullOrEmpty(method)) return null;
        string id = PavXComponentManager.GetValueAsString(target);
        return string.IsNullOrEmpty(id) ? null : id + "|" + method;
    }

    static void CheckKeys(SerializedProperty p)
    {
        if (p.propertyType != Kind.Generic || !p.isArray) return;
        var ignored = p.GetDictionaryIgnoredEntries();
        if (ignored.duplicateEntryIndices?.Length > 0 || ignored.nullKeyEntryIndices?.Length > 0)
            throw new InvalidOperationException("Resolve duplicate or empty dictionary keys before syncing.");
    }

    internal static string Pack(SerializedProperty root)
    {
        var tree = new Tree();
        var seen = new HashSet<long>();
        using var field = root.Copy();
        int remaining = MaxBytes, count = 0;
        bool enter;
        do
        {
            if (++count > MaxNodes || field.depth >= 32)
                throw new InvalidOperationException("Field exceeds the nested sync limit.");
            enter = Descend(field, seen);
            CheckKeys(field);
            if (field.propertyType == Kind.Generic) continue;
            var binding = Binding(field);
            if (!PavXGuard.Field(field) && binding == null) continue;
            string value = field.propertyType == Kind.ManagedReference ? field.managedReferenceFullTypename :
                PavXComponentManager.GetValueAsString(field);
            if (value == null) continue;
            string path = field.propertyPath.Substring(root.propertyPath.Length);
            remaining -= path.Length + value.Length;
            if (remaining < 0) throw new InvalidOperationException("Field exceeds 96 KB.");
            tree.nodes.Add(new Node {path=path, kind=field.propertyType, value=value, binding=binding});
        } while (field.NextVisible(enter) && field.depth > root.depth);
        if (tree.nodes.Count == 0) return null;
        var text = Prefix + JsonUtility.ToJson(tree);
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes) throw new InvalidOperationException("Field exceeds 96 KB.");
        return text;
    }

    static List<Node> Parse(string text)
    {
        if (text == null || !text.StartsWith(Prefix, StringComparison.Ordinal) || Encoding.UTF8.GetByteCount(text) > MaxBytes)
            throw new FormatException("Invalid nested field.");
        var nodes = JsonUtility.FromJson<Tree>(text.Substring(Prefix.Length))?.nodes;
        if (nodes == null || nodes.Count > MaxNodes) throw new FormatException("Invalid field count.");
        return nodes;
    }

    internal static IEnumerable<string> Dependencies(string text)
    {
        foreach (var node in Parse(text))
            if (node?.kind == Kind.ObjectReference && node.value != null &&
                GlobalObjectId.TryParse(node.value, out var id))
                yield return AssetDatabase.GUIDToAssetPath(id.assetGUID.ToString());
    }

    internal static void Apply(SerializedProperty root, string text)
    {
        var so = root.serializedObject;
        string prefix = root.propertyPath;
        int remaining = 100000;
        var keys = new HashSet<string>();
        foreach (var node in Parse(text))
        {
            if (node?.path == null || node.value == null || node.path.Length + prefix.Length > 1024 ||
                (node.path.Length > 0 && !node.path.StartsWith(".", StringComparison.Ordinal)) || !keys.Add(node.path))
                throw new FormatException("Invalid nested path.");
            var field = so.FindProperty(prefix + node.path);
            if (field == null || field.propertyType != node.kind || field.propertyPath != prefix + node.path)
                throw new InvalidOperationException("Serialized field layouts differ.");
            if (!PavXGuard.Field(field))
            {
                if (field.editable && !string.IsNullOrEmpty(node.binding) && node.binding == Binding(field))
                    PavXPropertyMapper.Apply(field, node.value);
                continue;
            }
            if (node.kind == Kind.ManagedReference)
            {
                if (node.value != field.managedReferenceFullTypename)
                    throw new InvalidOperationException("Managed reference types differ.");
                continue;
            }
            if (node.kind == Kind.Generic) throw new FormatException("Unexpected nested group.");
            if (node.kind == Kind.ArraySize && (!int.TryParse(node.value, out int size) || size < 0 || (remaining -= size) < 0))
                throw new FormatException("Invalid collection size.");
            PavXPropertyMapper.Apply(field, node.value);
        }
        CheckKeys(so.FindProperty(prefix));
    }
}
