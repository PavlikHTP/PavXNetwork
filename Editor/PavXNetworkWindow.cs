#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Net;
using UnityEditor;
using UnityEngine;
using Core=PavXNetworkCore;

public class PavXNetworkWindow : EditorWindow
{
    const string Last="PavX.Network.LastProfile.";
    static readonly string[] Modes={"Scene Only","Scene + Assets","Full Project Sync"};
    static readonly string[] Descriptions={
        "Live edits only. Use matching local assets, scripts and layers.",
        "Live edits and automatic import of supported dependencies. Enable on both ends. Scripts and DLLs are excluded.",
        "One saved project copy per connection. Includes code, plug-ins, shaders and settings. No live edits or automatic opening."
    };
    static readonly Color Accent=new Color(.18f,.74f,.68f);
    [NonSerialized] PavXConfigData config;
    [NonSerialized] string password="";
    string profile, draft="", feedback="", error="", filter="";
    bool dirty, advanced, warnings, reveal;
    int tab;
    double saveAfter, paintAt;
    Vector2 scroll, logs;
    GUIStyle headingStyle, section, small;
    static bool Running => Core.Manager?.IsRunning==true;
    static bool Busy => Running || PavXProject.Active;
    string ProfileKey => Last+Application.dataPath;
    bool Full => config.mode==PavXMode.FullProject;

    [MenuItem("PavX/Network Control")]
    public static void ShowWindow() => GetWindow<PavXNetworkWindow>("PavX Network");

    void OnEnable()
    {
        minSize=new Vector2(335,370);
        config=new PavXConfigData();
        profile=EditorPrefs.GetString(ProfileKey,"default");
        if(!PavXProfiles.Valid(profile))profile="default";
        Load(profile);
        PavXLogManager.OnLogAdded+=OnLog;
    }
    void OnDisable()
    {
        PavXLogManager.OnLogAdded-=OnLog;
        if(dirty)Save();
    }
    void OnLog(){logs.y=float.MaxValue;Repaint();}
    void Update()
    {
        double now=EditorApplication.timeSinceStartup;
        if(dirty && now>=saveAfter){Save();Repaint();}
        if(Busy && now>=paintAt){paintAt=now+.25;Repaint();}
    }
    void Report(Exception ex)
    {
        error=ex.Message;
        PavXLogManager.Log(error,NetLogType.Error);
    }
    bool Save()
    {
        try
        {
            PavXProfiles.Save(profile,config);
            EditorPrefs.SetString(ProfileKey,profile);
            dirty=false;error="";
            feedback="Saved "+DateTime.Now.ToString("HH:mm:ss");
            return true;
        }
        catch(Exception ex){saveAfter=double.PositiveInfinity;Report(ex);return false;}
    }
    void Load(string name,bool backup=false)
    {
        if(dirty && !Save())return;
        try
        {
            config=PavXProfiles.Read(name,backup);
            profile=name;
            password="";reveal=false;dirty=false;error="";
            EditorPrefs.SetString(ProfileKey,name);
            feedback=backup?"Backup loaded • Save to keep":"Autosave on";
            if(backup){dirty=true;saveAfter=EditorApplication.timeSinceStartup+.65;}
        }
        catch(Exception ex){Report(ex);}
    }
    void Profiles()
    {
        using(new EditorGUI.DisabledScope(Busy))
        using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button(profile,EditorStyles.popup,GUILayout.MinWidth(95)))
                {
                    try
                    {
                        Directory.CreateDirectory(PavXProfiles.Folder);
                        var menu=new GenericMenu();
                        foreach(var name in Directory.GetFiles(PavXProfiles.Folder,"*.json").Select(Path.GetFileNameWithoutExtension).Where(PavXProfiles.Valid).Append(profile).Distinct().OrderBy(x=>x))
                        {
                            var item=name;
                            menu.AddItem(new GUIContent(item),item==profile,()=>Load(item));
                        }
                        menu.ShowAsContext();
                    }
                    catch(Exception ex){Report(ex);}
                }
                GUILayout.Label(dirty?"Unsaved":feedback,EditorStyles.miniLabel,GUILayout.Width(102));
                if(GUILayout.Button("Save",EditorStyles.miniButton,GUILayout.Width(48)))Save();
            }
            advanced=EditorGUILayout.Foldout(advanced,"Manage profiles",true);
            if(!advanced)return;
            using(new EditorGUILayout.HorizontalScope())
            {
                draft=EditorGUILayout.TextField(draft);
                if(GUILayout.Button("Save as",GUILayout.Width(76)))
                {
                    var name=draft.Trim();
                    if(!PavXProfiles.Valid(name))error="Use a short profile name without punctuation.";
                    else if(File.Exists(Path.Combine(PavXProfiles.Folder,name+".json")))error="Profile already exists.";
                    else
                    {
                        var old=profile;profile=name;
                        if(Save())draft="";else profile=old;
                    }
                }
            }
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("Reload"))Load(profile);
                if(GUILayout.Button("Restore backup") && EditorUtility.DisplayDialog("Restore previous save?", "Replace current settings with the previous version?", "Restore", "Cancel"))Load(profile,true);
                if(GUILayout.Button("Folder"))
                {
                    try{Directory.CreateDirectory(PavXProfiles.Folder);EditorUtility.RevealInFinder(PavXProfiles.Folder);}
                    catch(Exception ex){Report(ex);}
                }
            }
            GUILayout.Label("Profiles never store session passwords.",small);
        }
    }

    void OnGUI()
    {
        if(config==null)return;
        if(headingStyle==null)
        {
            headingStyle=new GUIStyle(EditorStyles.boldLabel){fontSize=17};
            section=new GUIStyle(EditorStyles.boldLabel){fontSize=12};
            small=new GUIStyle(EditorStyles.wordWrappedMiniLabel){wordWrap=true};
        }
        var previous=EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth=Mathf.Min(126,position.width*.34f);
        try
        {
            using var outer=new EditorGUILayout.VerticalScope(EditorStyles.inspectorDefaultMargins);
            GUILayout.Space(8);
            using(new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("PavX Network",headingStyle,GUILayout.Height(25));
                GUILayout.FlexibleSpace();
                GUILayout.Label(Busy?(PavXProject.Active?"Project transfer":Core.IsServer?"Hosting":Core.Ready?"Connected":"Joining"):"Offline",EditorStyles.boldLabel);
            }
            EditorGUI.DrawRect(GUILayoutUtility.GetRect(1,3),Busy?Accent:Color.gray);
            GUILayout.Space(6);
            int next=GUILayout.Toolbar(tab,new[]{"Session","People ("+Core.Peers.Count+")","Activity"});
            if(tab!=next){tab=next;scroll=Vector2.zero;GUI.FocusControl(null);}
            GUILayout.Space(5);
            if(!string.IsNullOrEmpty(error))EditorGUILayout.HelpBox(error,MessageType.Error);
            if(tab==2)Activity();
            else
            {
                using var view=new EditorGUILayout.ScrollViewScope(scroll);
                scroll=view.scrollPosition;
                if(tab==1)People();
                else if(Busy)Dashboard();
                else Setup();
            }
            if(Busy)
            {
                var old=GUI.backgroundColor;
                GUI.backgroundColor=new Color(1,.54f,.48f);
                if(GUILayout.Button(PavXProject.Active?"Stop transfer":Core.IsServer?"End session":"Disconnect",GUILayout.Height(30)))
                {
                    if(PavXProject.Active)PavXProject.Stop();else Core.Stop();
                    tab=0;
                }
                GUI.backgroundColor=old;
            }
            GUILayout.Space(6);
        }
        finally{EditorGUIUtility.labelWidth=previous;}
    }

    void Setup()
    {
        Profiles();
        GUILayout.Space(6);
        EditorGUI.BeginChangeCheck();
        config.host=GUILayout.Toolbar(config.host?0:1,new[]{"Host","Join"},GUILayout.Height(24))==0;
        using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            GUILayout.Label("Connection",section);
            if(!config.host)config.ip=EditorGUILayout.TextField("Host IPv4",config.ip);
            config.port=EditorGUILayout.IntField(Full?"TCP port":"UDP port",config.port);
            config.mode=(PavXMode)EditorGUILayout.Popup("Sync mode",(int)config.mode,Modes);
            GUILayout.Label(Descriptions[(int)config.mode],EditorStyles.wordWrappedLabel);
            if(!Full)
            {
                GUILayout.Space(5);
                using(new EditorGUILayout.HorizontalScope())
                {
                    config.nickname=EditorGUILayout.TextField("Nickname",config.nickname);
                    config.userColor=EditorGUILayout.ColorField(GUIContent.none,config.userColor,false,false,false,GUILayout.Width(48));
                }
                config.syncInterval=EditorGUILayout.IntSlider("Sync (ms)",config.syncInterval,5,100);
                if(config.host)
                {
                    config.maxPlayers=EditorGUILayout.IntSlider("Max guests",config.maxPlayers,1,32);
                    config.viewers=EditorGUILayout.ToggleLeft("New guests start as viewers",config.viewers);
                }
                config.allowScripts=EditorGUILayout.ToggleLeft("Sync fields on installed MonoBehaviours",config.allowScripts);
            }
        }
        if(EditorGUI.EndChangeCheck()){dirty=true;saveAfter=EditorApplication.timeSinceStartup+.65;}
        using(new EditorGUILayout.HorizontalScope())
        {
            password=reveal?EditorGUILayout.TextField("Password",password):EditorGUILayout.PasswordField("Password",password);
            if(GUILayout.Button(reveal?"Hide":"Show",EditorStyles.miniButton,GUILayout.Width(50)))reveal=!reveal;
        }
        string problem=Check();
        GUILayout.Label(problem??"Ready • Authenticated, unencrypted. Trusted LAN or VPN only.",small);
        var bg=GUI.backgroundColor;
        GUI.backgroundColor=Accent;
        using(new EditorGUI.DisabledScope(problem!=null))
            if(GUILayout.Button(Full?(config.host?"Share project copy":"Download / resume"):(config.host?"Start host":"Join session"),GUILayout.Height(34)))
                Launch();
        GUI.backgroundColor=bg;
        if(Full)GUILayout.Label("Choose the same parent folder to reuse verified files and resume interrupted transfers. A new copy needs full disk space. Review it before opening.",small);
        if(Full && PavXProject.LastStats!=null)GUILayout.Label(PavXProject.LastStats,small);
        if(PavXProject.Folder!=null && GUILayout.Button("Show downloaded project"))EditorUtility.RevealInFinder(PavXProject.Folder);
        var recent=PavXLogManager.Logs.LastOrDefault();
        if(!string.IsNullOrEmpty(recent.msg))EditorGUILayout.HelpBox(recent.msg,recent.type==NetLogType.Error?MessageType.Error:MessageType.Info);
    }

    string Check()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return "Use Edit Mode.";
        if(config.port<1 || config.port>65535)return "Enter a port between 1 and 65535.";
        string ip=config.ip?.Trim()??"";
        if(!config.host && ip!="localhost" && (ip.Split('.').Length!=4 || !IPAddress.TryParse(ip,out var address) ||
            address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork))return "Enter a host IPv4 address.";
        if(!Full && (string.IsNullOrWhiteSpace(config.nickname) || config.nickname.Length>30))return "Use a nickname of 1–30 characters.";
        if(string.IsNullOrWhiteSpace(password) || password.Length<12)return "Use a unique session password of at least 12 characters.";
        return null;
    }
    void Launch()
    {
        GUI.FocusControl(null);
        reveal=false;
        if(dirty && !Save())return;
        try
        {
            error="";
            string ip=config.ip?.Trim()??"";
            if(Full){PavXProject.Start(config.host,ip,config.port,password);return;}
            if((config.mode==PavXMode.SceneAssets || config.allowScripts) &&
                !EditorUtility.DisplayDialog("Trust this team?","Enabled options allow remote asset imports or updates to installed scripts. Only connect to trusted participants.","Continue","Cancel"))return;
            PavXAssets.Enabled=config.mode==PavXMode.SceneAssets;
            PavXGuard.AllowScripts=config.allowScripts;
            PavXGuard.GuestsReadOnly=config.viewers;
            if(config.host)Core.StartHost(config.port,password,config.nickname,config.userColor,config.maxPlayers,config.syncInterval);
            else Core.Connect(ip,config.port,password,config.nickname,config.userColor,config.syncInterval);
        }
        catch(Exception ex){Report(ex);}
    }

    void Dashboard()
    {
        using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            GUILayout.Label(PavXProject.Active?Modes[2]:PavXAssets.Enabled?Modes[1]:Modes[0],section);
            if(PavXProject.Active)
            {
                EditorGUILayout.LabelField(PavXProject.Status,EditorStyles.wordWrappedLabel);
                EditorGUI.ProgressBar(GUILayoutUtility.GetRect(1,22),PavXProject.Progress,PavXProject.Details);
                GUILayout.Label(PavXProject.Stats,small);
                return;
            }
            EditorGUILayout.LabelField("State",Core.IsServer?"Hosting":PavXRecovery.Status);
            EditorGUILayout.LabelField("UDP port",Core.Manager.LocalPort.ToString());
            EditorGUILayout.LabelField("Scene objects",PavXHierarchyManager.Count.ToString("N0"));
            if(PavXAssets.Enabled)
            {
                EditorGUILayout.LabelField("Imported", $"{PavXAssets.Imported} files • {PavXAssets.ReceivedBytes/1048576d:N1} MiB");
                EditorGUILayout.LabelField("Transfers", $"{PavXAssets.Receiving} incoming • {PavXAssets.Queued} queued");
            }
        }
        if(Core.Ready && GUILayout.Button("Back up scene now"))PavXRecovery.SaveNow();
        if(GUILayout.Button("Show backups"))PavXRecovery.Show();
        GUILayout.Space(6);
        GUILayout.Label("Recent activity",section);
        foreach(var entry in PavXLogManager.Logs.Reverse().Take(5))GUILayout.Label(entry.time+"  "+entry.msg,EditorStyles.wordWrappedLabel);
    }

    void People()
    {
        if(Core.Peers.Count==0){EditorGUILayout.HelpBox("No live scene peers connected.",MessageType.Info);return;}
        foreach(var person in Core.Peers.Values.ToArray())
        {
            int id=person.PeerId;
            using var card=new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            EditorGUILayout.LabelField(person.Info.Nick+(person.Info.IsActive?"":" • Away"),Core.Manager.GetPeerById(id)?.Ping+" ms");
            using var row=new EditorGUILayout.HorizontalScope();
            if(GUILayout.Button(Core.FollowId==id?"Stop following":"Follow"))Core.FollowId=Core.FollowId==id?-2:id;
            if(!Core.IsServer)continue;
            bool viewer=PavXGuard.ReadOnly.Contains(id);
            if(GUILayout.Button(viewer?"Allow edits":"Make viewer"))
            {
                if(viewer)PavXGuard.ReadOnly.Remove(id);
                else {PavXGuard.ReadOnly.Add(id);PavXSession.Select(id,Array.Empty<string>());}
            }
            if(GUILayout.Button("Kick",GUILayout.Width(55)) && EditorUtility.DisplayDialog("Disconnect guest?",person.Info.Nick,"Kick","Cancel"))Core.KickPeer(id);
        }
    }
    void Activity()
    {
        filter=EditorGUILayout.TextField(filter,EditorStyles.toolbarSearchField);
        using(new EditorGUILayout.HorizontalScope())
        {
            warnings=GUILayout.Toggle(warnings,"Warnings & errors");
            if(GUILayout.Button("Copy",GUILayout.Width(56)))EditorGUIUtility.systemCopyBuffer=string.Join("\n",PavXLogManager.Logs.Select(l=>$"[{l.time}] [{l.type}] {l.msg}"));
            if(GUILayout.Button("Clear",GUILayout.Width(56)))PavXLogManager.Clear();
        }
        using var view=new EditorGUILayout.ScrollViewScope(logs);
        logs=view.scrollPosition;
        foreach(var l in PavXLogManager.Logs)
        {
            if(warnings && l.type!=NetLogType.Warning && l.type!=NetLogType.Error)continue;
            if(l.msg.IndexOf(filter,StringComparison.OrdinalIgnoreCase)<0)continue;
            using var row=new EditorGUILayout.HorizontalScope();
            ColorUtility.TryParseHtmlString(PavXLogManager.GetLogColor(l.type),out var color);
            EditorGUI.DrawRect(GUILayoutUtility.GetRect(3,16,GUILayout.Width(3)),color);
            GUILayout.Label(l.time,EditorStyles.miniLabel,GUILayout.Width(58));
            GUILayout.Label(l.msg,EditorStyles.wordWrappedLabel);
        }
    }
}
#endif
