#if UNITY_EDITOR
using LiteNetLib.Utils;

public class ComponentActionMessage : INetSerializable
{
    public enum ComponentAction : byte
    {
        Add = 0,
        Remove = 1
    }

    public int Slot { get; set; }
    public string ObjectId { get; set; }
    public string ComponentType { get; set; }
    public ComponentAction Action { get; set; }

    public void Serialize(NetDataWriter writer)
    {
        writer.Put(Slot);
        writer.Put(ObjectId ?? string.Empty);
        writer.Put(ComponentType ?? string.Empty);
        writer.Put((byte)Action);
    }

    public void Deserialize(NetDataReader reader)
    {
        Slot = reader.GetInt();
        ObjectId = reader.GetString();
        ComponentType = reader.GetString();
        Action = (ComponentAction)reader.GetByte();
    }
}
#endif
