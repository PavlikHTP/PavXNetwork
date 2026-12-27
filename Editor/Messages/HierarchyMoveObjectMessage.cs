#if UNITY_EDITOR
using LiteNetLib.Utils;

public class HierarchyMoveObjectMessage : INetSerializable
{
    public string ObjId { get; set; }
    public string ParentId { get; set; }
    public int SiblingIndex { get; set; }

    public void Serialize(NetDataWriter writer) {
        writer.Put(ObjId ?? "");
        writer.Put(ParentId ?? ""); 
        writer.Put(SiblingIndex);
    }
    public void Deserialize(NetDataReader reader) {
        ObjId = reader.GetString();
        ParentId = reader.GetString();
        SiblingIndex = reader.GetInt();
    }
}
#endif
