#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal sealed class PavXCrashRecovery : EditorWindow
{
    [Serializable]
    internal sealed class Entry
    {
        public string scene,backup,reason;
        public long bytes;
        [NonSerialized] internal string marker;
        internal string PathOnDisk=>Path.Combine(PavXRecovery.Folder,backup);
    }

    static string DirectoryPath=>Path.Combine(PavXRecovery.Folder,"Recovery");
    static readonly Dictionary<Scene,string> active=new();
    static readonly Dictionary<Scene,string> drafts=new();
    internal static bool HasDraft=>drafts.Count!=0;
    static readonly HashSet<string> temporary=new();
    static bool ValidName(string file)=>file!=null && System.Text.RegularExpressions.Regex.IsMatch(file,
        @"^\d{8}-\d{6}-\d{7}-(auto|manual|disconnect|before-reconnect|before-swap|reload|workspace)\.unity\z");

    internal static void Record(Scene scene,string file,string reason)
    {
        var name=Path.GetFileName(file);
        if(!ValidName(name))return;
        bool draft=reason=="disconnect" || reason=="before-reconnect" || reason=="before-swap";
        var index=draft?drafts:active;
        Directory.CreateDirectory(DirectoryPath);
        if(!index.TryGetValue(scene,out string marker))
            index[scene]=marker=Path.Combine(DirectoryPath,Guid.NewGuid().ToString("N")+".json");
        var entry=new Entry{scene=scene.path==""?scene.name:scene.path,backup=name,reason=reason,bytes=new FileInfo(file).Length};
        var temp=marker+".tmp";
        File.WriteAllText(temp,JsonUtility.ToJson(entry));
        if(File.Exists(marker))File.Replace(temp,marker,null);
        else File.Move(temp,marker);
        if(!draft)temporary.Add(marker);
        else temporary.Remove(marker);
    }
    internal static void CleanExit()
    {
        foreach(string marker in temporary)
            try{File.Delete(marker);}catch(Exception e){Debug.LogWarning(e.Message);}
        temporary.Clear();active.Clear();drafts.Clear();
    }
    internal static Entry[] Entries(bool includeActive=false)
    {
        if(!Directory.Exists(DirectoryPath))return Array.Empty<Entry>();
        var entries=new List<Entry>();
        foreach(var path in Directory.GetFiles(DirectoryPath,"*.json"))
        {
            if(!includeActive && temporary.Contains(path))continue;
            try
            {
                if(new FileInfo(path).Length>16384)continue;
                var entry=JsonUtility.FromJson<Entry>(File.ReadAllText(path));
                if(entry==null || !ValidName(entry.backup) || entry.bytes<=0)continue;
                entry.marker=path;
                entries.Add(entry);
            }
            catch(Exception e){Debug.LogWarning("[PavX] Cannot read recovery entry. "+e.Message);}
        }
        return entries.OrderByDescending(e=>e.backup,StringComparer.Ordinal).ToArray();
    }
    internal static Scene OpenCopy(Entry entry)
    {
        if(Core.Manager!=null || PavXProject.Active || EditorApplication.isPlayingOrWillChangePlaymode ||
           PrefabStageUtility.GetCurrentPrefabStage()!=null)throw new InvalidOperationException("Stop PavX and leave Play Mode and Prefab Mode first.");
        if(!ValidName(entry.backup) || !File.Exists(entry.PathOnDisk) || new FileInfo(entry.PathOnDisk).Length!=entry.bytes)
            throw new IOException("Backup missing or incomplete.");
        var path=AssetDatabase.GenerateUniqueAssetPath("Assets/PavX-Recovered-"+entry.backup);
        File.Copy(entry.PathOnDisk,path,false);
        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
        var scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
        if(!scene.isLoaded)throw new IOException("Cannot open recovery copy.");
        SceneManager.SetActiveScene(scene);
        return scene;
    }

    [InitializeOnLoadMethod]
    static void CheckStartup()
    {
        if(Application.isBatchMode || AssetDatabase.IsAssetImportWorkerProcess() || SessionState.GetBool("PavX.CheckedRecovery",false))return;
        EditorApplication.delayCall+=()=>{
            SessionState.SetBool("PavX.CheckedRecovery",true);
            if(Entries().Length>0)ShowCopies();
        };
    }
    internal static void ShowCopies()
    {
        var window=GetWindow<PavXCrashRecovery>("PavX Recovery");
        window.minSize=new Vector2(335,200);
        window.entries=Entries();
        window.Repaint();
    }
    Vector2 scroll;
    Entry[] entries;
    void OnGUI()
    {
        entries??=Entries();
        EditorGUILayout.HelpBox("Open a separate scene copy after disconnecting. Dismiss hides an entry and keeps its backup on disk.",MessageType.Info);
        if(GUILayout.Button("Refresh"))entries=Entries();
        if(entries.Length==0)EditorGUILayout.LabelField("No pending scene copies.");
        using var list=new EditorGUILayout.ScrollViewScope(scroll);
        scroll=list.scrollPosition;
        foreach(var e in entries)
        {
            using var card=new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            EditorGUILayout.LabelField(e.scene,EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField(e.backup+"  UTC",EditorStyles.miniLabel);
            using var row=new EditorGUILayout.HorizontalScope();
            try
            {
                using(new EditorGUI.DisabledScope(Core.Manager!=null || PavXProject.Active))
                    if(GUILayout.Button("Open copy"))OpenCopy(e);
                if(GUILayout.Button("Show file"))EditorUtility.RevealInFinder(e.PathOnDisk);
                if(GUILayout.Button("Dismiss")){File.Delete(e.marker);entries=Entries();break;}
            }
            catch(Exception ex) when(!(ex is ExitGUIException)){Debug.LogError("[PavX] "+ex.Message);}
        }
    }
}
#endif
