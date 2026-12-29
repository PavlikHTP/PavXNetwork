#if UNITY_EDITOR
using LiteNetLib.Utils;

public class HierarchyMoveObjectMessage : INetSerializable
{
    public string Context { get; set; }
    public string ObjId { get; set; }
    public string ParentId { get; set; }
    public int SiblingIndex { get; set; }

    public void Serialize(NetDataWriter writer) {
        writer.Put(Context ?? "");
        writer.Put(ObjId ?? "");
        writer.Put(ParentId ?? ""); 
        writer.Put(SiblingIndex);
    }
    public void Deserialize(NetDataReader reader) {
        Context = reader.GetString();
        ObjId = reader.GetString();
        ParentId = reader.GetString();
        SiblingIndex = reader.GetInt();
    }
}
#endif
