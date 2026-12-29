using System;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using UnityEditor;
using UnityEngine;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal sealed class PavXReview : EditorWindow
{
    TaskCompletionSource<bool> result;
    string[] entries;
    bool initial;
    Vector2 scroll;
    int page;
    CancellationToken cancel;
    internal static Func<string[],bool> BatchApproval;
    internal static Task<bool> Ask(string[] entries,bool initial,CancellationToken cancel)
    {
        if(Application.isBatchMode)return Task.FromResult(BatchApproval?.Invoke(entries)==true);
        var w=CreateInstance<PavXReview>();
        w.entries=entries;
        w.cancel=cancel;
        w.initial=initial;
        w.result=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        w.titleContent=new GUIContent("PavX · Review changes");
        w.minSize=new Vector2(530,340);
        w.ShowUtility();
        return w.result.Task;
    }
    void OnDisable()=>result?.TrySetResult(false);
    void Update(){if(result==null || cancel.IsCancellationRequested)Close();}
    void OnGUI()
    {
        if(result==null)return;
        GUILayout.Label(initial?"Match the host before joining":"Incoming code and package changes",EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Only accept trusted sources. Scripts, plug-ins and packages can run code. Replaced and removed files are archived in PavXBackups/Project. Save unsaved work first.",MessageType.Warning);
        using(var line=new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(entries.Length+" changes · page "+(page+1)+" of "+((entries.Length+99)/100));
            if(page>0 && GUILayout.Button("Previous")){page--;scroll=default;GUIUtility.ExitGUI();}
            if((page+1)*100<entries.Length && GUILayout.Button("Next")){page++;scroll=default;GUIUtility.ExitGUI();}
        }
        using(var view=new EditorGUILayout.ScrollViewScope(scroll))
        {
            scroll=view.scrollPosition;
            for(int i=page*100;i<Math.Min(entries.Length,(page+1)*100);i++)
            {
                string row=entries[i];
                string[] parts=row.Split('\t');
                using var line=new EditorGUILayout.HorizontalScope();
                EditorGUILayout.SelectableLabel(parts[0]+"  "+parts[1],GUILayout.Height(20));
                if(parts[2]!="" && GUILayout.Button("Inspect",GUILayout.Width(68)))
                    PavXDiff.ShowFile(parts[1],parts[3],parts[2]);
            }
        }
        using var buttons=new EditorGUILayout.HorizontalScope();
        if(GUILayout.Button(initial?"Cancel join":"Keep for review")){result.TrySetResult(false);Close();}
        if(GUILayout.Button(initial?"Apply all and join":"Apply and resolve packages")){result.TrySetResult(true);Close();}
    }
}

internal sealed class PavXDiff : EditorWindow
{
    string body;
    Vector2 scroll;
    static string[] Lines(string hash)
    {
        if(hash=="")return Array.Empty<string>();
        var path=PavXTeam.Blob(PavXTeam.Root,hash);
        if(!File.Exists(path) || new FileInfo(path).Length>512*1024)return null;
        string data=File.ReadAllText(path);
        return data.Contains("\0")?null:data.Replace("\r","").Split('\n');
    }
    internal static void ShowFile(string path,string before,string after)
    {
        var w=CreateInstance<PavXDiff>();
        w.titleContent=new GUIContent("PavX · Diff");
        var a=Lines(before);var b=Lines(after);
        w.body=path+"\n- "+before+"\n+ "+after+"\n\n";
        if(a==null || b==null)w.body+="Binary, unavailable or larger than 512 KiB. Compare hashes or open the version from History.";
        else
        {
            var diff=new System.Text.StringBuilder();
            int i=0,j=0;
            while((i<a.Length || j<b.Length) && diff.Length<60000)
            {
                if(i<a.Length && j<b.Length && a[i]==b[j]){i++;j++;continue;}
                int add=i<a.Length?Array.IndexOf(b,a[i],j,Math.Min(40,b.Length-j)):-1;
                int del=j<b.Length?Array.IndexOf(a,b[j],i,Math.Min(40,a.Length-i)):-1;
                if(add>=0 && (del<0 || add-j<=del-i))while(j<add)diff.AppendLine("+ "+(j+1)+" "+b[j++]);
                else if(del>=0)while(i<del)diff.AppendLine("- "+(i+1)+" "+a[i++]);
                else
                {
                    if(i<a.Length)diff.AppendLine("- "+(i+1)+" "+a[i++]);
                    if(j<b.Length)diff.AppendLine("+ "+(j+1)+" "+b[j++]);
                }
            }
            w.body+=diff.Length==0?"No text changes":diff.ToString();
            if(i<a.Length || j<b.Length)w.body+="\nPreview truncated";
        }
        w.Show();
    }
    void OnGUI()
    {
        using var area=new EditorGUILayout.ScrollViewScope(scroll);
        scroll=area.scrollPosition;
        GUILayout.Label(body,EditorStyles.wordWrappedLabel);
    }
}
