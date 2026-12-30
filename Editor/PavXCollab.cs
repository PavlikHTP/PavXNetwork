using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Concurrent;
using UnityEngine;
using UnityEditor;
using LiteNetLib;
using Core=PavXNetworkCore;
using Msg=PavXContextMessage;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXCollab
{
    static readonly Dictionary<string,int> owners=new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,string> labels=new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string,byte> paused=new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,FieldSession> fields=new(StringComparer.OrdinalIgnoreCase);
    static readonly Queue<string> recent=new();
    static readonly Dictionary<string,string> published=new();
    internal static void Observe(string path,string before,string after)
    {
        if(published.TryGetValue(path,out var known) && known==after)return;
        Publish(path,before,after,-1);
    }
    static double next;
    static string PathOf(string path)=>path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)?path.Substring(0,path.Length-5):path;
    internal static bool Paused(string path)=>paused.ContainsKey(PathOf(path));
    internal static bool Locked(string path,int actor=-1)=>owners.TryGetValue(PathOf(path),out int id) && id!=actor;
    internal static void Clear(){owners.Clear();labels.Clear();fields.Clear();recent.Clear();published.Clear();paused.Clear();next=0;}
    static bool Active=>Core.Ready && PavXTeam.Enabled;
    static bool Editor=>Active && (Core.IsServer || !PavXGuard.GuestsReadOnly);
    static string Nick(int actor)=>actor<0?Core.LocalUser.Nick:Core.Peers.TryGetValue(actor,out var p)?p.Info.Nick:"Guest";
    static IEnumerable<NetPeer> Peers()
    {
        foreach(int id in Core.Peers.Keys.ToArray())if(Core.Manager.GetPeerById(id) is NetPeer peer)yield return peer;
    }
    static void Send(NetPeer peer,string op,string text,int actor=-1)=>Core.SendToPeer(peer,new Msg{Op=op,Text=text,Actor=actor});
    static bool Allowed(string path)
    {
        try{PavXProjectPaths.ValidateName(path);}
        catch(Exception){return false;}
        return PavXAssets.Safe(path) && !PavXTeam.Generated(path);
    }
    [MenuItem("Assets/PavX/Lock file")]
    internal static void Lock()=>Request(true);
    [MenuItem("Assets/PavX/Unlock file")]
    internal static void Unlock()=>Request(false);
    static void Request(bool take)
    {
        foreach(var path in Selection.objects.Select(o=>AssetDatabase.GetAssetPath(o)).Distinct())
            Request(path,take);
    }
    internal static void Request(string path,bool take)
    {
        if(!Editor || !Allowed(path) || !File.Exists(path))return;
        if(Core.IsServer)Change(path,-1,take);
        else foreach(var p in Peers())Send(p,take?"take":"release",path);
    }
    static void Change(string path,int actor,bool take)
    {
        if(!Allowed(path) || Editing(path) || (take && !File.Exists(path)))return;
        if(take && !owners.ContainsKey(path))
        {
            owners[path]=actor;
            labels[path]=Nick(actor);
        }
        else if(!take && (actor==-1 || !Locked(path,actor)))
        {
            owners.Remove(path);labels.Remove(path);
            paused.TryRemove(path,out _);
        }
        foreach(var peer in Peers())DescribeLock(peer,path);
    }
    static void DescribeLock(NetPeer peer,string path)
    {
        if(!owners.TryGetValue(path,out var owner))Send(peer,"unlocked",path);
        else Send(peer,"locked",path+"\t"+labels[path],owner==peer.Id?-1:owner+1);
    }
    internal static void Close(int actor)
    {
        if(!Core.IsServer){Clear();return;}
        foreach(string path in owners.Where(x=>x.Value==actor).Select(x=>x.Key).ToArray())Change(path,-1,false);
    }
    internal static void Describe(NetPeer peer)
    {
        if(!PavXTeam.Enabled)return;
        foreach(string path in owners.Keys)DescribeLock(peer,path);
        foreach(string path in fields.Keys)DescribeFields(peer,path);
        foreach(string row in recent)Send(peer,"history",row);
    }
    internal static void Draw()
    {
        if(!Active)return;
        foreach(var entry in labels.ToArray())
        {
            using var row=new EditorGUILayout.HorizontalScope();
            GUILayout.Label(entry.Key+"  ·  "+entry.Value);
            if((Core.IsServer || !Locked(entry.Key)) && GUILayout.Button("Unlock",GUILayout.Width(72)))Request(entry.Key,false);
        }
        foreach(string path in fields.Keys)GUILayout.Label("Editing fields together   "+path);
    }
    internal static void Publish(string path,string before,string after,int actor)
    {
        if(!Core.IsServer || !Active || before==after || !Allowed(path))return;
        string row=DateTime.UtcNow.ToString("O")+"\t"+new string(Nick(actor).Where(c=>!char.IsControl(c)).ToArray())+"\t"+path+"\t"+before+"\t"+after;
        published[path]=after;
        recent.Enqueue(row);
        if(recent.Count>100)recent.Dequeue();
        PavXTeam.SharedRow(row);
        foreach(var p in Peers())Send(p,"history",row);
    }
    internal static bool Receive(Msg m,NetPeer peer)
    {
        if(!PavXTeam.Enabled)return false;
        int actor=peer.Id;
        if(Core.IsServer)
        {
            if(m.Op=="stopFields")
            {
                if(!PavXGuard.ReadOnly.Contains(actor))Fallback(m.Text,"An editor cannot share this layout.");
                return true;
            }
            if(m.Op!="take" && m.Op!="release" && m.Op!="patch")return false;
            if(PavXGuard.ReadOnly.Contains(actor))return true;
            if(m.Op=="patch")ApplyPatch(m.Text,actor);
            else Change(m.Text,actor,m.Op=="take");
            return true;
        }
        switch(m.Op)
        {
            case "liveAsset":PavXAssets.Follow(m.Text);return true;
            case "locked":
                var parts=m.Text.Split('\t');
                if(parts.Length==2 && Allowed(parts[0]) && !Editing(parts[0]))
                {
                    owners[parts[0]]=m.Actor;labels[parts[0]]=parts[1];
                    if(m.Actor!=-1)paused[parts[0]]=1;
                    else paused.TryRemove(parts[0],out _);
                }
                return true;
            case "unlocked":
                owners.Remove(m.Text);labels.Remove(m.Text);
                if(!Editing(m.Text))paused.TryRemove(m.Text,out _);
                return true;
            case "editFields":
                if(!StartFields(m.Text,m.Key) && !PavXGuard.GuestsReadOnly)Send(peer,"stopFields",m.Text);
                return true;
            case "endFields":EndFields(m.Text);return true;
            case "patch":ApplyPatch(m.Text,-1);return true;
            case "history":
                var row=m.Text.Split('\t');
                if(row.Length==5 && Allowed(row[2]) && !m.Text.Contains("\n") && !m.Text.Contains("\r"))PavXTeam.SharedRow(m.Text);
                return true;
            default:return false;
        }
    }

    [Serializable] sealed class Patch
    {
        public string path,key,before,value,layout;
    }
    sealed class FieldSession
    {
        internal PavXAssetFields handler;
        internal PavXAssetFields.Snapshot baseline;
        internal UnityEngine.Object asset;
        internal int dirty;
        internal DateTime written;
        internal bool stopping;

        internal void Remember(string path)
        {
            dirty=EditorUtility.GetDirtyCount(asset);
            written=File.GetLastWriteTimeUtc(path);
        }
        internal PavXAssetFields.Snapshot Current(string path)
        {
            if(!asset || AssetDatabase.GetAssetPath(asset)!=path || !File.Exists(path) || PavXTeam.Ignored(path))
                throw new IOException("Asset moved, removed or excluded.");
            if(!EditorUtility.IsDirty(asset) && dirty==EditorUtility.GetDirtyCount(asset) &&
                written==File.GetLastWriteTimeUtc(path))return baseline;
            var current=handler.Capture(asset);
            if(current.Layout!=baseline.Layout)throw new IOException("Asset structure changed.");
            return current;
        }
    }

    [MenuItem("Assets/PavX/Toggle shared field editing (host)")]
    internal static void Toggle()=>Toggle(AssetDatabase.GetAssetPath(Selection.activeObject));
    internal static void Toggle(string path)
    {
        if(!Active || !Core.IsServer || !Allowed(path) || owners.ContainsKey(path))return;
        if(Editing(path)){EndFields(path);return;}
        if(!StartFields(path,""))
        {
            Debug.LogWarning("[PavX] Select a saved material, Physics Material, Lighting Settings or ScriptableObject with editable fields.");
            return;
        }
        foreach(var p in Peers())DescribeFields(p,path);
    }
    static void DescribeFields(NetPeer peer,string path)=>Core.SendToPeer(peer,
        new Msg{Op="editFields",Text=path,Key=fields[path].baseline.Layout});
    internal static bool Editing(string path)=>fields.ContainsKey(path);
    static bool StartFields(string path,string layout)
    {
        if(!Allowed(path) || owners.ContainsKey(path))return false;
        if(fields.TryGetValue(path,out var existing))return existing.baseline.Layout==layout;
        try
        {
            var handler=PavXAssetSync.Resolve(path)?.Fields;
            if(handler==null)return false;
            var asset=AssetDatabase.LoadMainAssetAtPath(path);
            if(!asset || EditorUtility.IsDirty(asset))return false;
            var baseline=handler.Capture(asset);
            if(baseline.Values.Count==0 || (layout!="" && layout!=baseline.Layout))return false;
            var session=new FieldSession{asset=asset,handler=handler,baseline=baseline};
            session.Remember(path);
            fields[path]=session;
            paused[path]=1;
            return true;
        }
        catch(Exception e){Debug.LogWarning("[PavX] Cannot share "+path+". "+e.Message);return false;}
    }
    static void EndFields(string path)
    {
        if(!fields.TryGetValue(path,out var session))return;
        try
        {
            if(Editor && session.asset && EditorUtility.IsDirty(session.asset) && File.Exists(path) &&
                AssetDatabase.GetAssetPath(session.asset)==path && Allowed(path))
                AssetDatabase.SaveAssetIfDirty(session.asset);
        }
        catch(Exception e){Debug.LogWarning("[PavX] Save "+path+" manually. "+e.Message);}
        fields.Remove(path);
        if(!Locked(path))paused.TryRemove(path,out _);
        if(Core.IsServer)foreach(var p in Peers())Send(p,"endFields",path);
    }
    static void Fallback(string path,string reason)
    {
        if(!fields.TryGetValue(path,out var session) || session.stopping)return;
        Debug.LogWarning("[PavX] Returning to file sync for "+path+". "+reason);
        if(Core.IsServer){EndFields(path);return;}
        session.stopping=true;
        foreach(var peer in Peers())Send(peer,"stopFields",path);
    }
    internal static void Tick(double now)
    {
        if(!Editor || fields.Count==0 || now<next || EditorApplication.isUpdating || EditorApplication.isCompiling)return;
        next=now+.10;
        foreach(var pair in fields.ToArray())
        {
            var session=pair.Value;
            if(session.stopping)continue;
            try
            {
                var current=session.Current(pair.Key);
                if(current==session.baseline)continue;
                foreach(var entry in current.Values)
                {
                    if(!session.baseline.Values.TryGetValue(entry.Key,out var old) || old==entry.Value)continue;
                    var patch=new Patch{path=pair.Key,key=entry.Key,before=old,value=entry.Value,layout=current.Layout};
                    string text=JsonUtility.ToJson(patch);
                    if(text.Length>16000)throw new IOException("Encoded patch too large.");
                    foreach(var p in Peers())Send(p,"patch",text);
                }
                session.baseline=current;
                AssetDatabase.SaveAssetIfDirty(session.asset);
                session.Remember(pair.Key);
            }
            catch(Exception e){Fallback(pair.Key,e.Message);}
        }
    }
    static void ApplyPatch(string text,int actor)
    {
        if(text.Length>16000)return;
        Patch m;
        try{m=JsonUtility.FromJson<Patch>(text);}
        catch(ArgumentException){return;}
        if(m?.path==null || m.key==null || m.value==null || m.value.Length>=2000 ||
            !fields.TryGetValue(m.path,out var session) || session.stopping || Locked(m.path,actor) ||
            (!string.IsNullOrEmpty(m.layout) && m.layout!=session.baseline.Layout) ||
            !session.baseline.Values.ContainsKey(m.key))return;
        try
        {
            var current=session.Current(m.path);
            if(!current.Values.TryGetValue(m.key,out var old))return;
            if(Core.IsServer && old!=m.before)
            {
                m.value=old;
                if(Core.Manager.GetPeerById(actor) is NetPeer source)Send(source,"patch",JsonUtility.ToJson(m));
                PavXLogManager.Log("Field conflict, retained host value for "+m.path+" "+m.key,NetLogType.Warning);
                return;
            }
            var actual=session.handler.Apply(session.asset,m.key,m.value);
            if(actual==null)return;
            session.baseline.Values[m.key]=actual;
            if(!Editor)AssetDatabase.SaveAssetIfDirty(session.asset);
            // Editors flush all received patches together at the next field tick.
            // Keep checking for unsent local edits even if Unity resets the dirty count on save.
            session.written=DateTime.MinValue;
            if(Core.IsServer)
            {
                bool normalized=m.value!=actual;
                m.value=actual;
                string canonical=JsonUtility.ToJson(m);
                foreach(var p in Peers())if(p.Id!=actor || normalized)Send(p,"patch",canonical);
            }
        }
        catch(FormatException){return;}
        catch(OverflowException){return;}
        catch(ArgumentException){return;}
        catch(Exception e){Fallback(m.path,e.Message);}
    }
}
internal sealed class PavXLockedSave : AssetModificationProcessor
{
    static string[] OnWillSaveAssets(string[] paths)=>!PavXTeam.Enabled || !Core.Ready?paths:
        paths.Where(path=>!PavXCollab.Locked(path)).ToArray();
}
