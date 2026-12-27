#if UNITY_EDITOR
using LiteNetLib.Utils;

public class SelectionMessage : INetSerializable
{
    public string[] GlobalIds { get; set; }

    public void Serialize(NetDataWriter writer)
    {
        writer.PutArray(GlobalIds);
    }

    public void Deserialize(NetDataReader reader)
    {
        GlobalIds = reader.GetStringArray();
    }
}
#endif
