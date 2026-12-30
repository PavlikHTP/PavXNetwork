#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Core=PavXNetworkCore;

public static partial class PavXAssets
{
    sealed class Shared
    {
        internal string path;
        internal DateTime written;
        internal PavXAssetSync.Handler handler;
        internal UnityEngine.Object[] objects;
        internal bool Dirty=>objects.Any(o=>o && EditorUtility.IsDirty(o));
    }
    static readonly Dictionary<string,Shared> shared=new();
    static readonly HashSet<string> pinned=new();
    static readonly Dictionary<string,string> lighting=new();
    static int revision;
    static double nextLive;
    static readonly HashSet<string> changedAssets=new();
    internal static void AssetChanged(ref ObjectChangeEventStream stream)
    {
        if(!PavXTeam.Enabled || !Core.Ready || Core.Peers.Count==0 ||
            (!Core.IsServer && PavXGuard.GuestsReadOnly))return;
        for(int i=0;i<stream.length;i++)
        {
            if(stream.GetEventType(i)!=ObjectChangeKind.ChangeAssetObjectProperties)continue;
            stream.GetChangeAssetObjectPropertiesEvent(i,out var change);
            var asset=EditorUtility.EntityIdToObject(change.entityId);
            if(!asset || !EditorUtility.IsPersistent(asset))continue;
            string path=AssetDatabase.GetAssetPath(asset);
            if(path.StartsWith("Assets/") && PavXAssetSync.Supports(path))
                changedAssets.Add(path);
        }
    }
    internal static void ClearLive()
    {
        changedAssets.Clear();shared.Clear();pinned.Clear();lighting.Clear();revision++;nextLive=0;
    }
    internal static void Reimported(string path)
    {
        if(PavXAssetSync.Source(path) || pinned.Contains(AssetDatabase.AssetPathToGUID(path)))
            changedAssets.Add(path);
    }

    static bool Track(string path,bool refresh=false)
    {
        var handler=PavXAssetSync.Resolve(path);
        if(handler==null)return false;
        string id=AssetDatabase.AssetPathToGUID(path);
        if(!ValidId(id))return false;
        if(!refresh && shared.ContainsKey(id))return true;
        var objects=handler.Strategy==PavXAssetSync.Mode.Native
            ?AssetDatabase.LoadAllAssetsAtPath(path):Array.Empty<UnityEngine.Object>();
        shared[id]=new Shared{path=path,handler=handler,written=File.GetLastWriteTimeUtc(path),objects=objects};
        revision++;
        return true;
    }
    static void ShareSelected()
    {
        if(!Core.IsServer || !Core.Ready || !PavXTeam.Enabled)
        {
            Debug.LogWarning("[PavX] Start a Collaborative Project session.");
            return;
        }
        foreach(string path in Selection.objects.Select(o=>AssetDatabase.GetAssetPath(o)).Distinct())
            if(!Share(path))Debug.LogWarning("[PavX] Unsupported live asset: "+path);
    }
    internal static bool Share(string path)
    {
        if(!Core.IsServer || !Core.Ready || PavXCollab.Locked(path) || PavXCollab.Editing(path))return false;
        if(!Track(path,true))return false;
        string id=AssetDatabase.AssetPathToGUID(path);
        if(shared[id].handler.Strategy==PavXAssetSync.Mode.Native)AssetDatabase.SaveAssetIfDirty(new GUID(id));
        pinned.Add(id);
        foreach(int actor in Core.Peers.Keys.ToArray())
            if(Core.Manager.GetPeerById(actor) is NetPeer peer)DescribeAsset(peer,id);
        return true;
    }
    static void DescribeAsset(NetPeer peer,string id)=>
        Core.SendToPeer(peer,new PavXContextMessage{Op="liveAsset",Text=id});
    internal static void Follow(string id)
    {
        if(Core.IsServer || !PavXTeam.Enabled || !ValidId(id))return;
        pinned.Add(id);
        string path=AssetDatabase.GUIDToAssetPath(id);
        if(!string.IsNullOrEmpty(path))Track(path,true);
    }
    internal static void DescribeLive(NetPeer peer)
    {
        if(!PavXTeam.Enabled || !Core.IsServer)return;
        foreach(string id in pinned)DescribeAsset(peer,id);
        UpdateLighting(peer);
    }

    static void UpdateLighting(NetPeer joining=null)
    {
        foreach(var scene in PavXContexts.Scenes)
        {
            var asset=Lightmapping.GetLightingSettingsForScene(scene);
            var key=PavXContexts.SceneKey(scene);
            string path=asset?AssetDatabase.GetAssetPath(asset):"";
            string id=string.IsNullOrEmpty(path)?"":AssetDatabase.AssetPathToGUID(path);
            bool known=lighting.TryGetValue(key,out var old);
            if(joining==null && known && old==id)continue;
            if(id!="" && !Track(path))continue;
            lighting[key]=id;
            if(id=="" && (!known || old==""))continue;
            foreach(int actor in Core.Peers.Keys.ToArray())
            {
                if(Core.Manager.GetPeerById(actor) is not NetPeer peer || (joining!=null && peer!=joining && old==id))continue;
                Core.SendToPeer(peer,new PavXContextMessage{Op="lighting",Key=key,Text=id});
            }
        }
    }
    internal static void SetLighting(string key,string id)
    {
        if(Core.IsServer || !PavXTeam.Enabled || (id!="" && !ValidId(id)))return;
        var scene=PavXContexts.SceneFor(key);
        if(!scene.IsValid() || !scene.isLoaded || !PavXContexts.Scenes.Contains(scene))return;
        var settings=id==""?null:AssetDatabase.LoadAssetAtPath<LightingSettings>(AssetDatabase.GUIDToAssetPath(id));
        if(id=="" || settings)Lightmapping.SetLightingSettingsForScene(scene,settings);
    }

    internal static void TickLive(double now)
    {
        if(!PavXTeam.Enabled || Core.Peers.Count==0 || (!Core.IsServer && PavXGuard.GuestsReadOnly) || now<nextLive || EditorApplication.isUpdating || EditorApplication.isCompiling)return;
        nextLive=now+.20;
        if(changedAssets.Count>0)
        {
            var pending=changedAssets.ToArray();
            changedAssets.Clear();
            foreach(string path in pending)
                if(File.Exists(path))Track(path,true);
        }
        if(Core.IsServer)UpdateLighting();
        foreach(var pair in shared.ToArray())
        {
            var item=pair.Value;
            try
            {
                if(PavXTeam.Ignored(item.path) || !File.Exists(item.path) || AssetDatabase.AssetPathToGUID(item.path)!=pair.Key)
                {
                    shared.Remove(pair.Key);pinned.Remove(pair.Key);revision++;continue;
                }
                if(PavXCollab.Locked(item.path) || PavXCollab.Editing(item.path))continue;
                bool dirty=item.Dirty;
                if(!dirty && File.GetLastWriteTimeUtc(item.path)==item.written)continue;
                if(dirty)AssetDatabase.SaveAssetIfDirty(new GUID(pair.Key));
                if(File.GetLastWriteTimeUtc(item.path)==item.written)continue;
                if(!Track(item.path,true)){shared.Remove(pair.Key);pinned.Remove(pair.Key);revision++;}
            }
            catch(Exception e){Debug.LogWarning("[PavX] Live asset: "+e.Message);}
        }
    }
    internal static void RenderLive(VisualElement panel,bool active)
    {
        bool viewer=!Core.IsServer && PavXGuard.GuestsReadOnly;
        panel.style.display=active && PavXTeam.Enabled?DisplayStyle.Flex:DisplayStyle.None;
        if(!active || !PavXTeam.Enabled || Equals(panel.userData,(revision,viewer)))return;
        panel.Clear();panel.userData=(revision,viewer);
        panel.Add(new Label($"Live assets ({shared.Count}) · {(viewer?"Viewer":"Collaborative Project")}"){name="liveHeading"});
        if(Core.IsServer)panel.Add(new Button(ShareSelected){text="Share selected assets"});
        foreach(var asset in shared.Values.OrderBy(x=>x.path))
        {
            var button=new Button(()=>Selection.activeObject=AssetDatabase.LoadMainAssetAtPath(asset.path)){
                text=Path.GetFileName(asset.path),tooltip=asset.path+"\n"+asset.handler.Description,enableRichText=false};
            panel.Add(button);
            panel.Add(new Label(asset.handler.Description));
        }
    }
}
#endif
