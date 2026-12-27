#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using LiteNetLib;
using LiteNetLib.Utils;

// Authenticated, ordered transport. Contents are visible on the network.
public sealed class PavXWire
{
    readonly bool host;
    readonly byte[] secret;
    readonly Dictionary<NetPeer,Link> links = new Dictionary<NetPeer,Link>();
    readonly Action<NetPeer> joined;
    readonly Action<NetPeer,NetDataReader> receive;
    sealed class Link
    {
        public byte[] challenge, key;
        public long sent, received;
        public bool ready;
        public double started, window;
        public int bytes, packets;
    }

    public PavXWire(bool host,string password,Action<NetPeer> joined,Action<NetPeer,NetDataReader> receive)
    {
        this.host=host;
        this.joined=joined;
        this.receive=receive;
        secret=Encoding.UTF8.GetBytes(password);
    }

    static byte[] RandomBytes()
    {
        byte[] nonce=new byte[32];
        using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(nonce);
        return nonce;
    }

    static byte[] Mac(byte[] key,byte[] body,int length)
    {
        using(var h=new HMACSHA256(key)) return h.ComputeHash(body,0,length);
    }

    static bool Valid(byte[] mac,byte[] packet,int start)
    {
        int diff=0;
        for(int i=0;i<32;i++) diff|=mac[i]^packet[start+i];
        return diff==0;
    }

    public void Open(NetPeer peer,double now)
    {
        var link=new Link{started=now};
        links[peer]=link;
        if(!host) return;
        link.challenge=RandomBytes();
        peer.Send(link.challenge,DeliveryMethod.ReliableOrdered);
    }
    public void Close(NetPeer peer) => links.Remove(peer);
    public void Expire(double now)
    {
        foreach(var item in new List<KeyValuePair<NetPeer,Link>>(links))
            if(!item.Value.ready && now-item.Value.started>12) item.Key.Disconnect();
    }
    static byte[] Combine(byte[] a,byte[] b)
    {
        var result=new byte[a.Length+b.Length];
        Buffer.BlockCopy(a,0,result,0,a.Length);
        Buffer.BlockCopy(b,0,result,a.Length,b.Length);
        return result;
    }
    public void Read(NetPeer peer,NetDataReader reader,double now)
    {
        if(!links.TryGetValue(peer,out var link)) return;
        if(now-link.window>=1){link.window=now;link.bytes=link.packets=0;}
        if(reader.AvailableBytes>131072 || (link.bytes+=reader.AvailableBytes)>32*1024*1024 || ++link.packets>60000)
            throw new InvalidOperationException("Traffic limit exceeded");
        var data=reader.GetRemainingBytes();
        if(link.key==null)
        {
            if(!host)
            {
                if(data.Length!=32) throw new FormatException("Invalid challenge");
                var nonce=RandomBytes();
                var seed=Combine(data,nonce);
                link.key=Mac(secret,seed,seed.Length);
                peer.Send(Combine(nonce,Mac(link.key,nonce,32)),DeliveryMethod.ReliableOrdered);
                return;
            }
            if(data.Length!=64) throw new FormatException("Invalid response");
            byte[] client=new byte[32];
            Buffer.BlockCopy(data,0,client,0,32);
            var pair=Combine(link.challenge,client);
            link.key=Mac(secret,pair,pair.Length);
            if(!Valid(Mac(link.key,client,32),data,32)) throw new FormatException("Authentication failed");
            link.ready=true;
            Send(peer,Array.Empty<byte>());
            joined(peer);
            return;
        }
        int end=data.Length-32;
        if(end<9 || data[0]!=(host?0:1) || BitConverter.ToInt64(data,1)!=link.received+1 ||
            !Valid(Mac(link.key,data,end),data,end)) throw new FormatException("Invalid authenticated frame");
        link.received++;
        if(!link.ready)
        {
            if(end!=9) throw new FormatException("Expected welcome");
            link.ready=true;
            joined(peer);
            return;
        }
        var body=new byte[end-9];
        Buffer.BlockCopy(data,9,body,0,body.Length);
        receive(peer,new NetDataReader(body));
    }
    public void Send(NetPeer peer,byte[] bytes)
    {
        if(!links.TryGetValue(peer,out var link)||!link.ready) return;
        if(bytes.Length>131031) throw new ArgumentOutOfRangeException(nameof(bytes));
        var packet=new byte[bytes.Length+41];
        packet[0]=(byte)(host?1:0);
        Buffer.BlockCopy(BitConverter.GetBytes(++link.sent),0,packet,1,8);
        Buffer.BlockCopy(bytes,0,packet,9,bytes.Length);
        int end=packet.Length-32;
        Buffer.BlockCopy(Mac(link.key,packet,end),0,packet,end,32);
        peer.Send(packet,DeliveryMethod.ReliableOrdered);
    }
}
#endif
