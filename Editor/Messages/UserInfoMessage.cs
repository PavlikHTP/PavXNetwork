#if UNITY_EDITOR
using LiteNetLib.Utils;

public class UserInfoMessage : INetSerializable
{
    public string Nick { get; set; } = "User";
    public float R { get; set; } = 1f;
    public float G { get; set; } = 1f;
    public float B { get; set; } = 1f;
    public bool IsActive { get; set; } = true;

    public void Serialize(NetDataWriter w) { w.Put(Nick); w.Put(R); w.Put(G); w.Put(B); w.Put(IsActive); }
    public void Deserialize(NetDataReader r) { Nick = r.GetString(); R = r.GetFloat(); G = r.GetFloat(); B = r.GetFloat(); IsActive = r.GetBool(); }
}
#endif
