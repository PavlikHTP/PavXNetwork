using UnityEngine;

[ExecuteInEditMode]
[DisallowMultipleComponent]
public class PavXIdentity : MonoBehaviour
{
    public string NetworkId;
    public string OwnerNick = "Server";

    private void OnValidate()
    {
        hideFlags = HideFlags.NotEditable;
    }

    private void Awake()
    {
        hideFlags = HideFlags.NotEditable;
    }
}