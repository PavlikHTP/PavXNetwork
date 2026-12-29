#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXOutline
{
    static readonly List<Renderer> Children = new List<Renderer>();
    static readonly List<GameObject> Roots = new();
    static GameObject[] outlineRoots = System.Array.Empty<GameObject>();
    static readonly List<Vector2> Anchors = new();
    static readonly Plane[] Planes = new Plane[6];
    static GUIStyle badge;

    internal static void Release()
    {
        badge = null;
        outlineRoots = System.Array.Empty<GameObject>();
        Children.Clear();
        Roots.Clear();
        Anchors.Clear();
    }

    static void Collect(Camera camera, GameObject target)
    {
        target.GetComponentsInChildren(false, Children);
        Bounds bounds = default;
        bool found = false;
        foreach (var renderer in Children)
        {
            if (!renderer || !renderer.enabled || renderer.forceRenderingOff ||
                renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly ||
                (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                SceneVisibilityManager.instance.IsHidden(renderer.gameObject) ||
                !GeometryUtility.TestPlanesAABB(Planes, renderer.bounds)) continue;
            if (!found) bounds = renderer.bounds;
            else bounds.Encapsulate(renderer.bounds);
            found = true;

        }

        // Project the whole hierarchy, including objects whose pivot is outside their mesh.
        Vector3 center = found ? bounds.center : target.transform.position;
        if (camera.WorldToViewportPoint(center).z <= 0) return;
        Vector2 anchor = HandleUtility.WorldToGUIPoint(center);
        if (found)
        {
            for (int i = 0; i < 8; i++)
            {
                Vector3 signs = new Vector3((i & 1) == 0 ? -1 : 1,
                    (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
                Vector3 point = center + Vector3.Scale(signs, bounds.extents);
                if (camera.WorldToViewportPoint(point).z > camera.nearClipPlane)
                    anchor.y = Mathf.Min(anchor.y, HandleUtility.WorldToGUIPoint(point).y);
            }
        }
        Anchors.Add(anchor);
    }

    internal static void Draw(Camera camera, HashSet<EntityId> selection, UserInfoMessage user)
    {
        Roots.Clear();
        Anchors.Clear();
        GeometryUtility.CalculateFrustumPlanes(camera, Planes);
        foreach (var id in selection)
        {
            if (!(EditorUtility.EntityIdToObject(id) is GameObject go) || !go || !PavXContexts.VisibleToLocal(go) ||
                !go.activeInHierarchy || SceneVisibilityManager.instance.IsHidden(go)) continue;
            var parent = go.transform.parent;
            while (parent && !selection.Contains(parent.gameObject.GetEntityId())) parent = parent.parent;
            if (!parent) { Roots.Add(go); Collect(camera, go); }
        }
        if (Roots.Count == 0) return;
        var color = new Color(user.R, user.G, user.B, user.IsActive ? 1f : .45f);
        // Unity 6.7 passes the entire List backing array to FilterEntityIds, including unused slots.
        if (outlineRoots.Length != Roots.Count) outlineRoots = new GameObject[Roots.Count];
        Roots.CopyTo(outlineRoots);
        Handles.DrawOutline(outlineRoots, color, color, 0f);
        float w = camera.pixelWidth, h = camera.pixelHeight;
        Handles.BeginGUI();
        try
        {
            float scale = EditorGUIUtility.pixelsPerPoint;
            badge ??= new GUIStyle(EditorStyles.miniBoldLabel) {
                alignment = TextAnchor.MiddleCenter, richText = false,
                normal = { textColor = Color.white }
            };
            var nick = new GUIContent(user.Nick);
            float width = Mathf.Min(200, badge.CalcSize(nick).x + 20);
            foreach (var point in Anchors)
            {
                if (point.x < 0 || point.x > w / scale || point.y > h / scale) continue;
                var rect = new Rect(Mathf.Round(point.x - width * .5f), Mathf.Max(4, Mathf.Round(point.y) - 26), width, 19);
                EditorGUI.DrawRect(rect, new Color(.05f, .06f, .08f, .83f));
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 3, rect.height), color);
                GUI.Label(rect, nick, badge);
            }
        }
        finally { Handles.EndGUI(); }
    }
}
#endif
