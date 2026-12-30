#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Kind = UnityEditor.SerializedPropertyType;
using Object = UnityEngine.Object;

internal class PavXAssetFields
{
    internal sealed class Snapshot
    {
        internal readonly Dictionary<string,string> Values = new();
        internal string Layout;
        internal void Add(string key, string value)
        {
            if (value == null || value.Length >= 2000 || Values.Count >= 4096)
                throw new InvalidDataException("Use file sync for large fields or assets.");
            Values.Add(key,value);
        }
    }

    // Only existing values can be patched. The layout also covers the parts that
    // must stay fixed during editing, such as object references and array lengths.
    internal Snapshot Capture(Object asset)
    {
        var result = new Snapshot();
        var layout = new StringBuilder();
        layout.Append(GlobalObjectId.GetGlobalObjectIdSlow(asset)).Append('|').Append(asset.GetType().AssemblyQualifiedName);
        Collect(asset,result,layout);
        result.Layout = PavXAssets.Digest(Encoding.UTF8.GetBytes(layout.ToString()));
        return result;
    }

    static bool Leaf(SerializedProperty p) => PavXGuard.Field(p) && p.propertyType != Kind.ArraySize &&
        p.propertyType != Kind.ObjectReference && p.propertyType != Kind.ManagedReference &&
        p.propertyType != Kind.Generic && !p.propertyPath.StartsWith("m_Name") &&
        !p.propertyPath.EndsWith(".first") && !p.propertyPath.Contains(".first.");

    protected virtual void Collect(Object asset, Snapshot result, StringBuilder layout)
    {
        using var data = new SerializedObject(asset);
        using var p = data.GetIterator();
        var seen = new HashSet<long>();
        bool enter = true;
        int nodes = 0;
        while (p.NextVisible(enter))
        {
            if (++nodes > 8192 || p.depth >= 32 || p.propertyPath.Length > 1024) throw new InvalidDataException("Asset structure is too large for shared fields.");
            enter = PavXFieldTree.Descend(p,seen);
            layout.Append('|').Append(p.propertyPath).Append(':').Append((int)p.propertyType).Append(':').Append(p.type);
            if (p.propertyType == Kind.ManagedReference)
                layout.Append(':').Append(p.managedReferenceFullTypename).Append(':').Append(p.managedReferenceId);
            else if (p.propertyType == Kind.Generic)
            {
                if (p.isArray) layout.Append(':').Append(p.arraySize);
            }
            else if (Leaf(p))
            {
                var value = PavXSerialization.Read(p);
                if (value != null) result.Add(p.propertyPath,value);
            }
            else if (p.propertyPath != "m_Script" && !p.propertyPath.Contains("m_PersistentCalls"))
            {
                var constant = PavXSerialization.Read(p);
                if (constant?.Length > 2000) throw new InvalidDataException("Use file sync for long keys.");
                layout.Append(':').Append(constant?.Length).Append(':').Append(constant);
            }
        }
    }

    internal virtual string Apply(Object asset, string key, string value)
    {
        using var data = new SerializedObject(asset);
        using var prop = data.FindProperty(key);
        if (!Leaf(prop)) return null;
        PavXSerialization.Apply(prop,value);
        data.ApplyModifiedPropertiesWithoutUndo();
        data.Update();
        using var actual = data.FindProperty(key);
        return Leaf(actual) ? PavXSerialization.Read(actual) : null;
    }
}

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal sealed class PavXMaterialFields : PavXAssetFields
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    protected override void Collect(Object asset, Snapshot result, StringBuilder layout)
    {
        var mat = (Material)asset;
        if (!mat.shader) return;
        layout.Append('|').Append(GlobalObjectId.GetGlobalObjectIdSlow(mat.shader)).Append('|').Append(mat.shader.name);
        for (int i = 0; i < mat.shader.GetPropertyCount(); i++)
        {
            string key = mat.shader.GetPropertyName(i);
            var type = mat.shader.GetPropertyType(i);
            layout.Append('|').Append(key).Append(':').Append((int)type);
            switch (type)
            {
                case ShaderPropertyType.Range:
                case ShaderPropertyType.Float: result.Add("f"+key,mat.GetFloat(key).ToString("R",Inv)); break;
                case ShaderPropertyType.Int: result.Add("i"+key,mat.GetInteger(key).ToString(Inv)); break;
                case ShaderPropertyType.Color: result.Add("c"+key,JsonUtility.ToJson(mat.GetColor(key))); break;
                case ShaderPropertyType.Vector: result.Add("v"+key,JsonUtility.ToJson(mat.GetVector(key))); break;
                case ShaderPropertyType.Texture:
                    var texture = mat.GetTexture(key);
                    if (texture) layout.Append(':').Append(GlobalObjectId.GetGlobalObjectIdSlow(texture));
                    break;
            }
        }
    }

    internal override string Apply(Object asset, string field, string value)
    {
        var mat = (Material)asset;
        string key = field.Substring(1);
        if (!mat.HasProperty(key)) return null;
        string actual;
        switch (field[0])
        {
            case 'i':
                if (!int.TryParse(value,NumberStyles.Integer,Inv,out int i)) return null;
                mat.SetInteger(key,i);
                actual = mat.GetInteger(key).ToString(Inv);
                break;
            case 'f':
                if (!float.TryParse(value,NumberStyles.Float,Inv,out float f) || !PavXGuard.Finite(f)) return null;
                mat.SetFloat(key,f);
                actual = mat.GetFloat(key).ToString("R",Inv);
                break;
            case 'c':
                var c = JsonUtility.FromJson<Color>(value);
                if (!PavXGuard.Finite(c.r,c.g,c.b,c.a)) return null;
                mat.SetColor(key,c);
                actual = JsonUtility.ToJson(mat.GetColor(key));
                break;
            case 'v':
                var v = JsonUtility.FromJson<Vector4>(value);
                if (!PavXGuard.Finite(v.x,v.y,v.z,v.w)) return null;
                mat.SetVector(key,v);
                actual = JsonUtility.ToJson(mat.GetVector(key));
                break;
            default: return null;
        }
        EditorUtility.SetDirty(mat);
        return actual;
    }
}
#endif
