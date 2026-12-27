#if UNITY_EDITOR
using LiteNetLib.Utils;

public class CameraMessage : INetSerializable
{
    public float PX { get; set; }
    public float PY { get; set; }
    public float PZ { get; set; }
    public float RX { get; set; }
    public float RY { get; set; }
    public float RZ { get; set; }
    public float RW { get; set; }

    public void Serialize(NetDataWriter w)
    {
        w.Put(PX);
        w.Put(PY);
        w.Put(PZ);
        w.Put(RX);
        w.Put(RY);
        w.Put(RZ);
        w.Put(RW);
    }

    public void Deserialize(NetDataReader r)
    {
        PX = r.GetFloat();
        PY = r.GetFloat();
        PZ = r.GetFloat();
        RX = r.GetFloat();
        RY = r.GetFloat();
        RZ = r.GetFloat();
        RW = r.GetFloat();
    }
}
#endif
