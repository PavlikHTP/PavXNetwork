#if UNITY_EDITOR
using LiteNetLib.Utils;

public class ObjectDestroyMessage : INetSerializable
{
    public string GlobalId { get; set; }

    public void Serialize(NetDataWriter writer) => writer.Put(GlobalId ?? "");
    public void Deserialize(NetDataReader reader) => GlobalId = reader.GetString();
}
#endif
