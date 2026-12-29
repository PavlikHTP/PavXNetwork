#if UNITY_EDITOR
using LiteNetLib.Utils;
using System;

public class ObjectSpawnMessage : INetSerializable
{
    [Flags]
    public enum SpawnFlags : byte
    {
        None = 0,
        IsPrefab = 1 << 0,
        HasParent = 1 << 1,
        HasRotation = 1 << 2
    }

    public bool UI {get;set;}
    public string Context { get; set; }
    public string GlobalId { get; set; }
    public string AssetPath { get; set; }
    public string ParentId { get; set; }
    public int SiblingIndex { get; set; }
    public string OwnerNick { get; set; } 
    public float PX { get; set; }
    public float PY { get; set; }
    public float PZ { get; set; }
    public float RX { get; set; }
    public float RY { get; set; }
    public float RZ { get; set; }
    public float RW { get; set; }

    public void Serialize(NetDataWriter writer)
    {
        SpawnFlags flags = SpawnFlags.None;
        if (!string.IsNullOrEmpty(AssetPath)) flags |= SpawnFlags.IsPrefab;
        if (!string.IsNullOrEmpty(ParentId)) flags |= SpawnFlags.HasParent;
        if (RX != 0 || RY != 0 || RZ != 0 || RW != 1) flags |= SpawnFlags.HasRotation;

        writer.Put((byte)flags);
        writer.Put(UI);
        writer.Put(Context ?? "");
        writer.Put(GlobalId ?? string.Empty);
        writer.Put(OwnerNick ?? string.Empty);
        writer.Put(SiblingIndex);
        
        writer.Put(PX); writer.Put(PY); writer.Put(PZ);

        if ((flags & SpawnFlags.IsPrefab) != 0) writer.Put(AssetPath);
        if ((flags & SpawnFlags.HasParent) != 0) writer.Put(ParentId);
        if ((flags & SpawnFlags.HasRotation) != 0)
        {
            writer.Put(RX); writer.Put(RY); writer.Put(RZ); writer.Put(RW);
        }
    }

    public void Deserialize(NetDataReader reader)
    {
        SpawnFlags flags = (SpawnFlags)reader.GetByte();
        UI=reader.GetBool();
        Context = reader.GetString();
        GlobalId = reader.GetString();
        OwnerNick = reader.GetString();
        SiblingIndex = reader.GetInt();
        
        PX = reader.GetFloat(); PY = reader.GetFloat(); PZ = reader.GetFloat();

        AssetPath = (flags & SpawnFlags.IsPrefab) != 0 ? reader.GetString() : string.Empty;
        ParentId = (flags & SpawnFlags.HasParent) != 0 ? reader.GetString() : string.Empty;
        
        if ((flags & SpawnFlags.HasRotation) != 0)
        {
            RX = reader.GetFloat(); RY = reader.GetFloat(); RZ = reader.GetFloat(); RW = reader.GetFloat();
        }
        else
        {
            RX = 0; RY = 0; RZ = 0; RW = 1;
        }
    }
}
#endif
