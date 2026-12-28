#if UNITY_EDITOR
using LiteNetLib.Utils;

public class SelectionMessage : INetSerializable
{
    public bool Reset { get; set; }
    public int Owner { get; set; }
    public string Nick { get; set; } = "";
    public float R { get; set; }
    public float G { get; set; }
    public float B { get; set; }
    public bool Active { get; set; }
    public string[] GlobalIds { get; set; }

    public void Serialize(NetDataWriter writer)
    {
        writer.Put(Reset);
        writer.Put(Owner);
        writer.Put(Nick);
        writer.Put(R); writer.Put(G); writer.Put(B);
        writer.Put(Active);
        writer.PutArray(GlobalIds);
    }

    public void Deserialize(NetDataReader reader)
    {
        Reset = reader.GetBool();
        Owner = reader.GetInt();
        Nick = reader.GetString();
        R = reader.GetFloat(); G = reader.GetFloat(); B = reader.GetFloat();
        Active = reader.GetBool();
        GlobalIds = reader.GetStringArray();
    }
}
#endif
