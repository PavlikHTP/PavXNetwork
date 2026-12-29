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
        var bytes = System.Text.Encoding.UTF8.GetBytes(Value ?? string.Empty);
        if (bytes.Length > 96000) throw new System.ArgumentException("Field exceeds 96 KB");
        writer.Put(bytes.Length);
        writer.Put(bytes);
    }

    public void Deserialize(NetDataReader reader)
    {
        Slot = reader.GetInt();
        ObjectId = reader.GetString();
        ComponentType = reader.GetString();
        PropertyPath = reader.GetString();
        int size = reader.GetInt();
        if (size < 0 || size > 96000 || size > reader.AvailableBytes) throw new System.FormatException("Invalid field size");
        var bytes = new byte[size];
        reader.GetBytes(bytes, size);
        Value = System.Text.Encoding.UTF8.GetString(bytes);
    }
}
#endif
