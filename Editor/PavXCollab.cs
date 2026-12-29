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
    static readonly Dictionary<string,Dictionary<string,string>> fields=new();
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
        return path.StartsWith("Assets/") && !PavXTeam.Ignored(path) && !PavXTeam.Generated(path);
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
        if(!Allowed(path) || (take && !File.Exists(path)))return;
        if(take && !owners.ContainsKey(path) && !fields.ContainsKey(path))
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
        foreach(string path in fields.Keys)Send(peer,"editFields",path);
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
            if(m.Op!="take" && m.Op!="release" && m.Op!="patch")return false;
            if(PavXGuard.ReadOnly.Contains(actor))return true;
            if(m.Op=="patch")ApplyPatch(m.Text,actor);
            else Change(m.Text,actor,m.Op=="take");
            return true;
        }
        switch(m.Op)
        {
            case "locked":
                var parts=m.Text.Split('\t');
                if(parts.Length==2 && Allowed(parts[0]))
                {
                    owners[parts[0]]=m.Actor;labels[parts[0]]=parts[1];
                    if(m.Actor!=-1)paused[parts[0]]=1;
                    else paused.TryRemove(parts[0],out _);
                }
                return true;
            case "unlocked":
                owners.Remove(m.Text);labels.Remove(m.Text);paused.TryRemove(m.Text,out _);return true;
            case "editFields":StartFields(m.Text);return true;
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
        public string path,key,before,value;
    }
    // Only existing scalar leaves are edited here. Structural changes require a file revision.
    static bool Leaf(SerializedProperty p)=>p!=null && PavXGuard.Field(p) && !PavXFieldTree.Group(p) &&
        p.propertyType!=SerializedPropertyType.ArraySize && p.propertyType!=SerializedPropertyType.ObjectReference &&
        !p.propertyPath.StartsWith("m_Name") && !p.propertyPath.EndsWith(".first");
    static Dictionary<string,string> Values(UnityEngine.Object asset)
    {
        var result=new Dictionary<string,string>();
        if(asset is Material mat && mat.shader)
        {
            for(int i=0;i<mat.shader.GetPropertyCount();i++)
            {
                string key=mat.shader.GetPropertyName(i);
                switch(mat.shader.GetPropertyType(i))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Float:
                    case UnityEngine.Rendering.ShaderPropertyType.Range:result["f"+key]=mat.GetFloat(key).ToString("R",System.Globalization.CultureInfo.InvariantCulture);break;
                    case UnityEngine.Rendering.ShaderPropertyType.Color:result["c"+key]=JsonUtility.ToJson(mat.GetColor(key));break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector:result["v"+key]=JsonUtility.ToJson(mat.GetVector(key));break;
                }
            }
            return result;
        }
        using var data=new SerializedObject(asset);
        var p=data.GetIterator();
        bool enter=true;
        while(p.Next(enter))
        {
            enter=p.propertyType==SerializedPropertyType.Generic && p.depth<32;
            if(enter)continue;
            if(!Leaf(p))continue;
            string value=PavXComponentManager.GetValueAsString(p);
            if(value!=null && value.Length<2000)result[p.propertyPath]=value;
            if(result.Count>4096)throw new IOException("Too many asset fields");
        }
        return result;
    }
    [MenuItem("Assets/PavX/Toggle shared field editing (host)")]
    internal static void Toggle()=>Toggle(AssetDatabase.GetAssetPath(Selection.activeObject));
    internal static void Toggle(string path)
    {
        if(!Active || !Core.IsServer || !Allowed(path) || owners.ContainsKey(path))return;
        bool enable=!fields.ContainsKey(path);
        if(enable && !StartFields(path)){Debug.LogWarning("[PavX] Select a saved material or ScriptableObject.");return;}
        if(!enable)EndFields(path);
        foreach(var p in Peers())Send(p,enable?"editFields":"endFields",path);
    }
    internal static bool Editing(string path)=>fields.ContainsKey(path);
    static bool StartFields(string path)
    {
        if(!Allowed(path) || !(path.EndsWith(".mat") || path.EndsWith(".asset")))return false;
        var asset=AssetDatabase.LoadMainAssetAtPath(path);
        if(!(asset is Material || asset is ScriptableObject) || EditorUtility.IsDirty(asset))return false;
        fields[path]=Values(asset);
        paused[path]=1;
        return true;
    }
    static void EndFields(string path){fields.Remove(path);paused.TryRemove(path,out _);}
    internal static void Tick(double now)
    {
        if(!Editor || fields.Count==0 || now<next)return;
        next=now+.10;
        foreach(var pair in fields.ToArray())
        {
            var asset=AssetDatabase.LoadMainAssetAtPath(pair.Key);
            if(!asset)continue;
            var current=Values(asset);
            foreach(var entry in current)
            {
                if(!pair.Value.TryGetValue(entry.Key,out var old) || old==entry.Value)continue;
                var patch=new Patch{path=pair.Key,key=entry.Key,before=old,value=entry.Value};
                foreach(var p in Peers())Send(p,"patch",JsonUtility.ToJson(patch));
                pair.Value[entry.Key]=entry.Value;
            }
            if(EditorUtility.IsDirty(asset))AssetDatabase.SaveAssetIfDirty(asset);
        }
    }
    static void ApplyPatch(string text,int actor)
    {
        if(text.Length>16000)return;
        var m=JsonUtility.FromJson<Patch>(text);
        if(m==null || m.path==null || m.key==null || m.value==null || !fields.TryGetValue(m.path,out var state) ||
            !state.ContainsKey(m.key) || Locked(m.path,actor))return;
        var asset=AssetDatabase.LoadMainAssetAtPath(m.path);
        if(!asset)return;
        using var data=new SerializedObject(asset);
        var prop=asset is Material?null:data.FindProperty(m.key);
        if(asset is not Material && !Leaf(prop))return;
        if(!Values(asset).TryGetValue(m.key,out var old))return;
        if(Core.IsServer && old!=m.before)
        {
            m.value=old;
            if(Core.Manager.GetPeerById(actor) is NetPeer source)Send(source,"patch",JsonUtility.ToJson(m));
            PavXLogManager.Log("Field conflict, retained host value for "+m.path+" "+m.key,NetLogType.Warning);
            return;
        }
        if(asset is Material mat)
        {
            string key=m.key.Substring(1);
            switch(m.key[0])
            {
                case 'f':
                    if(!float.TryParse(m.value,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float f) || !PavXGuard.Finite(f))return;
                    mat.SetFloat(key,f);break;
                case 'c':mat.SetColor(key,JsonUtility.FromJson<Color>(m.value));break;
                case 'v':mat.SetVector(key,JsonUtility.FromJson<Vector4>(m.value));break;
                default:return;
            }
            EditorUtility.SetDirty(mat);
        }
        else
        {
            PavXPropertyMapper.Apply(prop,m.value);
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        state[m.key]=Values(asset)[m.key];
        AssetDatabase.SaveAssetIfDirty(asset);
        if(Core.IsServer)foreach(var p in Peers())if(p.Id!=actor)Send(p,"patch",text);
    }
}
internal sealed class PavXLockedSave : AssetModificationProcessor
{
    static string[] OnWillSaveAssets(string[] paths)=>!PavXTeam.Enabled || !Core.Ready?paths:
        paths.Where(path=>!PavXCollab.Locked(path)).ToArray();
}
