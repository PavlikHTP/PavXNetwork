#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class PavXSelectionHandler
{
    private static Dictionary<int, HashSet<EntityId>> _peerSelections = new Dictionary<int, HashSet<EntityId>>();
    private static readonly HashSet<EntityId> _lastSelectionHash = new HashSet<EntityId>();
    private static bool _isProcessingSelection;
    static readonly Dictionary<int,PavXPeerData> owners = new();
    static bool FindOwner(int id, out PavXPeerData owner) =>
        (PavXNetworkCore.IsServer ? PavXNetworkCore.Peers : owners).TryGetValue(id, out owner);

    internal static void FromHost(SelectionMessage message)
    {
        if (message.Reset) { owners.Clear(); _peerSelections.Clear(); }
        if (message.GlobalIds.Length == 0 || owners.Count >= 33 || string.IsNullOrEmpty(message.Nick) ||
            message.Nick.Length > 30 || !PavXGuard.Finite(message.R,message.G,message.B)) return;
        owners[message.Owner] = new PavXPeerData(message.Owner,new UserInfoMessage {
            Nick=message.Nick, R=message.R, G=message.G, B=message.B, IsActive=message.Active
        });
        UpdateRemoteSelection(message.Owner,message.GlobalIds);
    }

    public static void Clear()
    {
        _isProcessingSelection = false;
        _peerSelections.Clear();
        owners.Clear();
        PavXOutline.Release();
        PavXSharedGizmos.Clear();
        _lastSelectionHash.Clear();
    }

    public static void UpdateRemoteSelection(int peerId, string[] globalIds)
    {
        if (globalIds == null || globalIds.Length == 0)
        {
            _peerSelections.Remove(peerId);
        }
        else
        {
            var newRemoteSelection = new HashSet<EntityId>();
            foreach (string id in globalIds)
            {
                GameObject go = GlobalIdManager.GetObject(id);
                if (go != null) newRemoteSelection.Add(go.GetEntityId());
            }
            _peerSelections[peerId] = newRemoteSelection;
        }
    }

    internal static bool SelectedBy(int actor,GameObject go)=>
        _peerSelections.TryGetValue(actor,out var ids) && ids.Contains(go.GetEntityId());

    internal static GameObject Target(int actor)
    {
        if(_peerSelections.TryGetValue(actor,out var ids))
            foreach(var id in ids)
                if(EditorUtility.EntityIdToObject(id) is GameObject go && go && PavXContexts.VisibleToLocal(go))return go;
        return null;
    }

    public static bool IsObjectLocked(EntityId entityId, out PavXPeerData owner)
    {
        owner = null;
        foreach (var cache in _peerSelections)
        {
            if (cache.Value.Contains(entityId))
            {
                if (FindOwner(cache.Key, out var data))
                {
                    owner = data;
                    return true;
                }
            }
        }
        return false;
    }

    public static void HandleSelectionChange()
    {
        if (!PavXNetworkCore.Ready || _isProcessingSelection) return;

        var session = PavXNetworkCore.Manager;
        _isProcessingSelection = true;
        EditorApplication.delayCall += () =>
        {
            if (PavXNetworkCore.Manager != session) return;
            _isProcessingSelection = false;
            if (!PavXNetworkCore.Ready) return;
            foreach(var selected in Selection.gameObjects)
                if(!GlobalIdManager.IsRegistered(selected))PavXHierarchyManager.Mark(selected);
            PavXHierarchyManager.CheckHierarchyChanges();
            var currentObjects = Selection.objects;
            if (AreSelectionHashesEqual(currentObjects)) return;

            var selectedIds = new List<string>();
            foreach (var obj in currentObjects)
            {
                if (obj is GameObject go)
                {
                    if (!PavXContexts.Contains(go) || go.name.StartsWith(PavXTags.RemoteCameraPrefix)) continue;
                    if (IsObjectLocked(go.GetEntityId(), out _)) continue;
                    string id = GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick);
                    if (!string.IsNullOrEmpty(id)) selectedIds.Add(id);
                    if (selectedIds.Count == 4096) break;
                }
            }
            PavXNetworkCore.SendMessage(new SelectionMessage { GlobalIds = selectedIds.ToArray() });
        };
    }

    private static bool AreSelectionHashesEqual(Object[] currentSelection)
    {
        if (currentSelection.Length != _lastSelectionHash.Count)
        {
            UpdateHash(currentSelection);
            return false;
        }
        foreach (var obj in currentSelection)
        {
            if (!_lastSelectionHash.Contains(obj.GetEntityId()))
            {
                UpdateHash(currentSelection);
                return false;
            }
        }
        return true;
    }

    private static void UpdateHash(Object[] selection)
    {
        _lastSelectionHash.Clear();
        foreach (var obj in selection) _lastSelectionHash.Add(obj.GetEntityId());
    }

    public static void DrawSceneLocks(Camera camera)
    {
        if (Event.current.type != EventType.Repaint || !camera || _peerSelections.Count == 0) return;
        using (new Handles.DrawingScope(Color.white, Matrix4x4.identity))
        {
            foreach (var cache in _peerSelections)
                if (FindOwner(cache.Key, out var peer) && peer.Info != null)
                {
                    PavXOutline.Draw(camera, cache.Value, peer.Info);
                    PavXSharedGizmos.Draw(camera,cache.Key);
                }
        }
    }

    public static void DrawHierarchyIcons(EntityId entity, Rect rect)
    {
        if (!IsObjectLocked(entity, out var owner) || owner.Info == null) return;
        var info = owner.Info;
        var icon = EditorGUIUtility.IconContent("LockIcon-On");
        var area = new Rect(rect.xMax - 23, rect.y, 22, rect.height);
        EditorGUI.DrawRect(new Rect(area.x, area.y+1, 3, area.height-2),
            new Color(info.R,info.G,info.B,info.IsActive ? 1f : .45f));
        GUI.Label(area, new GUIContent(icon.image, "Locked by " + info.Nick), GUIStyle.none);
    }
}
#endif
