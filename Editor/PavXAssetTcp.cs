#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteNetLib;

// Each guest opens one bidirectional project stream.
// The routing prefix is public. The session-derived secret stays off the wire.
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXAssetTcp
{
    internal sealed class Pipe : IDisposable
    {
        readonly string secret;
        readonly byte[] prefix;
        readonly IPEndPoint remote;
        readonly bool host;
        readonly TaskCompletionSource<TcpClient> accepted=new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly CancellationTokenSource stop=new();
        TcpClient socket;
        PavXProjectChannel channel;
        internal CancellationToken Token {get;}
        internal string Route=>Convert.ToBase64String(prefix);

        internal Pipe(IPEndPoint remote,bool host,string secret)
        {
            this.host=host;
            this.remote=remote;
            this.secret=secret;
            Token=stop.Token;
            using var sha=SHA256.Create();
            prefix=sha.ComputeHash(Encoding.ASCII.GetBytes(secret));
        }

        internal bool Attach(TcpClient client)
        {
            if(socket!=null || Token.IsCancellationRequested)return false;
            socket=client;
            return accepted.TrySetResult(client);
        }

        // Called by a single worker at a time, never from Unity's update loop.
        internal PavXProjectChannel Open()
        {
            Token.ThrowIfCancellationRequested();
            if(channel!=null)return channel;
            if(host)
            {
                if(!accepted.Task.Wait(30000,Token))throw new TimeoutException("Asset TCP connection timed out. Check the host TCP port.");
            }
            else
            {
                var client=new TcpClient();
                lock(stop)
                {
                    if(Token.IsCancellationRequested){client.Dispose();throw new OperationCanceledException();}
                    socket=client;
                }
                if(!client.ConnectAsync(remote.Address,remote.Port).Wait(30000,Token))
                    throw new TimeoutException("Cannot connect to TCP "+remote);
            }
            socket.NoDelay=true;
            socket.ReceiveTimeout=socket.SendTimeout=30000;
            var stream=socket.GetStream();
            if(!host)stream.Write(prefix,0,prefix.Length);
            var connection=new PavXProjectChannel(stream,host,secret);
            try
            {
                connection.Authenticate(host);
                socket.ReceiveTimeout=socket.SendTimeout=600000;
                lock(stop)
                {
                    Token.ThrowIfCancellationRequested();
                    channel=connection;
                }
                return connection;
            }
            catch {connection.Dispose();throw;}
        }

        public void Dispose()
        {
            lock(stop)
            {
                stop.Cancel();
                socket?.Close();
                channel?.Dispose();
            }
        }
    }

    static TcpListener listener;
    static readonly Dictionary<NetPeer,Pipe> pipes=new();
    static readonly Dictionary<string,Pipe> routes=new();
    static readonly List<(TcpClient client,double expires)> waiting=new();
    internal static int Port=>((IPEndPoint)listener.LocalEndpoint).Port;
    internal static bool Listen(int port,bool local)
    {
        try
        {
            listener=new TcpListener(local?IPAddress.Loopback:IPAddress.Any,port);
            listener.ExclusiveAddressUse=true;
            listener.Start(64);
            return true;
        }
        catch(SocketException ex)
        {
            UnityEngine.Debug.LogWarning($"[PavX] Cannot bind asset TCP port {port}: {ex.Message}");
            PavXLogManager.Log($"Cannot host project transfers on TCP {port}. {ex.Message}",NetLogType.Error);
            return false;
        }
    }
    internal static void Register(NetPeer peer,bool host,PavXWire wire)
    {
        var pipe=new Pipe(new IPEndPoint(peer.Address,peer.Port),host,wire.AssetSecret(peer));
        pipes.Add(peer,pipe);
        if(host)routes.Add(pipe.Route,pipe);
    }
    internal static Pipe Snapshot(NetPeer peer,bool host,string secret)
    {
        var pipe=new Pipe(new IPEndPoint(peer.Address,peer.Port),host,secret);
        if(host)routes.Add(pipe.Route,pipe);
        return pipe;
    }
    internal static void Release(Pipe pipe)
    {
        routes.Remove(pipe.Route);
        pipe.Dispose();
    }
    internal static Pipe Get(NetPeer peer)=>pipes[peer];
    internal static void Poll(double now)
    {
        if(listener==null)return;
        try
        {
            while(waiting.Count<64 && listener.Pending())
                waiting.Add((listener.AcceptTcpClient(),now+5));
        }
        catch(SocketException ex){UnityEngine.Debug.LogWarning(ex.Message);}
        for(int i=waiting.Count-1;i>=0;i--)
        {
            var (client,expires)=waiting[i];
            try
            {
                if(client.Available<32 && now<expires)continue;
                if(now<expires)
                {
                    // TCP may arrive before the approval datagram has registered this route.
                    var prefix=new byte[32];
                    if(client.Client.Receive(prefix,SocketFlags.Peek)!=32)continue;
                    string route=Convert.ToBase64String(prefix);
                    if(!routes.TryGetValue(route,out var pipe))continue;
                    PavXProjectChannel.ReadAll(client.GetStream(),prefix,0,32);
                    waiting.RemoveAt(i);
                    if(pipe.Attach(client))
                    {
                        routes.Remove(route);
                        continue;
                    }
                }
            }
            catch(Exception){if(i<waiting.Count && waiting[i].client==client)waiting.RemoveAt(i);}
            if(i<waiting.Count && waiting[i].client==client)waiting.RemoveAt(i);
            client.Close();
        }
    }
    internal static void Close(NetPeer peer)
    {
        if(!pipes.TryGetValue(peer,out var pipe))return;
        pipes.Remove(peer);
        routes.Remove(pipe.Route);
        pipe.Dispose();
    }
    internal static void Reset()
    {
        listener?.Stop();listener=null;
        foreach(var item in waiting)item.client.Close();
        waiting.Clear();
        foreach(var pipe in pipes.Values)pipe.Dispose();
        pipes.Clear();routes.Clear();
    }
}
#endif
