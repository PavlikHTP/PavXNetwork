using System;
using System.Linq;
using LiteNetLib.Utils;

static class SceneWire
{
    static T RoundTrip<T>(T message) where T : class, INetSerializable, new()
    {
        var writer = new NetDataWriter();
        var processor = new NetPacketProcessor(96000);
        T received = null;
        if(message is ComponentUpdateMessage || message is PavXTerrainPacket)
        {
            processor.SubscribeNetSerializable<T>(item => received = item);
            processor.WriteNetSerializable(writer,ref message);
        }
        else
        {
            processor.SubscribeReusable<T>(item => received = item);
            processor.Write(writer, message);
        }
        if (writer.Length > 262103 - 8) throw new Exception("Oversized scene message");
        var reader = new NetDataReader(writer.CopyData());
        processor.ReadPacket(reader);
        if (received == null || reader.AvailableBytes != 0) throw new Exception("Failed to consume packet");
        return received;
    }

    public static void Main()
    {
        var ids = Enumerable.Range(0,4096).Select(i => Guid.NewGuid().ToString()).ToArray();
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
        string value = "pavx-tree/1:" + new string('x',95988);
        var field = RoundTrip(new ComponentUpdateMessage {
            Slot=2, ObjectId=ids[0], ComponentType="MyType", PropertyPath="nested", Value=value
        });
        if (field.Value != value || field.Slot != 2) throw new Exception($"Nested field mismatch. Expected {value.Length}, received {field.Value?.Length}.");
        var locks=new PavXTerrainLocks();
        if(!locks.Take(2,-1,0) || !locks.Take(3,0,0) || locks.Take(2,0,1) || !locks.Take(2,0,2))
            throw new Exception("Region isolation or lease expiry failed");
        locks.Release(0);
        if(!locks.Take(3,1,2.1))throw new Exception("Disconnected owner retained lease");
        var tile=new byte[131072];
        new Random(7).NextBytes(tile);
        var terrain=RoundTrip(new PavXTerrainPacket{Id=ids[0],Data=tile,Delta=true,Cell=124,Channel=2,Revision=3});
        if(!terrain.Delta || terrain.Cell!=124 || terrain.Revision!=3 || !terrain.Unpack().SequenceEqual(tile))throw new Exception("Terrain transport");
        var patch=RoundTrip(new PavXTerrainPacket{Id=ids[1],Delta=true,Data=new byte[]{1,0,0,0,99,88}});
        var prior=new byte[]{1,2,3,4};
        if(!patch.Expand(prior).SequenceEqual(new byte[]{1,99,88,4}) || prior[1]!=2)
            throw new Exception("Terrain patch corrupted baseline");
        try {patch.Expand(new byte[1]);throw new Exception("Accepted oversized patch");}
        catch(System.IO.InvalidDataException){}
        Console.WriteLine("PASS terrain leases and tile packets");
        Console.WriteLine("PASS scene protocol 16: selection, health, nested field transport");
    }
}
