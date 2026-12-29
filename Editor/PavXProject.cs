#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static PavXProjectPaths;
using UnityEditor;
using UnityEngine;

// A dedicated authenticated transfer. Project bytes never enter the running editor's import pipeline.
[InitializeOnLoad]
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXProject
{
    static Task job;
    static PavXProjectTransfer transfer;
    static string destination;
    static bool stopping;
    public static bool Active => job!=null;
    internal static bool Authenticated => Active && !stopping && !job.IsCompleted && transfer?.Authenticated==true;
    public static string Folder { get; private set; }
    public static string Status => stopping ? "Stopping transfer" : transfer?.Status;
    public static string Details => transfer?.Details;
    public static string Stats => transfer?.Stats;
    public static string LastStats {get; private set;}
    public static float Progress => transfer?.Progress ?? 0;

    static PavXProject()
    {
        EditorApplication.update+=Tick;
        EditorApplication.quitting+=Stop;
        AssemblyReloadEvents.beforeAssemblyReload+=Stop;
    }

    static string[] Bases(string parent)
    {
        var copies=new DirectoryInfo(parent).EnumerateDirectories("PavX-*")
            .Where(d=>Regex.IsMatch(d.Name,@"\APavX-[a-f0-9]{12}(\.partial)?\z") &&
                      (d.Attributes & FileAttributes.ReparsePoint)==0)
            .OrderByDescending(d=>d.CreationTimeUtc);
        return copies.GroupBy(d=>d.Name.EndsWith(".partial",StringComparison.Ordinal))
            .Select(g=>g.First().FullName).ToArray();
    }

    public static void Start(bool host, string ip, int port, string secret)
    {
        if (Active || PavXNetworkCore.Manager?.IsRunning == true || secret.Length < 12 || string.IsNullOrWhiteSpace(secret)) return;
        var bases=Array.Empty<string>();
        string source = Path.GetFullPath(Path.Combine(Application.dataPath,".."));
        if (host)
        {
            if (!EditorUtility.DisplayDialog("Share saved project files?",
                "One authenticated client can download Assets, Packages and ProjectSettings, including code, plug-ins and settings. Review private files first. File traffic is encrypted. Use a unique password and a trusted VPN or LAN.",
                "Share project","Cancel")) return;
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            AssetDatabase.SaveAssets();
        }
        else
        {
            string parent = EditorUtility.OpenFolderPanel("Choose a parent folder outside all Unity projects","","");
            if (string.IsNullOrEmpty(parent)) return;
            for(var p = new DirectoryInfo(parent); p != null; p=p.Parent)
                if ((p.Attributes & FileAttributes.ReparsePoint)!=0 || (p.Parent!=null && Roots.Contains(p.Name,StringComparer.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(p.Parent.FullName,"ProjectSettings"))) ||
                    string.Equals(p.FullName,source,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Choose a folder outside a Unity project and linked directories.");
            bases=Bases(parent);
            string reuse=bases.Length==0?"":"\n\nReuse verified blocks from:\n"+string.Join("\n",bases);
            destination = Path.Combine(parent,"PavX-"+Guid.NewGuid().ToString("N").Substring(0,12));
            if (!EditorUtility.DisplayDialog("Download a project copy?",
                $"Receive source, shaders, DLLs and settings from {ip} into a new folder:\n{destination}{reuse}\n\nOpening it can run code. Review it first. No automatic import or launch. Use only a trusted host.",
                "Download copy","Cancel")) return;
        }

        if(host)destination=null;
        Folder=LastStats=null;
        stopping=false;
        var worker=new PavXProjectTransfer(host,host?source:destination+".partial",bases);
        transfer=worker;
        job=Task.Run(()=>worker.Run(ip,port,secret));
        PavXLogManager.Log($"[PROJECT] {(host?"Sharing":"Connecting")} via TCP {port}");
    }

    public static void Stop()
    {
        if(!Active || stopping)return;
        stopping=true;
        transfer.Cancel();
    }

    static void Tick()
    {
        if(!Active)return;
        if(EditorApplication.isPlayingOrWillChangePlaymode)Stop();
        if(!job.IsCompleted)return;
        var failure=job.Exception?.GetBaseException();
        job=null;
        if(transfer.Published)
        {
            Folder=destination;
            try { UseLocalPlugin(Folder); }
            catch(Exception e){ PavXLogManager.Log("Check local package path: "+e.Message,NetLogType.Warning); }
        }
        if(failure!=null || stopping)
        {
            string reason=stopping?"Stopped":failure.Message.Split('\0')[0];
            if(destination!=null && Directory.Exists(destination+".partial"))
                reason+=". To resume, reconnect and select the same parent folder.";
            PavXLogManager.Log("[PROJECT] "+reason,stopping?NetLogType.Warning:NetLogType.Error);
        }
        else
        {
            LastStats=Stats;
            PavXLogManager.Log("[PROJECT] "+Stats);
            PavXLogManager.Log(Folder==null?"[PROJECT] Project delivered":"[PROJECT] Review before opening: "+Folder,NetLogType.Success);
        }
        transfer=null;
        stopping=false;
    }

    // A file: dependency from the host can point to a drive that does not exist here.
    static void UseLocalPlugin(string root)
    {
        string path=Path.Combine(root,"Packages/manifest.json");
        if(!File.Exists(path) || new FileInfo(path).Length>4*1024*1024 ||
            Directory.Exists(Path.Combine(root,"Packages/com.pavx.network")))return;
        var manifest=File.ReadAllText(path);
        var reference=new Regex(@"(""com\.pavx\.network""\s*:\s*"")file:[^""]*""");
        if(!reference.IsMatch(manifest))return;
        var package=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(PavXProject).Assembly);
        if(package==null || package.source==UnityEditor.PackageManager.PackageSource.Git || package.source==UnityEditor.PackageManager.PackageSource.Registry || package.name!="com.pavx.network" || !File.Exists(Path.Combine(package.resolvedPath,"package.json")))return;
        var local=package.resolvedPath.Replace('\\','/');
        if(local.Contains("\"") || local.Any(char.IsControl))return;
        File.WriteAllText(path,reference.Replace(manifest,m=>m.Groups[1].Value+"file:"+local+"\"",1));
        PavXLogManager.Log("[PROJECT] Local PavX dependency mapped to the receiving editor's package.");
    }

}
#endif
