#if UNITY_EDITOR
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// Full Project Sync v3: encrypted, authenticated TCP frames.
internal sealed class PavXProjectChannel : IDisposable
{
    internal const int Capacity = 1024*1024;
    internal enum Op : byte { Hello, Summary, Index, Need, Payload, End, Receipt }
    readonly Stream stream;
    readonly HMACSHA256 sending, receiving;
    readonly byte[] encrypt,decrypt,ciphertext=new byte[Capacity+32];
    readonly PavXLz4 codec = new PavXLz4();
    readonly byte[] encoded = new byte[Capacity];
    readonly byte[] header = new byte[17];
    readonly byte[] signature = new byte[32];
    internal readonly byte[] Data = new byte[Capacity];
    long sent, received;
    public long WireBytes { get; private set; }
    public long Saved { get; private set; }

    internal static void ReadAll(Stream input, byte[] buffer, int offset, int count)
    {
        while(count>0)
        {
            int read=input.Read(buffer,offset,count);
            if(read==0)throw new EndOfStreamException("Transfer interrupted");
            offset+=read;
            count-=read;
        }
    }

    internal PavXProjectChannel(Stream connection,bool host,string password)
    {
        stream=connection;
        var salt=new byte[64];
        var nonce=new byte[32];
        using(var rng=RandomNumberGenerator.Create())rng.GetBytes(nonce);
        Buffer.BlockCopy(nonce,0,salt,host?0:32,32);
        stream.Write(nonce,0,nonce.Length);
        ReadAll(stream,salt,host?32:0,32);
        using var keys=new Rfc2898DeriveBytes("PavX-project-v3:"+password,salt,50000,HashAlgorithmName.SHA256);
        byte[] outbound=keys.GetBytes(32), inbound=keys.GetBytes(32);
        encrypt=PavXCipher.Key(host?outbound:inbound,"tcp");
        decrypt=PavXCipher.Key(host?inbound:outbound,"tcp");
        sending=new HMACSHA256(host?outbound:inbound);
        receiving=new HMACSHA256(host?inbound:outbound);
    }

    internal void Authenticate(bool host)
    {
        if(!host)Send(Op.Hello,0);
        Receive(Op.Hello,0);
        if(host)Send(Op.Hello,0);
    }

    void Sign(HMACSHA256 mac, byte[] bytes, int length)
    {
        mac.Initialize();
        mac.TransformBlock(header,0,header.Length,null,0);
        if(length!=0)mac.TransformBlock(bytes,0,length,null,0);
        mac.TransformFinalBlock(Array.Empty<byte>(),0,0);
    }

    internal void Send(Op op,int length)
    {
        if(length<0 || length>Capacity)throw new InvalidDataException("Frame too large");
        int compressed=length>=256 ? codec.Encode(Data,length,encoded) : 0;
        bool pack=compressed>0 && compressed<=length-length/50;
        int size=pack?compressed:length;
        var body=PavXCipher.Seal(encrypt,pack?encoded:Data,size);
        size=body.Length;
        header[0]=(byte)op;
        Buffer.BlockCopy(BitConverter.GetBytes(++sent),0,header,1,8);
        Buffer.BlockCopy(BitConverter.GetBytes(length),0,header,9,4);
        Buffer.BlockCopy(BitConverter.GetBytes(size),0,header,13,4);
        Sign(sending,body,size);
        stream.Write(header,0,header.Length);
        if(size>0)stream.Write(body,0,size);
        stream.Write(sending.Hash,0,32);
        WireBytes+=size+49;
        Saved+=Math.Max(0,length-size);
    }

    internal int Receive(Op op,int expected=-1)
    {
        ReadAll(stream,header,0,header.Length);
        int length=BitConverter.ToInt32(header,9), size=BitConverter.ToInt32(header,13);
        if(header[0]!=(byte)op || BitConverter.ToInt64(header,1)!=++received ||
            length<0 || length>Capacity || size<32 || size>length+32 || (expected>=0 && expected!=length))
            throw new InvalidDataException("Unexpected project frame");
        var body=ciphertext;
        ReadAll(stream,body,0,size);
        ReadAll(stream,signature,0,32);
        Sign(receiving,body,size);
        if(!CryptographicOperations.FixedTimeEquals(receiving.Hash,signature))
            throw new InvalidDataException("Authentication failed. Check the password and plugin version.");
        body=PavXCipher.Open(decrypt,body,0,size);
        if(body.Length>length)throw new InvalidDataException("Invalid payload size");
        if(body.Length!=length)PavXLz4.Decode(body,body.Length,Data,length);
        else Buffer.BlockCopy(body,0,Data,0,length);
        WireBytes+=size+49;
        Saved+=Math.Max(0,length-size);
        return length;
    }

    public void Dispose()
    {
        sending.Dispose();
        receiving.Dispose();
    }
}
#endif
