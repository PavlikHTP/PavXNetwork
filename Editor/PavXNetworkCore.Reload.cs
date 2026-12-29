using System;
using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;

public static partial class PavXNetworkCore
{
    const string ReloadKey="PavX.ActiveSession.v15";
    static string address;
    static int connectPort;
    static bool loopback;
    [Serializable] sealed class Rejoin
    {
        public bool server,local,viewers;
        public string ip,secret,nick;
        public Color color;
        public int port,maximum,interval;
    }
    static void SuspendForReload()
    {
        try
        {
            if(!PavXTeam.Enabled || Manager==null || !Manager.IsRunning || EditorApplication.isPlayingOrWillChangePlaymode ||
                (!IsServer && Manager.ConnectedPeersCount==0 && !PavXSession.Loaded))return;
            foreach(var scene in PavXContexts.Scenes)
                if(scene.isDirty && !PavXRecovery.Backup(scene,"reload"))return;
            SessionState.SetString(ReloadKey,JsonUtility.ToJson(new Rejoin{
                server=IsServer,local=loopback,viewers=PavXGuard.GuestsReadOnly,
                ip=address,port=IsServer?Manager.LocalPort:connectPort,interval=SyncIntervalMs,
                maximum=MaxPeers,secret=SessionPassword,nick=LocalUser.Nick,
                color=new Color(LocalUser.R,LocalUser.G,LocalUser.B)}));
        }
        finally{Stop();}
    }

    static void ResumeAfterReload()
    {
        if(SessionState.GetString(ReloadKey,"")=="")return;
        double when=EditorApplication.timeSinceStartup+1;
        EditorApplication.update+=TryResume;
        void TryResume()
        {
            if(EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.timeSinceStartup<when)return;
            EditorApplication.update-=TryResume;
            string json=SessionState.GetString(ReloadKey,"");
            SessionState.EraseString(ReloadKey);
            if(json=="" || Manager!=null || PavXProject.Active || EditorApplication.isPlayingOrWillChangePlaymode)return;
            if(PrefabStageUtility.GetCurrentPrefabStage()!=null)
            {
                Debug.LogWarning("[PavX] Close Prefab Mode and reconnect after compilation.");
                return;
            }
            var p=JsonUtility.FromJson<Rejoin>(json);
            PavXTeam.Configure(true);
            PavXGuard.GuestsReadOnly=p.viewers;
            if(p.server)StartHost(p.port,p.secret,p.nick,p.color,p.maximum,p.interval,p.local);
            else JoinSavedScene(p.ip,p.port,p.secret,p.nick,p.color,p.local,true);
            Debug.Log("[PavX] Resuming Collaborative Project after assembly reload");
        }
    }
}
