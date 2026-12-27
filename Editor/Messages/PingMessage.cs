#if UNITY_EDITOR
using LiteNetLib.Utils;

public class PingMessage : INetSerializable
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public int PeerId { get; set; }
    public void Serialize(NetDataWriter w) { w.Put(X); w.Put(Y); w.Put(Z); w.Put(PeerId); }
    public void Deserialize(NetDataReader r) { X = r.GetFloat(); Y = r.GetFloat(); Z = r.GetFloat(); PeerId = r.GetInt(); }
}
#endif
