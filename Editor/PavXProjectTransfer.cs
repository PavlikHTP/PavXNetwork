#if UNITY_EDITOR
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using static PavXProjectPaths;
using static PavXProjectChannel;

// Runs on one worker. No Unity APIs or writes to previous copies.
internal sealed class PavXProjectTransfer
{
    const int MaxFiles = 1000000, MaxEntries = 1024, BatchBytes = 16*Capacity;
    readonly UTF8Encoding Utf8 = new UTF8Encoding(false,true);
    readonly CancellationTokenSource cancel = new CancellationTokenSource();
    readonly byte[] batch = new byte[BatchBytes];
    readonly bool host;
    readonly string root;
    readonly string[] previous;
    PavXProjectChannel channel;
    SHA256 hash;
    long total, processed, reused, wireBytes, saved;
    int count, completed;
    internal bool Published { get; private set; }
    internal long ReusedBytes => reused;
    internal long BytesOnWire => wireBytes;
    internal volatile int ListeningPort;
    internal volatile bool Authenticated;
    internal volatile string Status = "Starting";
    internal float Progress => total==0 ? 0 : (float)processed / total;
    internal string Details => $"{completed:N0} / {count:N0} files   |   {processed/1048576d:N1} / {total/1048576d:N1} MiB";
    internal string Stats => $"TCP {wireBytes/1048576d:N2} MiB   |   Reused {reused/1048576d:N2} MiB   |   LZ4 saved {saved/1048576d:N2} MiB";

    internal PavXProjectTransfer(bool hosting,string path,string[] bases)
    {
        host=hosting;
        if(!host && !path.EndsWith(".partial",StringComparison.Ordinal))
            throw new ArgumentException("Expected a staging folder");
        root=path;
        previous=bases;
    }

    internal void Cancel() => cancel.Cancel();
    void Check() => cancel.Token.ThrowIfCancellationRequested();

    internal void Run(string ip,int port,string password,IPAddress bind=null)
    {
        using var socket = Connect(ip,port,bind??IPAddress.Any);
        using var stop=cancel.Token.Register(socket.Close);
        Check();
        socket.NoDelay=true;
        socket.ReceiveTimeout=socket.SendTimeout=30000;
        Status="Authenticating";
        using var link=new PavXProjectChannel(socket.GetStream(),host,password);
        channel=link;
        link.Authenticate(host);
        Authenticated=true;
        socket.ReceiveTimeout=socket.SendTimeout=600000;
        using var sha=SHA256.Create();
        hash=sha;
        if(host)Share();else Download();
        Measure();
    }

    TcpClient Connect(string ip,int port,IPAddress bind)
    {
        if(host)
        {
            var listener=new TcpListener(bind,port);
            listener.Start(1);
            ListeningPort=((IPEndPoint)listener.LocalEndpoint).Port;
            Status="Waiting for one TCP client";
            using var stop=cancel.Token.Register(listener.Stop);
            try { Check(); return listener.AcceptTcpClient(); }
            finally { listener.Stop(); }
        }
        Status="Connecting via TCP";
        var socket=new TcpClient(AddressFamily.InterNetwork);
        using var abort=cancel.Token.Register(socket.Close);
        try
        {
            Check();
            var address=ip=="localhost"?IPAddress.Loopback:IPAddress.Parse(ip);
            socket.Connect(address,port);
            return socket;
        }
        catch { socket.Close(); throw; }
    }

    sealed class Block
    {
        public string Name;
        public long Size, Offset;
        public int Start, Length;
        public byte[] Hash;
        public bool Needed;
    }

    void Measure()
    {
        wireBytes=channel.WireBytes;
        saved=channel.Saved;
    }

    void Advance(Block b)
    {
        if(!b.Needed)reused+=b.Length;
        processed+=b.Length;
        if(b.Offset+b.Length==b.Size)completed++;
        Measure();
    }

    void Share()
    {
        Status="Indexing saved files";
        var files=new List<(string name,long size,long stamp)>();
        var ignore=Ignore.Load(root);
        foreach(var dir in Roots)
        foreach(var name in Walk(root,dir,ignore))
        {
            Check();
            var item=new FileInfo(CheckedPath(root,name,false));
            if(count>=MaxFiles)throw new IOException("Project exceeds 1,000,000 files");
            files.Add((name,item.Length,item.LastWriteTimeUtc.Ticks));
            total=checked(total+item.Length);
            count++;
        }
        if(!files.Any(x=>x.name=="ProjectSettings/ProjectVersion.txt"))throw new IOException("Missing Unity project version");
        using var output=new MemoryStream(channel.Data,true);
        using var writer=new BinaryWriter(output,Utf8,true);
        writer.Write(count);
        writer.Write(total);
        channel.Send(Op.Summary,12);

        var blocks=new List<Block>();
        int used=0;
        output.Position=4;
        foreach(var file in files)
        {
            Check();
            var path=CheckedPath(root,file.name,false);
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(input.Length!=file.size || File.GetLastWriteTimeUtc(path).Ticks!=file.stamp)
                throw new IOException("File changed during transfer: "+file.name);
            byte[] name=Utf8.GetBytes(file.name);
            do
            {
                Check();
                int length=(int)Math.Min(Capacity,file.size-input.Position);
                if(blocks.Count==MaxEntries || used+length>BatchBytes || output.Position+name.Length+52>Capacity)
                {
                    Offer(blocks,writer);
                    blocks.Clear();
                    used=0;
                    output.Position=4;
                }
                Status="Hashing saved files";
                long offset=input.Position;
                ReadAll(input,batch,used,length);
                writer.Write(name.Length);
                writer.Write(name);
                writer.Write(file.size);
                writer.Write(offset);
                writer.Write(hash.ComputeHash(batch,used,length));
                blocks.Add(new Block{Size=file.size,Offset=offset,Length=length,Start=used});
                used+=length;
            } while(input.Position<file.size);
        }
        if(blocks.Count>0)Offer(blocks,writer);
        Status="Waiting for verification";
        channel.Send(Op.End,0);
        channel.Receive(Op.Receipt,0);
    }

    void Offer(List<Block> blocks,BinaryWriter writer)
    {
        int length=(int)writer.BaseStream.Position;
        writer.BaseStream.Position=0;
        writer.Write(blocks.Count);
        channel.Send(Op.Index,length);
        Status="Comparing SHA-256 hashes";
        channel.Receive(Op.Need,blocks.Count);
        for(int i=0;i<blocks.Count;i++)
        {
            if(channel.Data[i]>1)throw new InvalidDataException("Invalid block request");
            blocks[i].Needed=channel.Data[i]!=0;
        }
        Status="Sending changed blocks";
        int fill=0;
        foreach(var b in blocks)
        {
            Check();
            if(b.Needed)
            {
                if(fill+b.Length>Capacity){channel.Send(Op.Payload,fill);fill=0;}
                Buffer.BlockCopy(batch,b.Start,channel.Data,fill,b.Length);
                fill+=b.Length;
            }
            Advance(b);
        }
        if(fill>0)channel.Send(Op.Payload,fill);
    }

    bool Reuse(Block b)
    {
        if(b.Length==0)return true;
        foreach(string basis in previous)
        {
            try
            {
                if(!File.Exists(Path.Combine(basis,b.Name)))continue;
                using var input=File.OpenRead(CheckedPath(basis,b.Name,false));
                if(input.Length<b.Offset+b.Length)continue;
                input.Position=b.Offset;
                ReadAll(input,batch,b.Start,b.Length);
                if(hash.ComputeHash(batch,b.Start,b.Length).SequenceEqual(b.Hash))return true;
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }
        return false;
    }

    void Download()
    {
        Status="Waiting for project index";
        channel.Receive(Op.Summary,12);
        count=BitConverter.ToInt32(channel.Data,0);
        total=BitConverter.ToInt64(channel.Data,4);
        if(count<1 || count>MaxFiles || total<0)throw new InvalidDataException("Invalid project size");
        if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace-64*1024*1024<total)
            throw new IOException("Insufficient free space for a separate copy");
        if(Directory.Exists(root) || File.Exists(root))throw new IOException("Destination exists");
        Directory.CreateDirectory(root);
        FileStream output=null;
        string openName=null;
        long next=0,size=0,announced=0;
        int started=0;
        try
        {
            while(completed<count)
            {
                Check();
                Status="Verifying local files";
                int length=channel.Receive(Op.Index);
                using var index=new MemoryStream(channel.Data,0,length,false);
                using var reader=new BinaryReader(index,Utf8);
                int entries=reader.ReadInt32(), used=0;
                if(entries<1 || entries>MaxEntries)throw new InvalidDataException("Invalid index length");
                var blocks=new List<Block>(entries);
                for(int i=0;i<entries;i++)
                {
                    Check();
                    int bytes=reader.ReadInt32();
                    if(bytes<1 || bytes>8192)throw new InvalidDataException("Invalid path length");
                    string name=Utf8.GetString(reader.ReadBytes(bytes));
                    var b=new Block{Name=name, Size=reader.ReadInt64(), Offset=reader.ReadInt64(), Start=used, Hash=reader.ReadBytes(32)};
                    if(b.Hash.Length!=32)throw new EndOfStreamException();
                    if(next==0)
                    {
                        if(++started>count || b.Size<0 || b.Size>total-announced)throw new InvalidDataException("Invalid file length");
                        ValidateName(name);
                        openName=name;
                        size=b.Size;
                        announced+=size;
                    }
                    if(b.Offset!=next || b.Size!=size || name!=openName)throw new InvalidDataException("Invalid file sequence");
                    b.Length=(int)Math.Min(Capacity,size-next);
                    used+=b.Length;
                    if(used>BatchBytes)throw new InvalidDataException("Oversized batch");
                    next+=b.Length;
                    if(next==size)next=0;
                    blocks.Add(b);
                }
                if(index.Position!=index.Length)throw new InvalidDataException("Trailing index data");
                for(int i=0;i<entries;i++)
                {
                    Check();
                    blocks[i].Needed=!Reuse(blocks[i]);
                    channel.Data[i]=(byte)(blocks[i].Needed?1:0);
                }
                channel.Send(Op.Need,entries);
                Status="Assembling verified files";
                int cursor=0, available=0;
                foreach(var b in blocks)
                {
                    Check();
                    if(b.Needed)
                    {
                        if(available==0){available=channel.Receive(Op.Payload);cursor=0;}
                        if(available<b.Length)throw new InvalidDataException("Truncated payload");
                        Buffer.BlockCopy(channel.Data,cursor,batch,b.Start,b.Length);
                        available-=b.Length;
                        cursor+=b.Length;
                    }
                    if((b.Needed || b.Length==0) && !hash.ComputeHash(batch,b.Start,b.Length).SequenceEqual(b.Hash))
                        throw new InvalidDataException("SHA-256 mismatch: "+b.Name);
                    if(b.Offset==0)output=new FileStream(CheckedPath(root,b.Name,true),FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    output.Write(batch,b.Start,b.Length);
                    if(b.Offset+b.Length==b.Size){output.Dispose();output=null;}
                    Advance(b);
                }
                if(available!=0)throw new InvalidDataException("Trailing payload");
            }
        }
        finally { output?.Dispose(); }
        channel.Receive(Op.End,0);
        if(processed!=total || !File.Exists(Path.Combine(root,"ProjectSettings/ProjectVersion.txt")))
            throw new IOException("Incomplete Unity project");
        Directory.CreateDirectory(Path.Combine(root,"Assets"));
        Check();
        Directory.Move(root,root.Substring(0,root.Length-".partial".Length));
        Published=true;
        channel.Send(Op.Receipt,0);
    }
}
#endif
