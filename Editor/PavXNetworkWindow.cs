#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine.UIElements;
using System.Linq;
using System.Net;
using UnityEditor;
using UnityEngine;
using Core=PavXNetworkCore;

public class PavXNetworkWindow : EditorWindow
{
    const string Last="PavX.Network.LastProfile.";
    static readonly string[] Modes={"Scene Only","Collaborative Project"};
    [NonSerialized] PavXConfigData config;
    [NonSerialized] string password="";
    string profile, feedback="", error="";
    bool dirty, logsDirty=true;
    enum Tab { Session, People, Project, Chat, Tools }
    Tab tab;
    bool openSecondEditor;
    double saveAfter, paintAt;
    readonly List<PavXLogData> rows = new();
    static readonly string[] pages = { "session", "people", "project", "chat", "tools" };
    VisualElement shell;
    ListView logs;
    T Q<T>(string name) where T:VisualElement => shell.Q<T>(name);
    void Button(string name, Action click) => Q<Button>(name).clicked += click;
    void Label(string name, string value) => Q<Label>(name).text=value;
    void Visible(string name,bool value) => shell.Q(name).style.display=value?DisplayStyle.Flex:DisplayStyle.None;
    void Bind<T>(string name, Action<T> change)
    {
        ((INotifyValueChanged<T>)shell.Q(name)).RegisterValueChangedCallback(evt=>{
            change(evt.newValue);
            Changed();
        });
    }
    void Set<T>(string name,T value) => ((INotifyValueChanged<T>)shell.Q(name)).SetValueWithoutNotify(value);
    void Changed()
    {
        dirty=true;
        saveAfter=EditorApplication.timeSinceStartup+.65;
        Refresh();
    }
    static bool Running => Core.Manager?.IsRunning==true;
    static bool Busy => Running || PavXProject.Active;
    string ProfileKey => Last+Application.dataPath;
    bool Collaborative => config.mode==PavXMode.CollaborativeProject;

    [MenuItem("PavX/Network Control",false,0)]
    public static void ShowWindow() => GetWindow<PavXNetworkWindow>("PavX Network");

    public static void ShowTest()
    {
        var window=GetWindow<PavXNetworkWindow>("PavX Network");
        window.ShowSecondEditor();
    }

    void ShowSecondEditor()
    {
        tab=Tab.Tools;
        openSecondEditor=true;
        if(shell!=null)Refresh();
    }

    const string QuickTestMenu = "PavX/Host + Open Second Editor";

    [MenuItem(QuickTestMenu, true)]
    static bool CanQuickTest() => !PavXLocalTest.IsClient && !Busy &&
        !PavXLocalTest.Copying && !PavXLocalTest.Running &&
        !EditorApplication.isPlayingOrWillChangePlaymode &&
        !EditorApplication.isCompiling && !EditorApplication.isUpdating;

    [MenuItem(QuickTestMenu,false,1)]
    static void QuickTest()
    {
        var window=GetWindow<PavXNetworkWindow>("PavX Network");
        window.ShowSecondEditor();
        window.OpenClient(true);
    }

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
        PavXVoice.EndSetup();
        shell=null;
        PavXLogManager.OnLogAdded-=OnLog;
        if(dirty)Save();
    }
    void OnLog() => logsDirty=true;
    void Update()
    {
        double now=EditorApplication.timeSinceStartup;
        if(dirty && now>=saveAfter) Save();
        if(shell!=null && now>=paintAt)
        {
            paintAt=now+.35;
            Refresh();
        }
    }
    void CreateGUI()
    {
        var root=rootVisualElement;
        root.Clear();
        var path=AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this));
        var layout=AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Path.ChangeExtension(path,"uxml"));
        var style=AssetDatabase.LoadAssetAtPath<StyleSheet>(Path.ChangeExtension(path,"uss"));
        if(!layout || !style)
        {
            root.Add(new HelpBox("Reimport the PavX Network UXML and USS files.",HelpBoxMessageType.Error));
            return;
        }
        layout.CloneTree(root);
        shell=root.Q("shell");
        shell.styleSheets.Add(style);
        shell.RegisterCallback<GeometryChangedEvent>(evt=>shell.EnableInClassList("narrow",evt.newRect.width<390));
        for(int i=0;i<pages.Length;i++)
        {
            var target=(Tab)i;
            Button(pages[i],()=>{if(target!=Tab.Chat)PavXVoice.EndSetup();tab=target;Refresh();});
        }
        Q<DropdownField>("profile").RegisterValueChangedCallback(e=>{Load(e.newValue);Populate();});
        PavXChat.Bind(shell);
        PavXLivePreview.Bind(shell.Q("previewSettings"));
        Button("cancelScene",PavXSnapshotTcp.Cancel);
        Button("save",()=>{Save();Refresh();});
        Button("saveAs",SaveAs);
        Button("reload",()=>{Load(profile);Populate();});
        Button("restore",()=>{
            if(EditorUtility.DisplayDialog("Restore previous save?","Replace current settings with the previous version?","Restore","Cancel"))
            {Load(profile,true);Populate();}
        });
        Button("folder",()=>{
            try {Directory.CreateDirectory(PavXProfiles.Folder);EditorUtility.RevealInFinder(PavXProfiles.Folder);}
            catch(Exception e){Report(e);}
        });
        Button("host",()=>{config.host=true;Changed();});
        Button("join",()=>{config.host=false;Changed();});
        Bind<string>("ip",x=>config.ip=x);
        Bind<int>("port",x=>config.port=x);
        Q<DropdownField>("mode").choices=Modes.ToList();
        Q<DropdownField>("testMode").choices=Modes.ToList();
        void SelectMode(string value)
        {
            int index=Array.IndexOf(Modes,value);
            if(index<0)return;
            config.mode=(PavXMode)index;
            Set("mode",value);
            Set("testMode",value);
        }
        Bind<string>("mode",SelectMode);
        Bind<string>("testMode",SelectMode);
        Bind<string>("nick",x=>config.nickname=x);
        Bind<Color>("color",x=>config.userColor=x);
        Bind<int>("interval",x=>config.syncInterval=x);
        Bind<int>("maximum",x=>config.maxPlayers=x);
        Bind<bool>("viewers",x=>config.viewers=x);
        PavXTeamWindow projectPanel=null;
        var projectUI=new IMGUIContainer(()=> (projectPanel??=new PavXTeamWindow()).Draw());
        projectUI.style.height=340;
        shell.Q("history").Add(projectUI);
        shell.Q("projectPage").RegisterCallback<GeometryChangedEvent>(evt=>
            projectUI.style.height=Mathf.Max(300,evt.newRect.height-88));
        Q<Foldout>("activity").RegisterValueChangedCallback(e=>{if(e.newValue)RefreshLogs();});
        void Group(string panel,string title,params (string name,Action run)[] actions)
        {
            var card=new Foldout{text=title,value=false};
            card.AddToClassList("category");
            foreach(var action in actions)
            {
                var button=new Button(action.run){text=action.name};
                if(action.run==(Action)PavXStrip.Clean)button.name="cleanLegacy";
                card.Add(button);
            }
            shell.Q(panel).Add(card);
        }
        Group("fileTools","Selected project file",
            ("Lock file",PavXCollab.Lock),("Unlock file",PavXCollab.Unlock),
            ("Toggle shared field editing (host)",PavXCollab.Toggle));
        Group("toolGroups","Selected prefab instance",
            ("Apply all (host)",PavXPrefabs.Apply),("Revert all",PavXPrefabs.Revert),
            ("Unpack outermost",PavXPrefabs.Unpack),("Unpack completely",PavXPrefabs.Flatten));
        Group("toolGroups","Session",
            ("Audit Selected Inspector",PavXInspectorAudit.Audit),("Resync clients (host)",PavXPrefabs.Resync));
        Group("toolGroups","Recovery",
            ("Review scene copies",PavXCrashRecovery.ShowCopies),("Save copy now",PavXRecovery.SaveNow),("Show backups",PavXRecovery.Show),
            ("Open backup as new scene",PavXRecovery.Restore));
        Group("toolGroups","Advanced",("Remove Legacy Identities from Open Scenes",PavXStrip.Clean));

        Q<TextField>("password").RegisterValueChangedCallback(evt=>{password=evt.newValue;Refresh();});
        Button("reveal",()=>Mask(!Q<TextField>("password").isPasswordField));
        Button("launch",()=>{if(!Busy && !PavXLocalTest.Copying && Check()==null) Launch();Refresh();});
        Button("projectCopy",()=>{if(!Busy && !PavXLocalTest.Copying && Check(true)==null) Launch(true);Refresh();});
        Button("quickTest",QuickTest);
        Button("localLaunch",()=>OpenClient(true));
        Button("openOnly",()=>OpenClient(false));
        Button("cancelCopy",PavXLocalTest.Cancel);
        Button("showClient",()=>EditorUtility.RevealInFinder(PavXLocalTest.Folder));
        Button("newClient",()=>{
            try {error="";PavXLocalTest.ChooseNew();}
            catch(Exception e){Report(e);}
            Refresh();
        });
        Q<Label>("clientPath").enableRichText=false;
        Q<Label>("testStatus").enableRichText=false;
        Button("downloaded",()=>EditorUtility.RevealInFinder(PavXProject.Folder));
        Button("stop",()=>{
            if(PavXProject.Active) PavXProject.Stop(); else Core.Stop();
            tab=Tab.Session;
            Refresh();
        });
        Button("backup",PavXRecovery.SaveNow);
        Button("show",PavXRecovery.Show);
        Button("scan",()=>{PavXHealth.Scan();Refresh();});
        Button("repair",PavXHealth.RequestReload);
        logs=Q<ListView>("logs");
        logs.virtualizationMethod=CollectionVirtualizationMethod.DynamicHeight;
        logs.makeItem=()=>{
            var line=new Label{enableRichText=false};
            line.AddToClassList("wrap");
            line.AddManipulator(new ContextualMenuManipulator(e=>e.menu.AppendAction("Copy entry",_=>EditorGUIUtility.systemCopyBuffer=line.text)));
            return line;
        };
        logs.bindItem=(element,i)=>{
            var l=rows[i];
            var line=(Label)element;
            line.text=Format(l);
            ColorUtility.TryParseHtmlString(PavXLogManager.GetLogColor(l.type),out var color);
            line.style.color=EditorGUIUtility.isProSkin?color:color*.58f+new Color(0,0,0,.42f);
        };
        logs.selectionType=SelectionType.None;
        logs.itemsSource=rows;
        Q<TextField>("search").RegisterValueChangedCallback(_=>logsDirty=true);
        Q<Toggle>("warnings").RegisterValueChangedCallback(_=>logsDirty=true);
        Button("copy",()=>{RefreshLogs();EditorGUIUtility.systemCopyBuffer=string.Join("\n",rows.Select(Format));});
        Button("clear",PavXLogManager.Clear);
        Q<Label>("recent").enableRichText=Q<Label>("report").enableRichText=false;
        Populate();
    }

    static string Format(PavXLogData l) => $"[{l.time}] [{l.type}] {l.msg}";
    void RefreshLogs()
    {
        if(!logsDirty)return;
        logsDirty=false;
        var filter=Q<TextField>("search").value??"";
        bool warnings=Q<Toggle>("warnings").value;
        rows.Clear();
        foreach(var l in PavXLogManager.Logs)
        {
            if(warnings && l.type!=NetLogType.Warning && l.type!=NetLogType.Error)continue;
            if(l.msg.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0)rows.Add(l);
        }
        logs.RefreshItems();
        if(rows.Count>0)logs.ScrollToItem(-1);
    }
    void Mask(bool mask)
    {
        Q<TextField>("password").isPasswordField=mask;
        Q<Button>("reveal").text=mask?"Show":"Hide";
    }
    void SaveAs()
    {
        string name=Q<TextField>("draft").value?.Trim();
        if(!PavXProfiles.Valid(name))error="Use letters, numbers, spaces, underscores or hyphens.";
        else if(File.Exists(Path.Combine(PavXProfiles.Folder,name+".json")))error="Profile already exists.";
        else
        {
            var old=profile;profile=name;
            if(Save()){Set("draft","");Populate();}else profile=old;
        }
        Refresh();
    }
    void Populate()
    {
        try
        {
            Directory.CreateDirectory(PavXProfiles.Folder);
            Q<DropdownField>("profile").choices=Directory.GetFiles(PavXProfiles.Folder,"*.json")
                .Select(Path.GetFileNameWithoutExtension).Where(PavXProfiles.Valid).Append(profile).Distinct().OrderBy(x=>x).ToList();
        }
        catch(Exception ex){Report(ex);}
        Set("profile",profile);
        Set("ip",config.ip);
        Set("port",config.port);
        Set("mode",Modes[(int)config.mode]);
        Set("testMode",Modes[(int)config.mode]);
        Set("nick",config.nickname);
        Set("color",config.userColor);
        Set("interval",config.syncInterval);
        Set("maximum",config.maxPlayers);
        Set("viewers",config.viewers);
        Set("password",password);
        Mask(true);
        Refresh();
    }
    void OpenClient(bool connect)
    {
        try
        {
            error="";
            // The menu can open a new window before Unity builds its visual tree.
            PavXLocalTest.Start(connect,Collaborative);
        }
        catch(Exception e){Report(e);}
        if(shell!=null) Refresh();
    }

    void TestPage()
    {
        bool client=PavXLocalTest.IsClient, copying=PavXLocalTest.Copying;
        bool exists=Directory.Exists(PavXLocalTest.Folder);
        bool ready=!Busy && !copying && !PavXLocalTest.Running && !EditorApplication.isPlayingOrWillChangePlaymode;
        Label("testIntro",client ? "This is the independent client. Manage local tests from the original project." :
            "Run two full Unity Editors side by side in Edit Mode. The second project keeps its own assets, settings and Library.");
        Label("clientLabel",client ? "This client" : exists ? "Existing copy" : "New client");
        Label("clientPath",PavXLocalTest.Folder);
        Label("clientHint",exists ? "Local files are kept. External packages can still be shared." :
            "First launch copies saved files and imports them. Allow extra disk space for the new Library.");
        Visible("newClient",!client && ready);
        Visible("showClient",exists);
        Visible("testControls",!client && !copying && !Busy && !PavXLocalTest.Running);
        shell.Q("testControls").SetEnabled(ready);
        Visible("cancelCopy",copying);
        Visible("testProgress",copying);
        if(copying)
        {
            var progress=Q<ProgressBar>("testProgress");
            progress.value=PavXLocalTest.Progress;
            progress.title=progress.value.ToString("P0");
        }
        string message=PavXLocalTest.Status;
        if(!client && Busy && !PavXLocalTest.LocalSession) message="Stop the current session or transfer before launching a local test.";
        Label("testStatus",message);
    }

    void Refresh()
    {
        bool busy=Busy, transfer=PavXProject.Active;
        Label("status",PavXPresence.Status);
        Visible("encrypted",!PavXLocalTest.Copying && (Core.Ready || PavXProject.Authenticated));
        Visible("sceneTransfer",PavXSnapshotTcp.Active);
        if(PavXSnapshotTcp.Active)
        {
            var bar=Q<ProgressBar>("sceneProgress");
            bar.value=PavXSnapshotTcp.Progress;
            bar.title=$"{PavXSnapshotTcp.Status} {bar.value:P0}";
            Visible("cancelScene",PavXSnapshotTcp.CanCancel);
        }
        Q<Label>("status").EnableInClassList("connected",busy);
        Q<Button>("people").text="People "+PavXPresence.Count;
        for(int i=0;i<pages.Length;i++)
        {
            Q<Button>(pages[i]).EnableInClassList("active",tab==(Tab)i);
            Visible(pages[i]+"Page",tab==(Tab)i);
        }
        Visible("error",!string.IsNullOrEmpty(error));
        Label("error",error);
        Visible("stop",busy);
        Q<Button>("stop").text=transfer?"Stop transfer":Core.IsServer?"End session":"Disconnect";
        PavXChat.Refresh(shell,tab==Tab.Chat);
        switch(tab)
        {
            case Tab.Chat:
                return;
            case Tab.Tools:
                if(openSecondEditor)
                {
                    openSecondEditor=false;
                    Q<Foldout>("secondEditor").value=true;
                    Q<ScrollView>("toolsPage").scrollOffset=Vector2.zero;
                }
                Q<Button>("cleanLegacy").SetEnabled(PavXStrip.CanClean());
                TestPage();
                Label("report",PavXHealth.Report);
                Visible("repair",Core.Ready && !Core.IsServer);
                Q<Button>("scan").SetEnabled(!busy||Core.Ready);
                return;
            case Tab.Project:
                bool active=!transfer && Core.Ready && PavXTeam.Enabled;
                Visible("assetHint",!active);
                Visible("fileTools",active);
                if(Q<Foldout>("assets").value)PavXAssets.RenderLive(shell.Q("liveList"),active);
                return;
            case Tab.People:
                Visible("workspaceGroup",Core.Ready);
                PavXContexts.Render(shell.Q("workspaces"));
                PavXPresence.Roster(shell.Q("roster"));
                return;
        }
        if(Q<Foldout>("activity").value)RefreshLogs();
        Label("teamStatus",PavXTeam.Status);
        Visible("setup",!busy);
        Visible("dashboard",busy);
        Label("recent",string.Join("\n",PavXLogManager.Logs.Reverse().Take(busy?5:1).Select(l=>l.time+"   "+l.msg)));
        if(!busy)
        {
            bool host=config.host;
            Label("saved",dirty?"Unsaved":feedback);
            Q<Button>("host").EnableInClassList("active",host);
            Q<Button>("join").EnableInClassList("active",!host);
            Visible("ip",!host);
            Visible("mode",host);
            Q<IntegerField>("port").label=host?"Port":"Host port";
            Label("description",!host?"The host chooses the mode. Review permissions before joining.":
                Collaborative?"Sync saved project files, auto-save supported assets and edit installed MonoBehaviour fields. Changes are recorded locally.":
                "Live scene edits over UDP. Use matching local assets, scripts and layers.");
            Visible("guests",host);
            string issue=Check();
            Label("check",issue??"Ready to connect");
            var launch=Q<Button>("launch");
            launch.SetEnabled(issue==null && !PavXLocalTest.Copying);
            launch.text=host?"Start host":"Join session";
            Visible("quickTest",host && !PavXLocalTest.IsClient);
            Q<Button>("quickTest").SetEnabled(CanQuickTest());
            var copy=Q<Button>("projectCopy");
            copy.text=host?"Share Project Copy":"Download Project";
            copy.SetEnabled(Check(true)==null && !PavXLocalTest.Copying);
            copy.tooltip="One-time TCP transfer of saved files, including code and settings. Uses the same port and password.";
            Label("transferHint",PavXProject.LastStats??"");
            Visible("transferHint",!string.IsNullOrEmpty(PavXProject.LastStats));
            Visible("downloaded",PavXProject.Folder!=null);
            return;
        }
        Label("modeTitle",transfer?"Project Copy":!Core.IsServer && Core.Peers.Count==0?"Connecting…":
            $"{Modes[PavXTeam.Enabled?1:0]}   ·   {Core.SyncIntervalMs} ms   ·   Scripts {(PavXGuard.AllowScripts?"on":"off")}");
        Visible("backups",!transfer);
        Q<Button>("backup").SetEnabled(Core.Ready);
        Visible("progress",transfer);
        if(transfer)
        {
            Label("details",PavXProject.Status);
            var progress=Q<ProgressBar>("progress");
            progress.value=PavXProject.Progress;
            progress.title=PavXProject.Details;
            Label("stats",PavXProject.Stats);
        }
        else
        {
            Label("details",$"{(Core.IsServer?"Hosting":PavXRecovery.Status)}   ·   {(PavXTeam.Enabled && Core.IsServer?"UDP + TCP":"UDP")} {Core.Manager.LocalPort}\n{PavXHierarchyManager.Count:N0} scene objects{PavXTerrain.Status}");
            Label("stats",PavXTeam.Enabled?PavXTeam.Stats:"Local assets only");
        }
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
            password="";dirty=false;error="";
            EditorPrefs.SetString(ProfileKey,name);
            feedback=backup?"Restoring backup":"Autosave on";
            if(backup){dirty=true;saveAfter=EditorApplication.timeSinceStartup+.65;}
        }
        catch(Exception ex){Report(ex);}
    }
    string Check(bool copy=false)
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)return "Use Edit Mode.";
        if(config.port<1 || config.port>65535)return "Enter a port between 1 and 65535.";
        string ip=config.ip?.Trim()??"";
        if(!config.host && ip!="localhost" && (ip.Split('.').Length!=4 || !IPAddress.TryParse(ip,out var address) ||
            address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork))return "Enter a host IPv4 address.";
        if(!copy && (string.IsNullOrWhiteSpace(config.nickname) || config.nickname.Length>30))return "Use a nickname of 1–30 characters.";
        if(string.IsNullOrWhiteSpace(password) || password.Length<12)return "Use a unique session password of at least 12 characters.";
        return null;
    }
    void Launch(bool copy=false)
    {
        Mask(true);
        if(dirty && !Save())return;
        try
        {
            error="";
            string ip=config.ip?.Trim()??"";
            if(copy){PavXProject.Start(config.host,ip,config.port,password);return;}
            if(!config.host){Core.Connect(ip,config.port,password,config.nickname,config.userColor);return;}
            if(Collaborative && !EditorUtility.DisplayDialog("Start Collaborative Project?",PavXTeam.Warning+
                "\nSupported assets auto-save. Editors can change installed MonoBehaviour fields. Back up your project first.","Start host","Cancel"))return;
            PavXTeam.Configure(Collaborative);
            PavXGuard.GuestsReadOnly=config.viewers;
            Core.StartHost(config.port,password,config.nickname,config.userColor,config.maxPlayers,config.syncInterval);

        }
        catch(Exception ex){Report(ex);}
    }

}
#endif
