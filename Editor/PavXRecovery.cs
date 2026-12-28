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
    static string scratch;
    static bool waiting, joined, staging;
    public static bool Receiving => staging;
    public static string Status => waiting ? $"Reconnecting ({attempts}/8)" :
        staging ? "Receiving host scene" : Core.Ready ? "Connected" : "Offline";
    public static string Folder => Path.GetFullPath(Path.Combine(Application.dataPath,"../PavXBackups"));
    public static Scene Live => staging ? incoming : live;

    [MenuItem("PavX/Recovery/Show backups")]
    public static void Show()
    {
        Directory.CreateDirectory(Folder);
        EditorUtility.RevealInFinder(Folder);
    }
    [MenuItem("PavX/Recovery/Save copy now")]
    public static void SaveNow() => Backup(SceneManager.GetActiveScene(),"manual");
    [MenuItem("PavX/Recovery/Open backup as new scene")]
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
        string tmp="Assets/PavX-copy-"+Guid.NewGuid().ToString("N")+".unity";
        try
        {
            Directory.CreateDirectory(Folder);
            if(!EditorSceneManager.SaveScene(scene,tmp,true) || !File.Exists(tmp)) throw new IOException("SaveScene failed");
            var file=Path.Combine(Folder,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")+"-"+reason+".unity");
            File.Copy(tmp,file);
            if(new FileInfo(file).Length==0) throw new IOException("Empty backup");
            AssetDatabase.DeleteAsset(tmp);
            foreach(var stale in Directory.GetFiles(Folder,"*-auto.unity").OrderByDescending(x=>x).Skip(20))
                if(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(stale),@"^\d{8}-\d{6}-\d{7}-auto\.unity$")) File.Delete(stale);
            PavXLogManager.Log("Saved copy: "+file);
            return true;
        }
        catch(Exception e){Debug.LogError("[PavX] Backup failed: "+e.Message);return false;}
    }
    public static void Begin(string ip=null,int targetPort=0)
    {
        address=ip;port=targetPort;live=SceneManager.GetActiveScene();
        saveAt=EditorApplication.timeSinceStartup+180;
    }
    public static bool StartIncoming()
    {
        if(staging || SceneManager.sceneCount!=1 || SceneManager.GetActiveScene()!=live) return false;
        original=live;
        if(!joined && original.isDirty) return false;
        if(joined && !Backup(original,"before-reconnect")) return false;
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
    public static void Progress(){if(staging) expires=EditorApplication.timeSinceStartup+600;}
    public static bool Complete(int expected)
    {
        if(!staging || !incoming.IsValid() || incoming!=SceneManager.GetActiveScene() ||
            expected!=PavXHierarchyManager.Count) return false;
        if(original.isDirty && !Backup(original,"before-swap")) return false;
        if(!EditorSceneManager.CloseScene(original,true)) return false;
        live=incoming;
        if(!string.IsNullOrEmpty(scratch))
        {
            AssetDatabase.DeleteAsset(scratch);
            scratch=null;
        }
        staging=false;joined=true;attempts=0;waiting=false;
        saveAt=EditorApplication.timeSinceStartup+180;
        return true;
    }
    static void Cancel()
    {
        if(!staging) return;
        staging=false;
        scratch=null;
        if(original.IsValid() && original.isLoaded)
        {
            SceneManager.SetActiveScene(original);
            if(incoming.IsValid() && incoming.isLoaded && (!incoming.isDirty || Backup(incoming,"partial")))
                EditorSceneManager.CloseScene(incoming,true);
        }
    }
    public static void Stop()
    {
        Cancel();
        waiting=joined=false;attempts=0;address=null;live=default;scratch=null;
    }
    public static void Lost(bool deliberate)
    {
        Cancel();
        if(deliberate || !joined || string.IsNullOrEmpty(address) || attempts>=8)
        {
            waiting=false;
            return;
        }
        if(attempts==0 && live.isDirty) Backup(live,"disconnect");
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
        if(live.IsValid() && live.isDirty) Backup(live,"auto");
    }
}
#endif
