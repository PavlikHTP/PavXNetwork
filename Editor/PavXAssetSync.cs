#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXAssetSync
{
    internal enum Mode { Native, Source, Terrain }
    internal sealed class Handler
    {
        internal readonly string Name;
        internal readonly Mode Strategy;
        internal readonly PavXAssetFields Fields;
        internal readonly string[] Extensions;
        readonly Func<Object,bool> accepts;

        internal Handler(string name, string extensions, Func<Object,bool> accepts = null,
            PavXAssetFields fields = null, Mode strategy = Mode.Native)
        {
            Name = name;
            Extensions = extensions.Split(' ');
            this.accepts = accepts;
            Fields = fields;
            Strategy = strategy;
        }

        internal bool Matches(Object asset) => accepts == null || (asset && accepts(asset));
        internal string Description => Strategy switch {
            Mode.Source => Name + " · Save in source editor",
            Mode.Terrain => Name + " · Terrain tiles",
            _ => Name + (Fields == null ? " · Auto-save" : " · Auto-save / shared fields")
        };
    }

    // Most native formats need only Unity's own serialization, including all subassets.
    // Order matters for .asset. Package-owned types take priority over user scripts.
    static readonly PavXAssetFields serialized = new PavXAssetFields();
    static readonly Handler[] handlers = {
        new("Material", ".mat", o => o is Material, new PavXMaterialFields()),
        new("Physics Material", ".physicmaterial .physicsmaterial", o => o is PhysicsMaterial, serialized),
        new("Physics Material 2D", ".physicsmaterial2d", o => o.GetType().FullName == "UnityEngine.PhysicsMaterial2D", serialized),
        new("Lighting Settings", ".lighting", o => o is LightingSettings, serialized),
        new("Animation Clip", ".anim", o => o is AnimationClip),
        new("Animator Controller", ".controller", o => o is AnimatorController),
        new("Animator Override Controller", ".overridecontroller", o => o is AnimatorOverrideController),
        new("Audio Mixer", ".mixer", o => o is UnityEngine.Audio.AudioMixer),
        new("Timeline", ".playable .asset", o => o.GetType().FullName == "UnityEngine.Timeline.TimelineAsset"),
        new("Terrain", ".asset", o => o is TerrainData, strategy: Mode.Terrain),
        new("Volume Profile", ".asset", o => o.GetType().FullName == "UnityEngine.Rendering.VolumeProfile"),
        new("Render Pipeline", ".asset", o => o is RenderPipelineAsset),
        new("ScriptableObject", ".asset", o => PavXGuard.AllowScripts && o is ScriptableObject &&
            o is not EditorWindow && o is not Editor, serialized),
        new("Input Actions", ".inputactions", strategy: Mode.Source),
        new("Shader Graph", ".shadergraph .shadersubgraph", strategy: Mode.Source),
        new("Visual Effect Graph", ".vfx .vfxoperator .vfxblock", strategy: Mode.Source)
    };
    static readonly ILookup<string,Handler> byExtension = handlers.SelectMany(h =>
        h.Extensions.Select(ext => (ext,h))).ToLookup(x => x.ext, x => x.h, StringComparer.OrdinalIgnoreCase);

    internal static bool Supports(string path) => byExtension.Contains(Path.GetExtension(path));

    internal static bool Source(string path) =>
        byExtension[Path.GetExtension(path)].FirstOrDefault()?.Strategy == Mode.Source;

    internal static bool HasDirtyObjects(string path, bool acceptingRevision)
    {
        if (!AssetDatabase.IsMainAssetAtPathLoaded(path)) return false;
        // An imported shader can stay dirty after reimport. The graph source
        // is the revision under review, never the generated shader object.
        if (acceptingRevision && Source(path) && path.EndsWith(".shadergraph",StringComparison.OrdinalIgnoreCase))
            return false;
        return AssetDatabase.LoadAllAssetsAtPath(path).Any(x => x && EditorUtility.IsDirty(x));
    }

    internal static Handler Resolve(string path)
    {
        var ext = Path.GetExtension(path);
        if (!byExtension.Contains(ext) || !PavXTeam.Enabled || !PavXAssets.Safe(path) ||
            PavXTeam.Generated(path) || !File.Exists(path)) return null;
        var options = byExtension[ext];
        if (options.First().Strategy == Mode.Source) return options.First();
        var main = AssetDatabase.LoadMainAssetAtPath(path);
        return options.FirstOrDefault(h => h.Matches(main));
    }
}

// Source editors may reimport the file without emitting ChangeAssetObjectProperties.
internal sealed class PavXAssetImports : AssetPostprocessor
{
    static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] previous)
    {
        if (!PavXTeam.Enabled || !PavXNetworkCore.Ready) return;
        foreach (string path in imported)
            if (path.StartsWith("Assets/") && PavXAssetSync.Supports(path)) PavXAssets.Reimported(path);
    }
}
#endif
