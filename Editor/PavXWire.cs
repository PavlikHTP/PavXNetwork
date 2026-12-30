#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using LiteNetLib;
using LiteNetLib.Utils;

// Authenticated, ordered transport. Encrypted application payloads.
public sealed class PavXWire
{
    readonly bool host;
    internal string ResumeTicket;
    internal Action<NetPeer,string> Accepted;
    readonly byte[] secret;
    readonly Dictionary<NetPeer,Link> links = new Dictionary<NetPeer,Link>();
    readonly Action<NetPeer> joined;
    readonly byte[] settings;
    readonly Func<byte[],bool> approve;
    readonly Action<NetPeer,NetDataReader> receive;
    sealed class Link
    {
        public byte[] challenge, key, encrypt, decrypt, sign, verify;
        public void Derive(bool server)
        {
            encrypt=PavXCipher.Key(key,server?"host enc":"guest enc");
            decrypt=PavXCipher.Key(key,server?"guest enc":"host enc");
            sign=PavXCipher.Key(key,server?"host mac":"guest mac");
            verify=PavXCipher.Key(key,server?"guest mac":"host mac");
        }
        public readonly long[] sent=new long[3], received=new long[3];
        public bool ready, awaitingApproval;
        public double started, window;
        public int bytes, packets;
    }

    public PavXWire(bool host,string password,Action<NetPeer> joined,Action<NetPeer,NetDataReader> receive,
        byte[] settings,Func<byte[],bool> approve)
    {
        this.settings=settings;
        this.approve=approve;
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
    internal string SnapshotSecret(NetPeer peer,string token)
    {
        var label=Encoding.ASCII.GetBytes("PavX scene snapshot v1 "+token);
        return Convert.ToBase64String(Mac(links[peer].key,label,label.Length));
    }
    internal string AssetSecret(NetPeer peer)
    {
        var label=Encoding.ASCII.GetBytes("PavX asset download v1");
        return Convert.ToBase64String(Mac(links[peer].key,label,label.Length));
    }
    public void Close(NetPeer peer) => links.Remove(peer);
    public void Expire(double now)
    {
        foreach(var item in new List<KeyValuePair<NetPeer,Link>>(links))
            if(!item.Value.ready && now-item.Value.started>(item.Value.awaitingApproval?180:12)) item.Key.Disconnect();
    }
    static byte[] Combine(byte[] a,byte[] b)
    {
        var result=new byte[a.Length+b.Length];
        Buffer.BlockCopy(a,0,result,0,a.Length);
        Buffer.BlockCopy(b,0,result,a.Length,b.Length);
        return result;
    }
    public void Read(NetPeer peer,NetDataReader reader,double now,byte lane)
    {
        if(!links.TryGetValue(peer,out var link)) return;
        if(lane==2 && !link.ready)return;
        if(lane>2 || (lane!=0 && !link.ready))throw new FormatException("Invalid channel");
        if(now-link.window>=1){link.window=now;link.bytes=link.packets=0;}
        if(reader.AvailableBytes>262144 || (link.bytes+=reader.AvailableBytes)>64*1024*1024 || ++link.packets>120000)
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
                link.Derive(host);
                peer.Send(Combine(nonce,Mac(link.key,nonce,32)),DeliveryMethod.ReliableOrdered);
                return;
            }
            if(data.Length!=64) throw new FormatException("Invalid response");
            byte[] client=new byte[32];
            Buffer.BlockCopy(data,0,client,0,32);
            var pair=Combine(link.challenge,client);
            link.key=Mac(secret,pair,pair.Length);
            link.Derive(host);
            if(!Valid(Mac(link.key,client,32),data,32)) throw new FormatException("Authentication failed");
            // Wait for explicit acceptance before starting the host snapshot.
            link.awaitingApproval=true;
            link.started=now;
            link.ready=true;
            Send(peer,settings);
            link.ready=false;
            return;
        }
        int end=data.Length-32;
        if(lane==2)
        {
            if(end<9 || end>512 || data[0]!=(host?4:5) ||
                !Valid(Mac(link.verify,data,end),data,end))throw new FormatException("Invalid audio frame");
            long sequence=BitConverter.ToInt64(data,1);
            if(sequence<=link.received[2])return;
            link.received[2]=sequence;
            PavXVoice.Receive(peer,PavXCipher.Open(link.decrypt,data,9,end-9));
            return;
        }
        if(end<9 || data[0]!=((host?0:1)+2*lane) || BitConverter.ToInt64(data,1)!=link.received[lane]+1 ||
            !Valid(Mac(link.verify,data,end),data,end)) throw new FormatException("Invalid authenticated frame");
        link.received[lane]++;
        var body=PavXCipher.Open(link.decrypt,data,9,end-9);
        if(!link.ready)
        {
            if(host)
            {
                if(!link.awaitingApproval || (body.Length!=0 && (body.Length!=32 || Accepted==null)))
                    throw new FormatException("Expected session acceptance");
                Accepted?.Invoke(peer,body.Length==32?Encoding.ASCII.GetString(body):null);
                link.awaitingApproval=false;
            }
            else
            {
                if(body.Length!=4)throw new FormatException("Expected host settings");
                if(!approve(body)){peer.Disconnect();return;}
                link.ready=true;
                Send(peer,ResumeTicket==null?Array.Empty<byte>():Encoding.ASCII.GetBytes(ResumeTicket));
            }
            link.ready=true;
            joined(peer);
            return;
        }
        receive(peer,new NetDataReader(body));
    }
    public void Send(NetPeer peer,byte[] bytes,byte lane=0)
    {
        if(!links.TryGetValue(peer,out var link)||!link.ready) return;
        if(bytes.Length>262071) throw new ArgumentOutOfRangeException(nameof(bytes));
        bytes=PavXCipher.Seal(link.encrypt,bytes,bytes.Length);
        var packet=new byte[bytes.Length+41];
        packet[0]=(byte)((host?1:0)+2*lane);
        Buffer.BlockCopy(BitConverter.GetBytes(++link.sent[lane]),0,packet,1,8);
        Buffer.BlockCopy(bytes,0,packet,9,bytes.Length);
        int end=packet.Length-32;
        Buffer.BlockCopy(Mac(link.sign,packet,end),0,packet,end,32);
        peer.Send(packet,lane,lane==2?DeliveryMethod.Sequenced:DeliveryMethod.ReliableOrdered);
    }
}
#endif
