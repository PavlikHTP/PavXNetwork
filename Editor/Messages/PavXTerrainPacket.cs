using System;
using System.IO;
using System.Collections.Generic;
using LiteNetLib.Utils;

// One reliable, bounded message per changed channel. All channels share a spatial lease.
public sealed class PavXTerrainPacket : INetSerializable
{
    internal const int Header=-1, End=-2, Start=-3, Unavailable=-4, Batch=-5;
    internal const int Max=192*1024;
    internal string Id;
    internal int Epoch, Cell, Channel, Owner, Revision;
    internal byte[] Data=Array.Empty<byte>();
    internal int RawSize;
    internal bool Delta;

    public void Serialize(NetDataWriter w)
    {
        w.Put(Id); w.Put(Epoch); w.Put(Cell); w.Put(Channel); w.Put(Owner); w.Put(Revision);
        w.Put(RawSize); w.Put(Delta); w.Put(Data.Length); w.Put(Data);
    }
    public void Deserialize(NetDataReader r)
    {
        Id=r.GetString(); Epoch=r.GetInt(); Cell=r.GetInt(); Channel=r.GetInt();
        Owner=r.GetInt(); Revision=r.GetInt(); RawSize=r.GetInt();
        Delta=r.GetBool();
        int n=r.GetInt();
        if (!Guid.TryParseExact(Id,"D",out _) || n<0 || n>Max || n>r.AvailableBytes ||
            RawSize<0 || RawSize>Max || (RawSize!=0 && (RawSize<=n || n==0)))
            throw new InvalidDataException("Invalid Terrain frame");
        Data=new byte[n]; r.GetBytes(Data,n);
    }
    // A changed span is relative to the acknowledged revision only.
    internal byte[] Expand(byte[] prior)
    {
        var bytes=Unpack();
        if(!Delta)return bytes;
        if(prior==null || bytes.Length<5)throw new InvalidDataException("Missing Terrain base");
        int offset=BitConverter.ToInt32(bytes,0);
        if(offset<0 || offset>prior.Length-(bytes.Length-4))throw new InvalidDataException("Invalid Terrain delta");
        var result=(byte[])prior.Clone();
        Buffer.BlockCopy(bytes,4,result,offset,bytes.Length-4);
        return result;
    }
    internal byte[] Unpack()
    {
        if(RawSize==0)return Data;
        var raw=new byte[RawSize];
        PavXLz4.Decode(Data,Data.Length,raw,RawSize);
        return raw;
    }
}

internal sealed class PavXTerrainLocks
{
    readonly Dictionary<int,(int owner,double until)> leases=new();
    internal const double Seconds=1.5;
    internal int Owner(int cell,double now)
    {
        if(leases.TryGetValue(cell,out var l) && l.until>now)return l.owner;
        return int.MinValue;
    }
    internal bool Take(int cell,int actor,double now)
    {
        int owner=Owner(cell,now);
        if(owner!=int.MinValue && owner!=actor)return false;
        leases[cell]=(actor,now+Seconds);
        return true;
    }
    internal void ReleaseCell(int cell)=>leases.Remove(cell);
    internal void Release(int actor)
    {
        foreach(var cell in new List<int>(leases.Keys))
            if(leases[cell].owner==actor)leases.Remove(cell);
    }
    internal IEnumerable<int> Active(double now)
    {
        foreach(var pair in leases)if(pair.Value.until>now)yield return pair.Key;
    }
}
