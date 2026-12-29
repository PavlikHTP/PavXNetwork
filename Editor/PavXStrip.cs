using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class PavXStrip : IProcessSceneWithReport
{
    const string Cleanup="PavX/Remove Legacy Identities from Open Scenes";
    [MenuItem(Cleanup,true)]
    static bool CanClean()=>PavXNetworkCore.Manager==null && !EditorApplication.isPlayingOrWillChangePlaymode;
    [MenuItem(Cleanup)]
    static void Clean()
    {
        int count=0;
        Undo.IncrementCurrentGroup();
        int group=Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Remove legacy PavX identities");
        for(int i=0;i<SceneManager.sceneCount;i++)
        {
            var scene=SceneManager.GetSceneAt(i);
            if(!scene.isLoaded || UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(scene))continue;
            foreach(var root in scene.GetRootGameObjects())
            foreach(var id in root.GetComponentsInChildren<PavXIdentity>(true))
            {
                if(PrefabUtility.GetCorrespondingObjectFromSource(id))continue;
                Undo.DestroyObjectImmediate(id);
                count++;
            }
        }
        Undo.CollapseUndoOperations(group);
        Debug.Log($"[PavX] Removed {count} legacy identities. Review and save the scenes or use Undo.");
    }

    public int callbackOrder => 10000;
    public void OnProcessScene(Scene scene,BuildReport report)
    {
        if(report==null)return;
        Strip(scene);
    }
    public static void Strip(Scene scene)
    {
        foreach(var root in scene.GetRootGameObjects())
            foreach(var identity in root.GetComponentsInChildren<PavXIdentity>(true))
                Object.DestroyImmediate(identity);
    }
}
