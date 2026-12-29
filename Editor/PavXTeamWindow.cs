#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Ignore=PavXProjectPaths.Ignore;

internal sealed class PavXTeamWindow : EditorWindow
{
    string team,local,query="",message="";
    int tab,limit=100;
    Vector2 scroll;
    string[][] timeline=Array.Empty<string[]>();
    string[][] history=Array.Empty<string[]>();
    Task checkpoint;
    string[] snapshots=Array.Empty<string>();
    int selected;
    string exported;
    string TeamPath=>Path.Combine(PavXTeam.Root,".pavxignore");
    string LocalPath=>Path.Combine(PavXTeam.Root,"Library","PavX","ignore");
    [MenuItem("PavX/Project History and Exclusions")]
    internal static void Open()=>GetWindow<PavXTeamWindow>("PavX Project").Show();
    void OnEnable()
    {
        minSize=new Vector2(430,300);
        try{team=Ignore.Read(TeamPath);local=Ignore.Read(LocalPath);Refresh();}
        catch(Exception e){message=e.Message;}
    }
    void Refresh()
    {
        string folder=Path.Combine(PavXTeam.Store(PavXTeam.Root),"checkpoints");
        snapshots=Directory.Exists(folder)?Directory.GetFiles(folder,"*.tsv").OrderByDescending(x=>x).ToArray():Array.Empty<string>();
        selected=0;
        timeline=PavXTeam.Timeline();
        history=PavXTeam.ReadHistory().Select(s=>s.Split('\t')).Where(p=>p.Length==4).Reverse().ToArray();
    }
    void Update()
    {
        if(checkpoint?.IsCompleted!=true)return;
        message=checkpoint.Exception?.GetBaseException().Message??(exported==null?"Checkpoint saved":"Exported to "+exported);
        exported=null;
        checkpoint=null;
        Refresh();
        Repaint();
    }
    void OnGUI()
    {
        tab=GUILayout.Toolbar(tab,new[]{"History","Team exclusions","Personal exclusions","Team changes"});
        if(PavXTeam.Status!="")EditorGUILayout.HelpBox(PavXTeam.Status,MessageType.Info);
        if(message!="")EditorGUILayout.HelpBox(message,MessageType.None);
        try
        {
            if(tab==3)TeamChanges();
            else if(tab==0)History();
            else if(tab==1)Rules(ref team,TeamPath);
            else Rules(ref local,LocalPath);
        }
        catch(IOException e){message=e.Message;}
        catch(UnauthorizedAccessException e){message=e.Message;}
    }
    void Rules(ref string rules,string path)
    {
        EditorGUILayout.HelpBox((tab==1?"Host rules apply to everyone. Commit .pavxignore to share it.":"Personal rules stay in Library/PavX/ignore.")+
            "\nOne pattern per line. Examples  Assets/Private/   **/Cache/   *.psd   !Assets/Icon.psd\nReconnect to apply changes.",MessageType.Info);
        rules=EditorGUILayout.TextArea(rules??"",GUILayout.ExpandHeight(true));
        using(new EditorGUILayout.HorizontalScope())
        {
            if(GUILayout.Button("Add folder"))
            {
                string dir=EditorUtility.OpenFolderPanel("Exclude project folder",Application.dataPath,"");
                if(dir!="")
                {
                    string relative=FileUtil.GetProjectRelativePath(dir).Replace('\\','/');
                    if(!PavXProjectPaths.Roots.Contains(relative.Split('/')[0]))message="Pick a folder under Assets, Packages or ProjectSettings.";
                    else rules=rules.TrimEnd()+"\n/"+relative+"/\n";
                }
            }
            if(GUILayout.Button("Save rules"))
            {
                _=new Ignore(rules);
                Ignore.Read(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path,rules);
                message="Saved "+path;
            }
        }
    }
    void TeamChanges()
    {
        if(GUILayout.Button("Refresh team history")){Refresh();GUIUtility.ExitGUI();}
        query=EditorGUILayout.TextField("Author or path",query);
        using var list=new EditorGUILayout.ScrollViewScope(scroll);
        scroll=list.scrollPosition;
        int n=0;
        foreach(var row in timeline)
        {
            if((row[1]+" "+row[2]).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
            if(++n>limit){if(GUILayout.Button("Show more"))limit+=100;break;}
            using var line=new EditorGUILayout.HorizontalScope();
            GUILayout.Label(row[0].Split('.')[0]+" UTC    "+row[1]+"    "+row[2]);
            if(GUILayout.Button("Diff",GUILayout.Width(54)))PavXDiff.ShowFile(row[2],row[3],row[4]);
        }
        if(n==0)GUILayout.Label("No shared revisions yet.");
    }
    void History()
    {
        using(new EditorGUILayout.HorizontalScope())
        {
            using(new EditorGUI.DisabledScope(checkpoint!=null))
                if(GUILayout.Button(checkpoint==null?"Checkpoint saved files":"Saving…"))checkpoint=PavXTeam.Checkpoint(PavXTeam.Root);
            if(GUILayout.Button("Refresh")){Refresh();GUIUtility.ExitGUI();}
            if(GUILayout.Button("Show backups"))EditorUtility.RevealInFinder(PavXTeam.Store(PavXTeam.Root));
        }
        if(snapshots.Length>0)
        {
            using var row=new EditorGUILayout.HorizontalScope();
            selected=EditorGUILayout.Popup(selected,snapshots.Select(s=>Path.GetFileNameWithoutExtension(s)).ToArray());
            using var busy=new EditorGUI.DisabledScope(checkpoint!=null);
            if(GUILayout.Button("Export checkpoint",GUILayout.Width(140)))
            {
                string parent=EditorUtility.OpenFolderPanel("Choose parent outside Unity projects","","");
                if(parent!="")
                {
                    string target=Path.Combine(parent,"PavX-"+Path.GetFileNameWithoutExtension(snapshots[selected]));
                    checkpoint=PavXTeam.Export(PavXTeam.Root,snapshots[selected],target);
                    exported=target;
                }
            }
        }
        PavXCollab.Draw();
        foreach(var item in PavXTeam.resolutions.ToArray())
        {
            using var line=new EditorGUILayout.HorizontalScope();
            GUILayout.Label(item.Key);
            if(GUILayout.Button("Keep local"))item.Value(false);
            if(GUILayout.Button("Accept incoming") && EditorUtility.DisplayDialog("Replace local version?",item.Key+"\nCode may execute. Check the revision first.","Accept","Cancel"))item.Value(true);
        }
        query=EditorGUILayout.TextField("Filter path or action",query);
        EditorGUILayout.LabelField("Disconnect before restoring. Review files before applying code.",EditorStyles.wordWrappedMiniLabel);
        using var list=new EditorGUILayout.ScrollViewScope(scroll);
        scroll=list.scrollPosition;
        int n=0;
        foreach(var row in history)
        {
            if((row[1]+" "+row[2]).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
            if(++n>limit){if(GUILayout.Button("Show more"))limit+=100;break;}
            using var card=new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            EditorGUILayout.LabelField(row[2],EditorStyles.boldLabel);
            using var line=new EditorGUILayout.HorizontalScope();
            GUILayout.Label(row[0].Split('.')[0]+" UTC   "+row[1],EditorStyles.miniLabel);
            if(GUILayout.Button("Diff",GUILayout.Width(48)))
            {
                var old=history.SkipWhile(r=>r!=row).Skip(1).FirstOrDefault(r=>r[2]==row[2]);
                PavXDiff.ShowFile(row[2],old?[3]??"",row[3]);
            }
            if(row[3]!="" && GUILayout.Button("Show",GUILayout.Width(52)))EditorUtility.RevealInFinder(PavXTeam.Blob(PavXTeam.Root,row[3]));
            using var disabled=new EditorGUI.DisabledScope(PavXNetworkCore.Manager!=null || checkpoint!=null || PavXProject.Active);
            string action=row[3]==""?"Delete":"Restore";
            if(GUILayout.Button(action,GUILayout.Width(66)) && EditorUtility.DisplayDialog(action+" file?",row[2]+"\nThis affects one file. Restore its .meta separately if needed. Code may execute on import.",action,"Cancel"))
            {
                PavXTeam.Restore(row[2],row[3]);
                Refresh();
                GUIUtility.ExitGUI();
            }
        }
        if(n==0)GUILayout.Label("No matching revisions. Save a checkpoint or start Collaborative Project.");
    }
}
#endif
