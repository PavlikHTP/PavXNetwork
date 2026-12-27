#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.Globalization;
using System;

public static class PavXPropertyMapper
{
    [Serializable]
    private class Payload<T> { public T data; }

    public static string Pack<T>(T value) => JsonUtility.ToJson(new Payload<T> { data = value });
    private static T Unpack<T>(string value) => JsonUtility.FromJson<Payload<T>>(value).data;

    // Unity 2021 exposes the gradient accessor only as a nonpublic property.
    private static readonly System.Reflection.PropertyInfo GradientField =
        typeof(SerializedProperty).GetProperty("gradientValue",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
    public static string ReadGradient(SerializedProperty property) =>
        GradientField == null ? null : Pack((Gradient)GradientField.GetValue(property));

    public static void Apply(SerializedProperty prop, string value)
    {
        if (prop == null || value == null) return;
        var inv = CultureInfo.InvariantCulture;
        switch (prop.propertyType)
        {
            case SerializedPropertyType.Integer: prop.longValue = long.Parse(value, inv); break;
            case SerializedPropertyType.Character:
            case SerializedPropertyType.Enum:
            case SerializedPropertyType.LayerMask: prop.intValue = int.Parse(value, inv); break;
            case SerializedPropertyType.ArraySize:
                int size = int.Parse(value, inv);
                if (size >= 0 && size <= 100000) prop.intValue = size;
                break;
            case SerializedPropertyType.String: prop.stringValue = value; break;
            case SerializedPropertyType.Boolean: prop.boolValue = value == "1"; break;
            case SerializedPropertyType.Float:
                double number=double.Parse(value,inv);
                if(double.IsNaN(number)||double.IsInfinity(number))throw new FormatException("Invalid number");
                prop.doubleValue=number;
                break;
            case SerializedPropertyType.Hash128: prop.hash128Value = Hash128.Parse(value); break;
            case SerializedPropertyType.ObjectReference:
                if (value.Length == 0) { prop.objectReferenceValue = null; break; }
                UnityEngine.Object target = null;
                if (value.StartsWith("go:")) target = GlobalIdManager.GetObject(value.Substring(3));
                else if (value.StartsWith("comp:"))
                {
                    var parts = value.Substring(5).Split('|');
                    if (parts.Length != 3) break;
                    var go = GlobalIdManager.GetObject(parts[0]);
                    var type = parts[2]==typeof(Transform).AssemblyQualifiedName ? typeof(Transform) : PavXGuard.Resolve(parts[2]);
                    if (!go || type == null || !typeof(Component).IsAssignableFrom(type)) break;
                    var list = go.GetComponents(type);
                    if (int.TryParse(parts[1], out int slot) && slot >= 0 && slot < list.Length) target = list[slot];
                }
                else if (GlobalObjectId.TryParse(value, out var id))
                    target = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
                if (target && !(target is MonoScript) && (!(target is GameObject obj) || EditorUtility.IsPersistent(obj) || obj.scene==PavXRecovery.Live))
                    prop.objectReferenceValue = target;
                else Debug.LogWarning("[PavX] Unresolved reference " + prop.propertyPath + " " + value);
                break;
            case SerializedPropertyType.Color: prop.colorValue = Unpack<Color>(value); break;
            case SerializedPropertyType.AnimationCurve: prop.animationCurveValue = Unpack<AnimationCurve>(value); break;
            case SerializedPropertyType.Gradient: GradientField?.SetValue(prop, Unpack<Gradient>(value)); break;
            case SerializedPropertyType.Vector2: prop.vector2Value = Unpack<Vector2>(value); break;
            case SerializedPropertyType.Vector3: prop.vector3Value = Unpack<Vector3>(value); break;
            case SerializedPropertyType.Vector4: prop.vector4Value = Unpack<Vector4>(value); break;
            case SerializedPropertyType.Quaternion: prop.quaternionValue = Unpack<Quaternion>(value); break;
            case SerializedPropertyType.Rect: prop.rectValue = Unpack<Rect>(value); break;
            case SerializedPropertyType.Bounds: prop.boundsValue = Unpack<Bounds>(value); break;
            case SerializedPropertyType.Vector2Int: prop.vector2IntValue = Unpack<Vector2Int>(value); break;
            case SerializedPropertyType.Vector3Int: prop.vector3IntValue = Unpack<Vector3Int>(value); break;
            case SerializedPropertyType.RectInt: prop.rectIntValue = Unpack<RectInt>(value); break;
            case SerializedPropertyType.BoundsInt: prop.boundsIntValue = Unpack<BoundsInt>(value); break;
        }
    }
}
#endif
