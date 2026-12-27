#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using System.Text;
using System.IO;
using System.Net;

public class PavXNetworkWindow : EditorWindow
{
    private string _ip = "127.0.0.1";
    private int _port = 9050;
    private string _password = "";
    private string _nickname = "Developer";
    private Color _userColor = Color.cyan;
    private int _maxPlayers = 10;
    private int _syncInterval = 15;
    private bool _debugMode = false;
    private bool _showSettings = true;
    
    private string _configName = "default";
    private string _configStatus = "Ready";

    private Vector2 _scrollPos;
    private int _lastLogCount;
    
    private GUIStyle _logAreaStyle;
    private GUIStyle _logTextStyle;

    [MenuItem("PavX/Network Control")]
    public static void ShowWindow() => GetWindow<PavXNetworkWindow>("Network Console");

    private void OnEnable()
    {
        PavXLogManager.OnLogAdded -= Repaint;
        PavXLogManager.OnLogAdded += Repaint;
    }

    private void OnDisable()
    {
        PavXLogManager.OnLogAdded -= Repaint;
    }

    private void OnGUI()
    {
        InitStyles();

        EditorGUILayout.BeginVertical();
        GUILayout.Space(10);

        DrawHeader();

        EditorGUILayout.BeginVertical(EditorStyles.inspectorDefaultMargins);
        
        DrawConfigSystem();
        GUILayout.Space(5);
        
        DrawConnectionFields();
        DrawSettings();
        DrawSceneTools();
        DrawButtons();

        if (PavXNetworkCore.Manager != null && PavXNetworkCore.Manager.IsRunning)
        {
            DrawPeerList();
        }

        if (_debugMode) DrawDebugInfo();

        DrawLogs();
        EditorGUILayout.EndVertical();

        EditorGUILayout.EndVertical();
    }
    
    private void DrawConfigSystem()
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
    
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("CONFIGURATION (Windows Only)", EditorStyles.miniBoldLabel);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("📁 Open Folder", EditorStyles.miniButton, GUILayout.Width(100))) 
            OpenConfigFolder();
        EditorGUILayout.EndHorizontal();
    
        EditorGUILayout.BeginHorizontal();
        _configName = EditorGUILayout.TextField("Name:", _configName);
        GUILayout.Label(".json", EditorStyles.miniLabel, GUILayout.Width(30));
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("SAVE CONFIG")) SaveConfig();
        if (GUILayout.Button("LOAD CONFIG")) LoadConfig();
        EditorGUILayout.EndHorizontal();

        GUI.enabled = false;
        EditorGUILayout.LabelField($"Status: {_configStatus}", EditorStyles.miniLabel);
        GUI.enabled = true;

        EditorGUILayout.EndVertical();
    }
    
    private void OpenConfigFolder()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PavXEngine", "Configs");
    
        if (!Directory.Exists(path))
            Directory.CreateDirectory(path);
        
        System.Diagnostics.Process.Start("explorer.exe", path.Replace("/", "\\"));
    }

    private void SaveConfig()
    {
        try
        {
            string path = GetConfigPath();
            var data = new PavXConfigData
            {
                ip = _ip,
                port = _port,
                password = "",
                nickname = _nickname,
                userColor = _userColor,
                maxPlayers = _maxPlayers,
                syncInterval = _syncInterval,
            };

            string json = JsonUtility.ToJson(data, true);
            File.WriteAllText(path, json);
            _configStatus = $"Saved to AppData at {DateTime.Now.ToShortTimeString()}";
            Debug.Log($"[PavX] Config saved: {path}");
        }
        catch (Exception e)
        {
            _configStatus = "Save Error!";
            Debug.LogError($"[PavX] Failed to save config: {e.Message}");
        }
    }

    private void LoadConfig()
    {
        try
        {
            string path = GetConfigPath();
            if (!File.Exists(path))
            {
                _configStatus = "File not found!";
                return;
            }

            string json = File.ReadAllText(path);
            var data = JsonUtility.FromJson<PavXConfigData>(json);
            
            _ip = data.ip;
            _port = data.port;
            _password = "";
            _nickname = data.nickname;
            _userColor = data.userColor;
            _maxPlayers = data.maxPlayers;
            _syncInterval = data.syncInterval;

            _configStatus = "Loaded successfully";
            Repaint();
        }
        catch (Exception e)
        {
            _configStatus = "Load Error!";
            Debug.LogError($"[PavX] Failed to load config: {e.Message}");
        }
    }

    private string GetConfigPath()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string folder = Path.Combine(root, "PavXEngine", "Configs");
        
        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        if(!System.Text.RegularExpressions.Regex.IsMatch(_configName??"", @"^[\w -]{1,60}$"))throw new ArgumentException("Invalid profile name");
        return Path.Combine(folder, $"{_configName}.json");
    }

    private void DrawSceneTools()
    {
        var config = PavXConfig.FindConfig();
        if (config == null) return;

        string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (!config.IsSceneSupported(sceneName)) return;
        
        GUILayout.Space(10);
    }

    

    private void InitStyles()
    {
        if (_logAreaStyle == null)
        {
            _logAreaStyle = new GUIStyle(EditorStyles.helpBox);
            _logAreaStyle.normal.background = MakeTex(2, 2, new Color(0.12f, 0.12f, 0.12f, 1f));
            _logAreaStyle.padding = new RectOffset(10, 10, 10, 10);
        }

        if (_logTextStyle == null)
        {
            _logTextStyle = new GUIStyle(EditorStyles.label);
            _logTextStyle.richText = true;
            _logTextStyle.fontSize = 11;
            _logTextStyle.wordWrap = true;
        }
    }

    private void DrawHeader()
    {
        EditorGUILayout.BeginHorizontal();
        GUILayout.Space(15);
        GUI.color = Color.cyan;
        GUILayout.Label("PAVX NETWORK ENGINE", EditorStyles.boldLabel);
        GUI.color = Color.white;
        EditorGUILayout.EndHorizontal();
        
        Rect rect = GUILayoutUtility.GetRect(10, 2);
        EditorGUI.DrawRect(rect, new Color(0.3f, 0.3f, 0.3f, 1f));
        GUILayout.Space(10);
    }

    private void DrawConnectionFields()
    {
        float labelWidth = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 80;

        EditorGUILayout.BeginHorizontal();
        _ip = EditorGUILayout.TextField("ADDRESS", _ip);
        GUILayout.Space(10);
        _port = EditorGUILayout.IntField("PORT", _port, GUILayout.Width(130));
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        _password = EditorGUILayout.PasswordField("PASSWORD", _password);
        GUILayout.Space(10);
        _maxPlayers = EditorGUILayout.IntField("MAX PEERS", _maxPlayers, GUILayout.Width(130));
        EditorGUILayout.EndHorizontal();
        
        EditorGUILayout.BeginHorizontal();
        _nickname = EditorGUILayout.TextField("NICKNAME", _nickname);
        GUILayout.Space(5);
        EditorGUILayout.LabelField("YOUR COLOR", GUILayout.Width(80));
        _userColor = EditorGUILayout.ColorField(GUIContent.none, _userColor, false, false, false, GUILayout.Width(50));
        EditorGUILayout.EndHorizontal();

        GUILayout.Space(5);
        
        EditorGUIUtility.labelWidth = labelWidth;
    }

    private void DrawSettings()
    {
        GUILayout.Space(5);
        _showSettings = EditorGUILayout.Foldout(_showSettings, "ENGINE SETTINGS", true);
        if (_showSettings)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 140;

            EditorGUILayout.BeginHorizontal();
            _syncInterval = EditorGUILayout.IntSlider("Sync Interval (ms)", _syncInterval, 5, 100);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            _debugMode = EditorGUILayout.Toggle("Show Network Stats", _debugMode);
            EditorGUILayout.EndHorizontal();

            using(new EditorGUI.DisabledScope(PavXNetworkCore.Manager!=null && PavXNetworkCore.Manager.IsRunning))
            {
                PavXAssets.Enabled=EditorGUILayout.ToggleLeft("Share & import scene assets (trusted team only)",PavXAssets.Enabled);
                PavXGuard.AllowScripts=EditorGUILayout.ToggleLeft("Allow changes to project MonoBehaviours (trusted team)",PavXGuard.AllowScripts);
                PavXGuard.GuestsReadOnly=EditorGUILayout.ToggleLeft("New guests are read-only",PavXGuard.GuestsReadOnly);
            }
            EditorGUILayout.HelpBox("PavX 6 • "+PavXRecovery.Status+" • Use a unique secret (12+ characters). Traffic is authenticated, not encrypted.",MessageType.Info);
            EditorGUIUtility.labelWidth = labelWidth;
            EditorGUILayout.EndVertical();
        }
        GUILayout.Space(10);
    }

    private void DrawPeerList()
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        GUILayout.Label("CONNECTED PEERS", EditorStyles.miniBoldLabel);

        foreach (var peerData in PavXNetworkCore.Peers.Values)
        {
            EditorGUILayout.BeginHorizontal();
            var peer = PavXNetworkCore.Manager.GetPeerById(peerData.PeerId);
            int ping = peer != null ? peer.Ping : 0;
            GUIStyle pingStyle = new GUIStyle(EditorStyles.label);
            pingStyle.normal.textColor = ping < 50 ? Color.green : (ping < 150 ? Color.yellow : Color.red);
            string nick = peerData.Info.Nick;
            if (!peerData.Info.IsActive) { nick += " [AFK]"; GUI.contentColor = new Color(1, 1, 1, 0.5f); }
            GUILayout.Label($"{nick}", GUILayout.Width(120));
            GUI.contentColor = Color.white;
            GUILayout.Label($"{ping}ms", pingStyle, GUILayout.Width(50));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(PavXNetworkCore.FollowId == peerData.PeerId ? "FOLLOWING" : "FOLLOW", EditorStyles.miniButtonLeft, GUILayout.Width(75)))
                PavXNetworkCore.FollowId = (PavXNetworkCore.FollowId == peerData.PeerId) ? -2 : peerData.PeerId;
            if(PavXNetworkCore.IsServer)
            {
                int id=peerData.PeerId;
                bool readOnly=PavXGuard.ReadOnly.Contains(id);
                if(GUILayout.Button(readOnly?"VIEWER":"EDITOR",EditorStyles.miniButton,GUILayout.Width(60)))
                {
                    if(readOnly) PavXGuard.ReadOnly.Remove(id);
                    else { PavXGuard.ReadOnly.Add(id); PavXSession.Select(id,Array.Empty<string>()); }
                }
            }
            if (PavXNetworkCore.IsServer && GUILayout.Button("KICK", EditorStyles.miniButtonRight, GUILayout.Width(45)))
                PavXNetworkCore.KickPeer(peerData.PeerId);
            EditorGUILayout.EndHorizontal();
        }
        if (PavXNetworkCore.Peers.Count == 0) GUILayout.Label("No peers connected.");
        EditorGUILayout.EndVertical();
        GUILayout.Space(10);
    }

    private void DrawDebugInfo()
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        GUILayout.Label("NETWORK STATS", EditorStyles.miniBoldLabel);
        if (PavXNetworkCore.Manager != null)
        {
            EditorGUILayout.LabelField("Engine Status:", PavXNetworkCore.Manager.IsRunning ? "Active" : "Offline");
            if (PavXNetworkCore.Manager.IsRunning)
            {
                EditorGUILayout.LabelField("Bound Port:", PavXNetworkCore.Manager.LocalPort.ToString());
                EditorGUILayout.LabelField("Active Peers:", $"{PavXNetworkCore.Manager.ConnectedPeersCount} / {_maxPlayers}");
            }
        }
        EditorGUILayout.EndVertical();
        GUILayout.Space(10);
    }

    private void DrawButtons()
    {
        EditorGUILayout.BeginHorizontal();
        if (PavXNetworkCore.Manager == null || !PavXNetworkCore.Manager.IsRunning)
        {
            GUI.backgroundColor = new Color(0.3f, 0.8f, 0.3f);
            
            if (GUILayout.Button("START HOST", GUILayout.Height(30))) 
                PavXNetworkCore.StartHost(_port, _password, _nickname, _userColor, _maxPlayers, _syncInterval);
            
            if (GUILayout.Button("JOIN PEER", GUILayout.Height(30))) 
            {
                if (IsValidIP(_ip) && _port > 0 && _port < 65535)
                {
                    PavXNetworkCore.Connect(_ip, _port, _password, _nickname, _userColor, _syncInterval);
                }
                else
                {
                    _configStatus = "Invalid IP or Port!";
                    EditorUtility.DisplayDialog("Network Error", "Please enter a valid IP address (e.g. 127.0.0.1) and port (1-65535)", "OK");
                }
            }
        }
        else
        {
            GUI.backgroundColor = new Color(0.8f, 0.2f, 0.2f);
            if (GUILayout.Button("TERMINATE SESSION", GUILayout.Height(30))) 
                PavXNetworkCore.Stop();
        }
        GUI.backgroundColor = Color.white;
        EditorGUILayout.EndHorizontal();
        GUILayout.Space(15);
    }
    
    private bool IsValidIP(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        if (ip.Trim().ToLower() == "localhost") return true;
    
        string[] parts = ip.Split('.');
        if (parts.Length != 4) return false;

        return IPAddress.TryParse(ip, out _);
    }

    private void DrawLogs()
    {
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("SESSION LOGS", EditorStyles.miniBoldLabel);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("COPY ALL", EditorStyles.miniButton, GUILayout.Width(75))) 
        {
            CopyLogsToClipboard();
        }
        if (GUILayout.Button("CLEAR", EditorStyles.miniButton, GUILayout.Width(60))) 
        { 
            PavXLogManager.Clear(); 
        }
        EditorGUILayout.EndHorizontal();

        if (PavXLogManager.Logs.Count > _lastLogCount) 
        { 
            _scrollPos.y = float.MaxValue; 
            _lastLogCount = PavXLogManager.Logs.Count; 
        }

        _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos, _logAreaStyle, GUILayout.ExpandHeight(true), GUILayout.MinHeight(200));
        
        foreach (var log in PavXLogManager.Logs)
        {
            string color = PavXLogManager.GetLogColor(log.type);
            GUILayout.Label($"<color=grey>[{log.time}]</color> <color={color}>{log.msg}</color>", _logTextStyle);
        }
    
        EditorGUILayout.EndScrollView();
    }

    private void CopyLogsToClipboard()
    {
        StringBuilder sb = new StringBuilder();
        foreach (var log in PavXLogManager.Logs) 
        {
            sb.AppendLine($"[{log.time}] [{log.type}] {log.msg}");
        }
        EditorGUIUtility.systemCopyBuffer = sb.ToString();
    }
    

    private Texture2D MakeTex(int width, int height, Color col)
    {
        Color[] pix = new Color[width * height];
        for (int i = 0; i < pix.Length; ++i) pix[i] = col;
        Texture2D result = new Texture2D(width, height);
        result.SetPixels(pix);
        result.Apply();
        return result;
    }
}
#endif
