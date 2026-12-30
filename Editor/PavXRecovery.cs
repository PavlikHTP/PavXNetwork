#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class PavXRecovery
{
    static string address;
    static int port, attempts;
    static double retryAt, saveAt, expires;
    static Scene original, incoming, live;
    static Scene[] previous=Array.Empty<Scene>();
    public static void SetLive(Scene scene){if(!staging)live=scene;}
    static string scratch;
    static bool waiting, joined, staging;
    public static bool Receiving => staging;
    public static string Status => waiting ? $"Reconnecting ({attempts}/8)" :
        staging ? "Receiving host scene" : Core.Ready ? "Connected" : "Offline";
    public static string Folder => Path.GetFullPath(Path.Combine(Application.dataPath,"../PavXBackups"));
    public static Scene Live => staging ? incoming : live;

    public static void Show()
    {
        Directory.CreateDirectory(Folder);
        EditorUtility.RevealInFinder(Folder);
    }
    public static void SaveNow(){foreach(var scene in PavXContexts.Scenes)Backup(scene,"manual");}
    public static void Restore()
    {
        if(Core.Manager!=null && Core.Manager.IsRunning){Debug.LogWarning("Stop PavX first.");return;}
        string file=EditorUtility.OpenFilePanel("PavX backup",Folder,"unity");
        if(string.IsNullOrEmpty(file) || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        var path=AssetDatabase.GenerateUniqueAssetPath("Assets/PavX-Restored.unity");
        File.Copy(file,path);
        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
        EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
    }
    public static bool Backup(Scene scene,string reason)
    {
        if(!scene.IsValid() || !scene.isLoaded || EditorApplication.isPlayingOrWillChangePlaymode) return false;
        string tmp="PavXBackups/"+Guid.NewGuid().ToString("N")+".unity";
        try
        {
            Directory.CreateDirectory(Folder);
            if(!EditorSceneManager.SaveScene(scene,tmp,true) || !File.Exists(tmp)) throw new IOException("SaveScene failed");
            var file=Path.Combine(Folder,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")+"-"+reason+".unity");
            File.Move(tmp,file);
            File.Delete(tmp+".meta");
            if(new FileInfo(file).Length==0) throw new IOException("Empty backup");
            PavXCrashRecovery.Record(scene,file,reason);
            var pending=PavXCrashRecovery.Entries(true).Select(e=>e.backup).ToHashSet();
            foreach(var stale in Directory.GetFiles(Folder,"*-auto.unity").OrderByDescending(x=>x).Skip(20))
                if(!pending.Contains(Path.GetFileName(stale)) && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(stale),@"^\d{8}-\d{6}-\d{7}-auto\.unity$")) File.Delete(stale);
            PavXLogManager.Log("Saved copy: "+file);
            return true;
        }
        catch(Exception e){Debug.LogError("[PavX] Backup failed: "+e.Message);return false;}
    }
    public static void Begin(string ip=null,int targetPort=0,bool resume=false)
    {
        joined=resume;
        address=ip;port=targetPort;live=SceneManager.GetActiveScene();
        saveAt=EditorApplication.timeSinceStartup+30;
    }
    public static bool StartIncoming()
    {
        if(staging || PrefabStageUtility.GetCurrentPrefabStage()!=null)return false;
        original=SceneManager.GetActiveScene();
        previous=Enumerable.Range(0,SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(s=>s.isLoaded).ToArray();
        if(previous.Any(s=>s.isDirty && (!joined || !Backup(s,"before-reconnect"))))return false;
        PavXContexts.Reset();
        // Give an untitled scene a temporary path before staging the host scene.
        if(string.IsNullOrEmpty(original.path))
        {
            var temp="Assets/PavX-session-"+Guid.NewGuid().ToString("N")+".unity";
            if(!EditorSceneManager.SaveScene(original,temp,false)) return false;
            scratch=temp;
        }
        incoming=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
        staging=true;
        waiting=false;
        Progress();
        if(SceneManager.GetActiveScene()!=incoming)EditorSceneManager.SetActiveScene(incoming);
        return incoming.IsValid() && incoming.isLoaded && SceneManager.GetActiveScene()==incoming;
    }
    internal static void UseScene(Scene scene)
    {
        if(!staging || !SceneManager.SetActiveScene(scene))throw new IOException("Cannot activate local scene");
        previous=previous.Where(s=>s!=scene).ToArray();
        var empty=incoming;
        incoming=scene;
        EditorSceneManager.CloseScene(empty,true);
    }
    public static void Progress(){if(staging) expires=EditorApplication.timeSinceStartup+600;}
    public static bool Complete(int expected)
    {
        if(!staging || !incoming.IsValid() || incoming!=SceneManager.GetActiveScene() ||
            expected!=PavXHierarchyManager.Count) return false;
        foreach(var old in previous)
            if(old.IsValid() && old.isLoaded && old.isDirty && !Backup(old,"before-swap"))return false;
        foreach(var old in previous)
            if(old.IsValid() && old.isLoaded && !EditorSceneManager.CloseScene(old,true))return false;
        previous=Array.Empty<Scene>();
        live=incoming;
        if(!string.IsNullOrEmpty(scratch))
        {
            AssetDatabase.DeleteAsset(scratch);
            scratch=null;
        }
        if(joined && PavXCrashRecovery.HasDraft)
            PavXLogManager.Log("Local scene backed up. After disconnecting, open Tools → Recovery → Review scene copies.",NetLogType.Warning);
        staging=false;joined=true;attempts=0;waiting=false;
        saveAt=EditorApplication.timeSinceStartup+30;
        return true;
    }
    static void Cancel()
    {
        if(!staging) return;
        staging=false;
        PavXContexts.CancelStaging(incoming);
        scratch=null;
        if(original.IsValid() && original.isLoaded)
        {
            SceneManager.SetActiveScene(original);
            if(incoming!=original && incoming.IsValid() && incoming.isLoaded && (!incoming.isDirty || Backup(incoming,"partial")))
                EditorSceneManager.CloseScene(incoming,true);
        }
    }
    public static void Stop()
    {
        Cancel();
        PavXCrashRecovery.CleanExit();
        waiting=joined=false;attempts=0;address=null;live=default;scratch=null;
    }
    public static void Lost(bool deliberate)
    {
        Cancel();
        if(joined && attempts==0)
            foreach(var scene in PavXContexts.Scenes.ToArray())
                if(scene.isDirty && !Backup(scene,"disconnect"))
                {
                    waiting=false;
                    Debug.LogError("[PavX] Reconnect paused because the local scene could not be backed up. Save it before rejoining.");
                    return;
                }
        if(deliberate || !joined || string.IsNullOrEmpty(address) || attempts>=8)
        {
            waiting=false;
            return;
        }
        retryAt=EditorApplication.timeSinceStartup+Math.Min(30,1<<attempts);
        waiting=true;
    }
    public static void Tick(double now)
    {
        if(staging && now>expires){PavXLogManager.Log("No scene progress for 10 minutes",NetLogType.Error);Core.Stop();return;}
        if(waiting && now>=retryAt && Core.Manager.ConnectedPeersCount==0)
        {
            attempts++;
            waiting=false;
            try {Core.Dial(address,port);}
            catch(Exception e){Debug.LogWarning(e.Message);Lost(false);}
        }
        if(!Core.Ready || now<saveAt || EditorApplication.isCompiling || EditorApplication.isUpdating)return;
        saveAt=now+180;
        foreach(var scene in PavXContexts.Scenes.ToArray())
            if(scene.isDirty && !Backup(scene,"auto"))saveAt=now+30;
    }
}
#endif
