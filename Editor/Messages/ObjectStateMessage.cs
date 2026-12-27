#if UNITY_EDITOR
using LiteNetLib.Utils;

public class ObjectStateMessage : INetSerializable
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Tag { get; set; }
    public int Layer { get; set; }
    public bool IsActive { get; set; }
    public int StaticFlags { get; set; }

    public void Serialize(NetDataWriter writer)
    {
        writer.Put(Id ?? "");
        writer.Put(Name ?? "");
        writer.Put(Tag ?? "Untagged");
        writer.Put(Layer);
        writer.Put(IsActive);
        writer.Put(StaticFlags);
    }

    public void Deserialize(NetDataReader reader)
    {
        Id = reader.GetString();
        Name = reader.GetString();
        Tag = reader.GetString();
        Layer = reader.GetInt();
        IsActive = reader.GetBool();
        StaticFlags = reader.GetInt();
    }
}
#endif
