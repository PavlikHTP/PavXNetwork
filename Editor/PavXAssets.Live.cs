#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.UIElements;
using Core=PavXNetworkCore;

public static partial class PavXAssets
{
    sealed class Shared
    {
        internal string path;
        internal DateTime written;
        internal UnityEngine.Object[] objects;
        internal bool Dirty=>objects.Any(o=>o && EditorUtility.IsDirty(o));
    }
    static readonly Dictionary<string,Shared> shared=new();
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
            if(path.StartsWith("Assets/") && SupportedExtension(Path.GetExtension(path).ToLowerInvariant()))
                changedAssets.Add(path);
        }
    }
    internal static void ClearLive()
    {
        changedAssets.Clear();shared.Clear();lighting.Clear();revision++;nextLive=0;
    }
    static bool Extra(string ext)=>ext==".asset" || ext==".lighting";
    static bool SupportedExtension(string ext)=>ext==".mat" || ext==".controller" || ext==".physicmaterial" || Extra(ext);
    static bool Editable(string path)
    {
        if(!PavXTeam.Enabled || !Safe(path) || PavXTeam.Generated(path))return false;
        string ext=Path.GetExtension(path).ToLowerInvariant();
        if(!SupportedExtension(ext))return false;
        var main=AssetDatabase.LoadMainAssetAtPath(path);
        if(!main)return false;
        if(main is Material || main is PhysicsMaterial || main is AnimatorController || main is LightingSettings)return true;
        return main is ScriptableObject && !(main is EditorWindow) && !(main is UnityEditor.Editor) &&
            (PavXGuard.AllowScripts || main.GetType().FullName=="UnityEngine.Rendering.VolumeProfile");
    }
    static void Track(string path,bool refresh=false)
    {
        if(!Editable(path))return;
        string id=AssetDatabase.AssetPathToGUID(path);
        if(!ValidId(id) || (!refresh && shared.ContainsKey(id)))return;
        shared[id]=new Shared{path=path,written=File.GetLastWriteTimeUtc(path),objects=AssetDatabase.LoadAllAssetsAtPath(path)};
        revision++;
    }
    [MenuItem("PavX/Live Assets/Share selected assets")]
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
        if(!Core.IsServer || !Core.Ready || !Editable(path) || PavXCollab.Locked(path))return false;
        string id=AssetDatabase.AssetPathToGUID(path);
        AssetDatabase.SaveAssetIfDirty(new GUID(id));
        Track(path,true);return true;
    }
    internal static void DescribeLive(NetPeer peer)
    {
        if(!PavXTeam.Enabled || !Core.IsServer)return;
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
            if(id!="" && !Editable(path))continue;
            lighting[key]=id;
            if(id=="" && (!known || old==""))continue;
            if(id!="")Track(path);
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
                if(!File.Exists(item.path) || AssetDatabase.AssetPathToGUID(item.path)!=pair.Key)
                {
                    shared.Remove(pair.Key);revision++;continue;
                }
                if(PavXCollab.Locked(item.path) || PavXCollab.Editing(item.path))continue;
                bool dirty=item.Dirty;
                if(!dirty && File.GetLastWriteTimeUtc(item.path)==item.written)continue;
                if(dirty)AssetDatabase.SaveAssetIfDirty(new GUID(pair.Key));
                if(File.GetLastWriteTimeUtc(item.path)==item.written)continue;
                Track(item.path,true);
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
        panel.Add(new Label($"Live assets ({shared.Count}) · {(viewer?"Viewer":"Auto-save")}"){name="liveHeading"});
        if(Core.IsServer)panel.Add(new Button(ShareSelected){text="Share selected assets"});
        foreach(var asset in shared.Values.OrderBy(x=>x.path))
        {
            var button=new Button(()=>Selection.activeObject=AssetDatabase.LoadMainAssetAtPath(asset.path)){
                text=Path.GetFileName(asset.path),tooltip=asset.path,enableRichText=false};
            panel.Add(button);
        }
    }
}
#endif
