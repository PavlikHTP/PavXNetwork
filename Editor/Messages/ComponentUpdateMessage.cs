#if UNITY_EDITOR
using LiteNetLib.Utils;

public class ComponentUpdateMessage : INetSerializable
{
    public int Slot { get; set; }
    public string ObjectId { get; set; }
    public string ComponentType { get; set; }
    public string PropertyPath { get; set; } 
    public string Value { get; set; }     

    public void Serialize(NetDataWriter writer)
    {
        writer.Put(Slot);
        writer.Put(ObjectId ?? string.Empty);
        writer.Put(ComponentType ?? string.Empty);
        writer.Put(PropertyPath ?? string.Empty);
        writer.Put(Value ?? string.Empty);
    }

    public void Deserialize(NetDataReader reader)
    {
        Slot = reader.GetInt();
        ObjectId = reader.GetString();
        ComponentType = reader.GetString();
        PropertyPath = reader.GetString();
        Value = reader.GetString();
    }
}
#endif
