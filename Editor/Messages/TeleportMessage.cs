#if UNITY_EDITOR
using LiteNetLib.Utils;

public class TeleportMessage : INetSerializable
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    
    public void Serialize(NetDataWriter writer) { writer.Put(X); writer.Put(Y); writer.Put(Z); }
    public void Deserialize(NetDataReader reader) { X = reader.GetFloat(); Y = reader.GetFloat(); Z = reader.GetFloat(); }
}
#endif
