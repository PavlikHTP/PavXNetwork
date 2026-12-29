using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
using Core=PavXNetworkCore;

// Unity owns the undo stack. Keep the actual targets of each recorded group,
// including fields whose owner has since lost selection.
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXUndo
{
    sealed class Field
    {
        internal Object target;
        internal string path,value;
        internal int epoch;
    }
    static readonly Dictionary<Object,Dictionary<string,Field>> fields=new();
    static readonly Dictionary<int,Dictionary<Field,int>> groups=new();
    static readonly HashSet<Object> created=new();
    internal static void Created(Object target)=>created.Add(target);
    internal static void Clear(){groups.Clear();fields.Clear();created.Clear();}

    internal static void ReleaseScene(UnityEngine.SceneManagement.Scene scene)
    {
        bool Leaving(Object obj)
        {
            if(!obj)return true;
            var go=obj is Component c?c.gameObject:obj as GameObject;
            return !go || go.scene==scene;
        }
        created.RemoveWhere(Leaving);
        foreach(var target in new List<Object>(fields.Keys))
            if(Leaving(target))fields.Remove(target);
        foreach(var group in new List<int>(groups.Keys))
        {
            var entries=groups[group];
            foreach(var field in new List<Field>(entries.Keys))
                if(!fields.ContainsKey(field.target))entries.Remove(field);
            if(entries.Count==0)groups.Remove(group);
        }
    }

    internal static void Record(UndoPropertyModification[] changes)
    {
        int group=Undo.GetCurrentGroup();
        foreach(var change in changes)
        {
            var mod=change.currentValue;
            if(mod==null || !mod.target || string.IsNullOrEmpty(mod.propertyPath))continue;
            var target=mod.target;
            var go=target is Component component?component.gameObject:target as GameObject;
            if(!go || !PavXContexts.Contains(go) || target is PavXIdentity ||
               target is MonoBehaviour && !PavXGuard.AllowScripts)continue;
            using var so=new SerializedObject(target);
            var prop=so.FindProperty(mod.propertyPath);
            if(!PavXGuard.Field(prop))continue;
            var value=PavXComponentManager.GetValueAsString(prop);
            if(value==null)continue;
            if(!fields.TryGetValue(target,out var map))fields[target]=map=new();
            if(!map.TryGetValue(mod.propertyPath,out var field))
                map[mod.propertyPath]=field=new Field{target=target,path=mod.propertyPath};
            field.value=value;
            if(!groups.TryGetValue(group,out var items))groups[group]=items=new();
            items[field]=field.epoch;
        }
    }

    // Undoing a local creation would destroy all later work on it. Retire
    // only the native records targeting that creation, never the global stack.
    internal static void Protect(GameObject go)
    {
        for(var t=go?go.transform:null;t;t=t.parent)
            if(created.Remove(t.gameObject))Undo.ClearUndo(t.gameObject);
    }
    internal static void Remote(Object target)
    {
        if(!target || !Core.Ready)return;
        var go=target is Component component?component.gameObject:target as GameObject;
        Protect(go);
        // RegisterCompleteObjectUndo provides no field list. If there are no
        // tracked edits on this target, a native snapshot cannot be merged.
        bool tracked=fields.TryGetValue(target,out var map);
        if(created.Remove(target) || !tracked)Undo.ClearUndo(target);
        if(!tracked)return;
        using var so=new SerializedObject(target);
        foreach(var field in map.Values)
        {
            var prop=so.FindProperty(field.path);
            string value=prop==null?null:PavXComponentManager.GetValueAsString(prop);
            if(field.value==value)continue;
            field.value=value;
            field.epoch++;
            if(groups.TryGetValue(Undo.GetCurrentGroup(),out var current) && current.ContainsKey(field))
                Undo.IncrementCurrentGroup();
        }
    }

    internal static void Performed(in UndoRedoInfo info)
    {
        if(!Core.Ready || Core.IsInternalHierarchyChange || Core.IsApplyingRemoteChange)return;
        if(!groups.TryGetValue(info.undoGroup,out var items))return;
        var send=new List<UndoPropertyModification>();
        int skipped=0;
        foreach(var pair in items)
        {
            var f=pair.Key;
            if(!f.target)continue;
            var go=f.target is Component c?c.gameObject:f.target as GameObject;
            if(!go || !PavXContexts.Contains(go) || !GlobalIdManager.IsRegistered(go))continue;
            using var so=new SerializedObject(f.target);
            var prop=so.FindProperty(f.path);
            if(prop==null || f.value==null)continue;
            string current=PavXComponentManager.GetValueAsString(prop);
            if(current==f.value || current==null)continue;
            if(pair.Value!=f.epoch || (!Core.IsServer && PavXGuard.GuestsReadOnly) ||
                PavXSelectionHandler.IsObjectLocked(go.GetEntityId(),out _) ||
                !PavXSession.Allow(-1,GlobalIdManager.GetId(go,"")))
            {
                PavXPropertyMapper.Apply(prop,f.value);
                so.ApplyModifiedPropertiesWithoutUndo();
                skipped++;
                continue;
            }
            f.value=current;
            send.Add(new UndoPropertyModification{currentValue=new PropertyModification{target=f.target,propertyPath=f.path}});
        }
        if(skipped>0)PavXLogManager.Log($"[Undo] Preserved {skipped} newer or locked field(s).",NetLogType.Warning);
        if(send.Count>0)PavXComponentManager.SendChanges(send.ToArray());
    }
}
