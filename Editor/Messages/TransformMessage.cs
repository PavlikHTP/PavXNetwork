#if UNITY_EDITOR
using LiteNetLib.Utils;

public class TransformMessage : INetSerializable
{
    public string Layout {get;set;}="";
    public string Id { get; set; }
    public float PX { get; set; }
    public float PY { get; set; }
    public float PZ { get; set; }
    public float RX { get; set; }
    public float RY { get; set; }
    public float RZ { get; set; }
    public float RW { get; set; }
    public float SX { get; set; }
    public float SY { get; set; }
    public float SZ { get; set; }

    public void Serialize(NetDataWriter w)
    {
        w.Put(Id); w.Put(Layout);
        w.Put(PX); w.Put(PY); w.Put(PZ);
        w.Put(RX); w.Put(RY); w.Put(RZ); w.Put(RW);
        w.Put(SX); w.Put(SY); w.Put(SZ);
    }

    public void Deserialize(NetDataReader r)
    {
        Id = r.GetString(); Layout=r.GetString();
        PX = r.GetFloat(); PY = r.GetFloat(); PZ = r.GetFloat();
        RX = r.GetFloat(); RY = r.GetFloat(); RZ = r.GetFloat(); RW = r.GetFloat();
        SX = r.GetFloat(); SY = r.GetFloat(); SZ = r.GetFloat();
    }
}
#endif
