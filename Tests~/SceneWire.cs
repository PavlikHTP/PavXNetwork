using System;
using System.Linq;
using LiteNetLib.Utils;

static class SceneWire
{
    static T RoundTrip<T>(T message) where T : class, INetSerializable, new()
    {
        var writer = new NetDataWriter();
        var processor = new NetPacketProcessor(48000);
        T received = null;
        processor.SubscribeReusable<T>(item => received = item);
        processor.Write(writer, message);
        if (writer.Length > 131031 - 8) throw new Exception("Oversized scene message");
        var reader = new NetDataReader(writer.CopyData());
        processor.ReadPacket(reader);
        if (received == null || reader.AvailableBytes != 0) throw new Exception("Failed to consume packet");
        return received;
    }

    public static void Main()
    {
        var ids = Enumerable.Range(0,2048).Select(i => Guid.NewGuid().ToString()).ToArray();
        var owner = RoundTrip(new SelectionMessage {
            Reset=true, Owner=-1, Nick="PavX 🐾", R=.25f, G=.5f, B=.75f, Active=true, GlobalIds=ids
        });
        if (!owner.Reset || owner.Owner != -1 || owner.Nick != "PavX 🐾" || !owner.Active ||
            owner.R != .25f || owner.G != .5f || owner.B != .75f || !owner.GlobalIds.SequenceEqual(ids))
            throw new Exception("Lock owner mismatch");
        if (RoundTrip(new SelectionMessage { Reset=true, GlobalIds=Array.Empty<string>() }).GlobalIds.Length != 0)
            throw new Exception("Empty selection mismatch");
        var msg = RoundTrip(new PavXHealthMessage { Op="scan", Data=ids[0] });
        if (msg.Data != ids[0] || msg.Op != "scan") throw new Exception("Health message mismatch");
        string value = "pavx-tree/1:" + new string('x',47988);
        var field = RoundTrip(new ComponentUpdateMessage {
            Slot=2, ObjectId=ids[0], ComponentType="MyType", PropertyPath="nested", Value=value
        });
        if (field.Value != value || field.Slot != 2) throw new Exception($"Nested field mismatch. Expected {value.Length}, received {field.Value?.Length}.");
        Console.WriteLine("PASS scene protocol 7: selection, health, nested field transport");
    }
}
