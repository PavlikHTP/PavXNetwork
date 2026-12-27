using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class PavXStrip : IProcessSceneWithReport
{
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
