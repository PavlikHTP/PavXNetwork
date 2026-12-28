#if UNITY_EDITOR
using UnityEngine;

public class PavXPeerData
{
    public int PeerId;
    public UserInfoMessage Info;
    public GameObject Avatar;
    public Renderer AvatarRenderer;
    internal Material AvatarMaterial;
    public CameraMessage LastCamera;

    public Vector3 TargetPos;
    public Quaternion TargetRot;

    public PavXPeerData(int id, UserInfoMessage info)
    {
        PeerId = id;
        Info = info;
        TargetPos = Vector3.zero;
        TargetRot = Quaternion.identity;
    }

    public void DestroyAvatar()
    {
        if (Avatar) Object.DestroyImmediate(Avatar);
        if (AvatarMaterial) Object.DestroyImmediate(AvatarMaterial);
        AvatarMaterial = null;
        AvatarRenderer = null;
    }
    
    public void SetAvatar(GameObject go)
    {
        Avatar = go;
        if (Avatar)
        {
            AvatarRenderer = Avatar.GetComponent<Renderer>();
        }
    }
}
#endif
