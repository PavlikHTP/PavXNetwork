using LiteNetLib.Utils;

public sealed class PavXHealthMessage : INetSerializable
{
    public string Op { get; set; }
    public string Data { get; set; }
    public void Serialize(NetDataWriter writer) { writer.Put(Op); writer.Put(Data ?? ""); }
    public void Deserialize(NetDataReader reader) { Op=reader.GetString(); Data=reader.GetString(); }
}
