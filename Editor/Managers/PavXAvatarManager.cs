#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class PavXAvatarManager
{
    public static List<PavXPingData> ActivePings = new List<PavXPingData>();

    public static void UpdateAvatar(int id, CameraMessage data)
    {
        if (!PavXNetworkCore.Peers.TryGetValue(id, out var peerData)) return;

        peerData.LastCamera = data;

        if (peerData.Avatar == null)
        {
            peerData.DestroyAvatar();
            var av = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            av.name = $"{PavXTags.RemoteCameraPrefix}_{id}";
            av.hideFlags = HideFlags.HideAndDontSave;
            peerData.SetAvatar(av);
            peerData.AvatarRenderer.enabled=!PavXPresence.DirectHidden(id);

            var mat = new Material(Shader.Find("Hidden/Internal-Colored"));
            mat.hideFlags = HideFlags.HideAndDontSave;
            peerData.AvatarMaterial = mat;
            peerData.AvatarRenderer.sharedMaterial = mat;

            av.transform.localScale = Vector3.one * 0.2f;
            peerData.TargetPos = new Vector3(data.PX, data.PY, data.PZ);
            peerData.TargetRot = new Quaternion(data.RX, data.RY, data.RZ, data.RW);
            av.transform.position = peerData.TargetPos;
            av.transform.rotation = peerData.TargetRot;
        }

        peerData.TargetPos = new Vector3(data.PX, data.PY, data.PZ);
        peerData.TargetRot = new Quaternion(data.RX, data.RY, data.RZ, data.RW);

        var ui = peerData.Info;
        if (peerData.AvatarRenderer != null)
        {
            peerData.AvatarRenderer.sharedMaterial.color = new Color(ui.R, ui.G, ui.B, ui.IsActive ? 0.4f : 0.1f);
        }
    }

    public static void InterpolateAvatars()
    {
        foreach (var peer in PavXNetworkCore.Peers.Values)
        {
            if (peer.Avatar == null) continue;

            peer.Avatar.transform.position = Vector3.Lerp(
                peer.Avatar.transform.position,
                peer.TargetPos,
                PavXNetworkCore.LerpSpeed
            );

            peer.Avatar.transform.rotation = Quaternion.Slerp(
                peer.Avatar.transform.rotation,
                peer.TargetRot,
                PavXNetworkCore.LerpSpeed
            );
        }
    }

    public static void ClearPings()
    {
        ActivePings.RemoveAll(x => (float)EditorApplication.timeSinceStartup > x.endTime);
    }
}
#endif
