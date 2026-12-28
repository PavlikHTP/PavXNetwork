using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Core = PavXNetworkCore;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

[InitializeOnLoad]
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXLocalTest
{
    const string Ticket = "PAVX_LOCAL_EDITOR_JOIN";
    static readonly string Root = Directory.GetParent(Application.dataPath).FullName;
    static readonly string Pref = "PavX.TestClient." + Root;
    internal static readonly bool IsClient = File.Exists(Path.Combine(Root,PavXLocalCopy.Marker));
    internal static string Folder { get; private set; }
    internal static bool Copying => job != null;
    internal static float Progress => worker?.Progress ?? 0;
    internal static bool Running => child != null && !child.HasExited;
    internal static bool LocalSession { get; private set; }
    internal static string Status => Copying ? worker.Status :
        LocalSession && Core.Ready && Core.Peers.Count>0 ? $"Connected locally   ·   Edit Mode   ·   {Core.SyncIntervalMs} ms sync interval" : status;

    static string status = "";
    static Task job;
    static PavXLocalCopy worker;
    static Process child;
    static bool connect, assets, scripts, cancelled;
    const int LocalIntervalMs = 1;
    static Scene original;
    static string join;
    static double readyAfter;

    static PavXLocalTest()
    {
        Folder = IsClient ? Root : EditorPrefs.GetString(Pref,DefaultPath());
        EditorApplication.update += Tick;
        EditorApplication.quitting += Cancel;
        AssemblyReloadEvents.beforeAssemblyReload += Cancel;
        EditorApplication.playModeStateChanged += change =>
        {
            if (change == PlayModeStateChange.ExitingEditMode) Cancel();
        };
        if (!IsClient || AssetDatabase.IsAssetImportWorkerProcess() || Application.isBatchMode) return;
        join = Environment.GetEnvironmentVariable(Ticket);
        if (string.IsNullOrEmpty(join)) return;
        readyAfter = EditorApplication.timeSinceStartup + 1;
    }

    static string DefaultPath() => Path.Combine(Path.GetDirectoryName(Root) ?? Root,Path.GetFileName(Root)+" - PavX Client");

    internal static void ChooseNew()
    {
        var parent = EditorUtility.OpenFolderPanel("Create an independent client in this folder",Path.GetDirectoryName(Root),"");
        if (string.IsNullOrEmpty(parent)) return;
        var path = Path.Combine(parent,Path.GetFileName(Root)+" - PavX Client");
        if (Directory.Exists(path) || File.Exists(path)) path += " " + Guid.NewGuid().ToString("N").Substring(0,6);
        PavXLocalCopy.ValidateDestination(Root,path);
        Folder=path;
        status="Ready to create a fresh copy. Existing copies stay on disk.";
    }

    static void CheckIdle()
    {
        if (IsClient || Copying || Running || Core.Manager?.IsRunning==true || PavXProject.Active ||
            EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            throw new InvalidOperationException("Finish the current operation and close the previous client first.");
        if (connect && (SceneManager.sceneCount!=1 || PrefabStageUtility.GetCurrentPrefabStage()!=null))
            throw new InvalidOperationException("Open one scene in Edit Mode outside Prefab Mode.");
    }

    internal static void Start(bool autoJoin, bool shareAssets, bool syncScripts)
    {
        if (Copying) return;
        connect=autoJoin;
        assets=shareAssets;
        scripts=syncScripts;
        CheckIdle();
        PavXLocalCopy.ValidateDestination(Root,Folder);
        bool reuse=PavXLocalCopy.Matches(Root,Folder);
        if (!reuse && (Directory.Exists(Folder) || File.Exists(Folder)))
            throw new IOException("Folder is not a PavX copy of this project. Select New copy…");
        if (reuse && PavXLocalCopy.IsOpen(Folder))
            throw new IOException("This copy is open. Close it before relaunching.");
        string prompt = (reuse ? "Reopen this local project with its existing files. Only open a copy you trust." :
            "Copy saved project files into a separate Unity project. First launch imports the full project. External packages are shared.") +
            "\n\n"+Folder;
        if (connect) prompt += "\n\nStart a loopback-only host and join from the copy. Edits affect the host scene." +
            (assets ? "\n• Import supported assets in both projects." : "") +
            (scripts ? "\n• Sync fields on installed scripts." : "");
        if (!EditorUtility.DisplayDialog("Open second Unity Editor?",prompt,connect?"Host and open":"Open only","Cancel")) return;
        if (!reuse || connect)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            for (int i=0; i<SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Save your changes before testing.");
            AssetDatabase.SaveAssets();
        }
        original=SceneManager.GetActiveScene();
        if (reuse) { Launch(); return; }
        cancelled=false;
        worker=new PavXLocalCopy(Root,Folder);
        job=Task.Run(worker.Run);
        PavXLogManager.Log("[TEST] Preparing "+Folder);
    }

    internal static void Cancel()
    {
        if (!Copying) return;
        cancelled=true;
        worker.Cancel();
    }

    static void Launch()
    {
        CheckIdle();
        if (!PavXLocalCopy.Matches(Root,Folder) || PavXLocalCopy.IsOpen(Folder))
            throw new IOException("The client is missing or already open.");
        if (connect && original!=SceneManager.GetActiveScene())
            throw new InvalidOperationException("Active scene changed. Copy ready, launch again.");
        var start=new ProcessStartInfo {
            FileName=EditorApplication.applicationPath,
            UseShellExecute=false,
            WorkingDirectory=Folder,
            Arguments="-projectPath \""+Folder+"\""+
                (SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 ? " -force-d3d11" : "")
        };
        try
        {
            if (connect)
            {
                var bytes=new byte[32];
                using (var rng=RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                string key=Convert.ToBase64String(bytes);
                SetOptions(assets,scripts);
                Core.StartHost(0,key,"Local Host",new Color(.14f,.83f,.7f),1,LocalIntervalMs,true);
                if (!Core.Ready || !Core.IsServer) throw new IOException("Could not start a local host.");
                LocalSession=true;
                start.EnvironmentVariables[Ticket]=string.Join("|",Core.Manager.LocalPort,key,assets?1:0,scripts?1:0,LocalIntervalMs,Folder);
            }
            else start.EnvironmentVariables[Ticket]="open";
            child=Process.Start(start) ?? throw new IOException("Unity did not start.");
            status=connect ? "Waiting for client import and connection…" : "Client launched in Edit Mode.";
            PavXLogManager.Log("[TEST] "+status);
            EditorPrefs.SetString(Pref,Folder);
        }
        catch
        {
            if (connect) Core.Stop();
            throw;
        }
    }

    static void SetOptions(bool import, bool fields)
    {
        PavXAssets.Enabled=import;
        PavXGuard.AllowScripts=fields;
        PavXGuard.GuestsReadOnly=false;
    }

    static void Join()
    {
        string request=join;
        join=null;
        Environment.SetEnvironmentVariable(Ticket,null);
        PavXNetworkWindow.ShowWindow();
        if (request=="open" || Core.Manager?.IsRunning==true || PavXProject.Active) return;
        var parts=request.Split(new[]{'|'},6);
        if (parts.Length!=6 || !string.Equals(parts[5],Root,StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(parts[0],out int port) || port<1 || port>65535 || parts[1].Length!=44 ||
            !int.TryParse(parts[4],out int ms) || ms<1 || ms>100) return;
        if (SceneManager.sceneCount!=1 || SceneManager.GetActiveScene().isDirty || PrefabStageUtility.GetCurrentPrefabStage()!=null)
            throw new InvalidOperationException("Client has unsaved changes or multiple scenes. Save, close and relaunch the client.");
        SetOptions(parts[2]=="1",parts[3]=="1");
        Core.JoinSavedScene("127.0.0.1",port,parts[1],"Local Client",new Color(1f,.57f,.21f),ms,true);
        LocalSession=Core.Manager?.IsRunning==true;
        status="Joining local host…";
    }

    internal static void EndSession()
    {
        if (!LocalSession) return;
        LocalSession=false;
        status="Local session ended. Close the client before starting another test.";
    }

    static void Tick()
    {
        if (job==null && child==null && join==null) return;
        try
        {
            if (join!=null && !EditorApplication.isCompiling && !EditorApplication.isUpdating &&
                !EditorApplication.isPlayingOrWillChangePlaymode && EditorApplication.timeSinceStartup>=readyAfter)
                Join();
            if (job?.IsCompleted==true)
            {
                var done=job;
                job=null;
                worker=null;
                if (cancelled || done.IsCanceled || done.Exception?.GetBaseException() is OperationCanceledException)
                {
                    status="Copy cancelled.";
                    return;
                }
                done.GetAwaiter().GetResult();
                Launch();
            }
            if (child!=null && child.HasExited)
            {
                var exit=child.ExitCode;
                child.Dispose();
                child=null;
                if (LocalSession && Core.IsServer) Core.Stop();
                status=exit==0 ? "Client closed." : $"Client exited with code {exit}. Check the Unity Editor log.";
                PavXLogManager.Log("[TEST] "+status,exit==0 ? NetLogType.Info : NetLogType.Warning);
            }
        }
        catch(Exception e)
        {
            status=e.Message;
            PavXLogManager.Log("[TEST] "+status,NetLogType.Error);
        }
    }
}
