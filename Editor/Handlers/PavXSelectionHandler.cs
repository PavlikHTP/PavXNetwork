#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

public static class PavXSelectionHandler
{
    private static Dictionary<int, HashSet<int>> _peerInstanceIDCache = new Dictionary<int, HashSet<int>>();
    private static readonly HashSet<int> _lastSelectionHash = new HashSet<int>();
    private static bool _isProcessingSelection;

    public static void Clear()
    {
        _peerInstanceIDCache.Clear();
        _lastSelectionHash.Clear();
    }

    public static void UpdateRemoteSelection(int peerId, string[] globalIds)
    {
        if (globalIds == null || globalIds.Length == 0)
        {
            _peerInstanceIDCache.Remove(peerId);
        }
        else
        {
            var newRemoteSelection = new HashSet<int>();
            foreach (string id in globalIds)
            {
                GameObject go = GlobalIdManager.GetObject(id);
                if (go != null) newRemoteSelection.Add(go.GetInstanceID());
            }
            _peerInstanceIDCache[peerId] = newRemoteSelection;
        }
    }

    public static bool IsObjectLocked(int instanceID, out PavXPeerData owner)
    {
        owner = null;
        foreach (var cache in _peerInstanceIDCache)
        {
            if (cache.Value.Contains(instanceID))
            {
                if (PavXNetworkCore.Peers.TryGetValue(cache.Key, out var data))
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

        _isProcessingSelection = true;
        EditorApplication.delayCall += () =>
        {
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
                    if (go.scene!=PavXRecovery.Live || go.name.StartsWith(PavXTags.RemoteCameraPrefix)) continue;
                    if (IsObjectLocked(go.GetInstanceID(), out _)) continue;
                    string id = GlobalIdManager.GetId(go, PavXNetworkCore.LocalUser.Nick);
                    if (!string.IsNullOrEmpty(id)) selectedIds.Add(id);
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
            if (!_lastSelectionHash.Contains(obj.GetInstanceID()))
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
        foreach (var obj in selection) _lastSelectionHash.Add(obj.GetInstanceID());
    }

    public static void DrawSceneLocks()
    {
        foreach (var cache in _peerInstanceIDCache)
        {
            foreach (int instId in cache.Value)
            {
                GameObject target = EditorUtility.InstanceIDToObject(instId) as GameObject;
                if (target == null) continue;

                Color pColor = new Color(0.5f, 0.5f, 0.5f, 0.15f);
                string pNick = "Unknown";
                if (PavXNetworkCore.Peers.TryGetValue(cache.Key, out var data))
                {
                    pColor = new Color(data.Info.R, data.Info.G, data.Info.B, data.Info.IsActive ? 1f : 0.3f);
                    pNick = data.Info.Nick;
                }

                MeshFilter mf = target.GetComponent<MeshFilter>();
                Handles.color = pColor;
                Handles.matrix = target.transform.localToWorldMatrix;
                Vector3 center = (mf != null && mf.sharedMesh != null) ? mf.sharedMesh.bounds.center : Vector3.zero;
                Vector3 size = (mf != null && mf.sharedMesh != null) ? mf.sharedMesh.bounds.size : Vector3.one;
                for (int i = 0; i < 3; i++) Handles.DrawWireCube(center, size * (1f + i * 0.015f));
                Handles.matrix = Matrix4x4.identity;
                GUIStyle s = new GUIStyle { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                s.normal.textColor = pColor;
                Handles.Label(target.transform.position + Vector3.up * 0.3f, $"LOCKED BY {pNick.ToUpper()}", s);
            }
        }
    }

    public static void DrawHierarchyIcons(int instanceID, Rect selectionRect)
    {
        foreach (var cache in _peerInstanceIDCache)
        {
            if (cache.Value.Contains(instanceID))
            {
                if (PavXNetworkCore.Peers.TryGetValue(cache.Key, out var data))
                {
                    Rect dotRect = new Rect(selectionRect.xMax - 15, selectionRect.y + 4, 8, 8);
                    GUI.color = new Color(data.Info.R, data.Info.G, data.Info.B, data.Info.IsActive ? 1f : 0.4f);
                    GUI.DrawTexture(dotRect, EditorGUIUtility.whiteTexture);
                    GUI.color = Color.white;
                }
            }
        }
    }
}
#endif
