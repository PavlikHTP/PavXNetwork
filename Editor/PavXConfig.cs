#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

[CreateAssetMenu(fileName = "PavXConfig", menuName = "PavX/Config")]
[Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
public partial class PavXConfig : ScriptableObject
{
    public bool AutoSyncAll = false;
    public List<SceneAsset> NetworkedScenes = new List<SceneAsset>();

    private static PavXConfig _cache;

    public bool IsSceneSupported(string sceneName)
    {
        if (AutoSyncAll) return true;
        for (int i = 0; i < NetworkedScenes.Count; i++)
        {
            if (NetworkedScenes[i] != null && NetworkedScenes[i].name == sceneName) return true;
        }
        return false;
    }

    public static PavXConfig FindConfig()
    {
        if (_cache != null) return _cache;

        string[] guids = AssetDatabase.FindAssets("t:PavXConfig");
        if (guids.Length > 0)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[0]);
            _cache = AssetDatabase.LoadAssetAtPath<PavXConfig>(path);
            return _cache;
        }
        return null;
    }

    private void OnValidate() => _cache = this;
    private void OnEnable() => _cache = this;
}
#endif
