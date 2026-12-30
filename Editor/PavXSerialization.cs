#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Kind = UnityEditor.SerializedPropertyType;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXSerialization
{
    [Serializable] sealed class Payload<T> { public T data; }

    internal static string Pack<T>(T value) => JsonUtility.ToJson(new Payload<T> { data = value });
    static T Unpack<T>(string value) => JsonUtility.FromJson<Payload<T>>(value).data;

    internal static int SlotOf(Component comp) =>
        Array.IndexOf(comp.gameObject.GetComponents(comp.GetType()), comp);

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly Dictionary<Kind, (Func<SerializedProperty,string> read, Action<SerializedProperty,string> write)> codecs = new();

    static void Register(Kind kind, Func<SerializedProperty,string> read, Action<SerializedProperty,string> write)
        => codecs.Add(kind, (read, write));

    static void Packed<T>(Kind kind, Func<SerializedProperty,T> read, Action<SerializedProperty,T> write)
        => Register(kind, p => Pack(read(p)), (p,v) => write(p, Unpack<T>(v)));

    static PavXSerialization()
    {
        Register(Kind.RenderingLayerMask, p => p.uintValue.ToString(Inv), (p,v) => p.uintValue = uint.Parse(v,Inv));
        Register(Kind.Integer, p => p.longValue.ToString(Inv), (p,v) => p.longValue = long.Parse(v,Inv));
        foreach (var kind in new[] {Kind.Character, Kind.Enum, Kind.LayerMask})
            Register(kind, p => p.intValue.ToString(Inv), (p,v) => p.intValue = int.Parse(v,Inv));
        Register(Kind.ArraySize, p => p.intValue.ToString(Inv), (p,v) =>
        {
            int size = int.Parse(v,Inv);
            if (size >= 0 && size <= 100000) p.intValue = size;
        });
        Register(Kind.Float, p => p.doubleValue.ToString("R",Inv), (p,v) =>
        {
            double number = double.Parse(v,Inv);
            if (double.IsNaN(number) || double.IsInfinity(number)) throw new FormatException("Invalid number");
            p.doubleValue = number;
        });
        Register(Kind.Boolean, p => p.boolValue ? "1" : "0", (p,v) => p.boolValue = v == "1");
        Register(Kind.String, p => p.stringValue ?? "", (p,v) => p.stringValue = v);
        Register(Kind.Hash128, p => p.hash128Value.ToString(), (p,v) => p.hash128Value = Hash128.Parse(v));
        Register(Kind.ObjectReference, ReadReference, ApplyReference);
        Packed<Color>(Kind.Color, p => p.colorValue, (p,v) => p.colorValue = v);
        Packed<AnimationCurve>(Kind.AnimationCurve, p => p.animationCurveValue, (p,v) => p.animationCurveValue = v);
        Packed<Gradient>(Kind.Gradient, p => p.gradientValue, (p,v) => p.gradientValue = v);
        Packed<Vector2>(Kind.Vector2, p => p.vector2Value, (p,v) => p.vector2Value = v);
        Packed<Vector3>(Kind.Vector3, p => p.vector3Value, (p,v) => p.vector3Value = v);
        Packed<Vector4>(Kind.Vector4, p => p.vector4Value, (p,v) => p.vector4Value = v);
        Packed<Quaternion>(Kind.Quaternion, p => p.quaternionValue, (p,v) => p.quaternionValue = v);
        Packed<Rect>(Kind.Rect, p => p.rectValue, (p,v) => p.rectValue = v);
        Packed<Bounds>(Kind.Bounds, p => p.boundsValue, (p,v) => p.boundsValue = v);
        Packed<Vector2Int>(Kind.Vector2Int, p => p.vector2IntValue, (p,v) => p.vector2IntValue = v);
        Packed<Vector3Int>(Kind.Vector3Int, p => p.vector3IntValue, (p,v) => p.vector3IntValue = v);
        Packed<RectInt>(Kind.RectInt, p => p.rectIntValue, (p,v) => p.rectIntValue = v);
        Packed<BoundsInt>(Kind.BoundsInt, p => p.boundsIntValue, (p,v) => p.boundsIntValue = v);
    }

    internal static string Read(SerializedProperty p)
    {
        if (p == null) return null;
        if (PavXFieldTree.Group(p))
        {
            try { return PavXFieldTree.Pack(p); }
            catch (System.Exception e)
            {
                PavXLogManager.Log($"[FIELD] Skipped {p.propertyPath}. {e.Message}", NetLogType.Warning);
                return null;
            }
        }
        return codecs.TryGetValue(p.propertyType, out var codec) ? codec.read(p) : null;
    }

    internal static void Apply(SerializedProperty p, string value)
    {
        if (p == null || value == null) return;
        if (PavXFieldTree.Group(p)) PavXFieldTree.Apply(p,value);
        else if (codecs.TryGetValue(p.propertyType, out var codec)) codec.write(p,value);
    }

    static string ReadReference(SerializedProperty p)
    {
        var obj = p.objectReferenceValue;
        if (!obj) return p.objectReferenceEntityIdValue == default ? "" : null;
        if (EditorUtility.IsPersistent(obj)) return GlobalObjectId.GetGlobalObjectIdSlow(obj).ToString();
        if (obj is GameObject go && go.scene.IsValid()) return "go:" + GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick);
        if (obj is Component c && c.gameObject.scene.IsValid())
            return "comp:" + GlobalIdManager.GetId(c.gameObject, PavXNetworkCore.LocalUser.Nick) + "|" + SlotOf(c) + "|" + c.GetType().AssemblyQualifiedName;
        return null;
    }

    static void ApplyReference(SerializedProperty prop, string value)
    {
        if (value.Length == 0) { prop.objectReferenceValue = null; return; }
        UnityEngine.Object target = null;
        if (value.StartsWith("go:")) target = GlobalIdManager.GetObject(value.Substring(3));
        else if (value.StartsWith("comp:"))
        {
            var parts = value.Substring(5).Split('|');
            if (parts.Length != 3) return;
            var go = GlobalIdManager.GetObject(parts[0]);
            var type = parts[2]==typeof(Transform).AssemblyQualifiedName ? typeof(Transform) : parts[2]==typeof(RectTransform).AssemblyQualifiedName ? typeof(RectTransform) : PavXGuard.Resolve(parts[2]);
            if (!go || type == null || !typeof(Component).IsAssignableFrom(type)) return;
            var list = go.GetComponents(type);
            if (int.TryParse(parts[1], out int slot) && slot >= 0 && slot < list.Length) target = list[slot];
        }
        else if (GlobalObjectId.TryParse(value, out var id))
            target = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
        if (target && !(target is MonoScript) && (!(target is GameObject obj) || EditorUtility.IsPersistent(obj) || PavXContexts.Contains(obj)))
            prop.objectReferenceValue = target;
        else Debug.LogWarning("[PavX] Unresolved reference " + prop.propertyPath + " " + value);
    }
}
#endif
