using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using LiteNetLib;

static class SecondEditor
{
    static void Check(bool ok,string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    static void CheckLoopback()
    {
        var serverEvents=new EventBasedNetListener();
        var clientEvents=new EventBasedNetListener();
        var server=new NetManager(serverEvents) { IPv6Enabled=false, ReuseAddress=false, UpdateTime=1 };
        var client=new NetManager(clientEvents) { IPv6Enabled=false, ReuseAddress=false, UpdateTime=1 };
        bool connected=false;
        serverEvents.ConnectionRequestEvent += r=>r.AcceptIfKey("PavX-21");
        clientEvents.PeerConnectedEvent += peer=>connected=true;
        try
        {
            foreach(var manager in new[]{server,client})
            {
                Check(manager.Start(IPAddress.Loopback,IPAddress.IPv6Loopback,0),"Bind failed");
                Check(manager.LocalPort>0,"No ephemeral port");
            }
            client.Connect("127.0.0.1",server.LocalPort,"PavX-21");
            var timeout=DateTime.UtcNow.AddSeconds(5);
            while(!connected && DateTime.UtcNow<timeout)
            {
                server.PollEvents();
                client.PollEvents();
                Thread.Sleep(10);
            }
            Check(connected,"Loopback connection failed");
        }
        finally {client.Stop();server.Stop();}
    }

    static void Main()
    {
        string root=Path.Combine(Path.GetTempPath(),"pavx-local-"+Guid.NewGuid().ToString("N"));
        string source=Path.Combine(root,"Test Unity"),client=Path.Combine(root,"Test Unity - PavX Client");
        void Add(string name,string text="original")
        {
            string path=Path.Combine(source,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,text);
        }
        try
        {
            Add("ProjectSettings/ProjectVersion.txt");
            Add("Packages/manifest.json","{\"dependencies\":{\"com.pavx.network\":\"file:../../PavXNetwork\"}}");
            Add("Assets/Scenes/Main.unity");
            Add("Assets/Scenes/Main.unity.meta");
            Add("Assets/Empty.meta");
            Directory.CreateDirectory(Path.Combine(source,"Assets/Empty"));
            Add("Assets/.env");
            Add("Library/old");
            Add("PavXBackups/old.unity");
            var copy=new PavXLocalCopy(source,client);
            copy.Run();
            Check(copy.Progress==1 && PavXLocalCopy.Matches(source,client),"Missing marker");
            Check(!PavXLocalCopy.Matches(Path.Combine(root,"Different"),client),"Wrong source accepted");
            Check(!File.Exists(Path.Combine(client,"Assets/.env")) && !Directory.Exists(Path.Combine(client,"Library")) &&
                !Directory.Exists(Path.Combine(client,"PavXBackups")),"Unwanted files copied");
            Check(Directory.Exists(Path.Combine(client,"Assets/Empty")),"Lost folder");
            Check(File.ReadAllText(Path.Combine(client,"Packages/manifest.json")).Contains(root.Replace('\\','/')+"/PavXNetwork"),"External dependency broken");
            File.WriteAllText(Path.Combine(client,"Assets/Scenes/Main.unity"),"client");
            Check(File.ReadAllText(Path.Combine(source,"Assets/Scenes/Main.unity"))=="original","Shared files");
            try {copy.Run();throw new Exception("Overwrote client");} catch(IOException) {}
            Check(File.ReadAllText(Path.Combine(client,"Assets/Scenes/Main.unity"))=="client","Lost client changes");
            try {new PavXLocalCopy(source,Path.Combine(source,"client"));throw new Exception("Nested client allowed");} catch(IOException) {}
            var cancelled=new PavXLocalCopy(source,client+"2");
            cancelled.Cancel();
            try {cancelled.Run();throw new Exception("Failed cancellation");} catch(OperationCanceledException) {}
            Check(!Directory.Exists(client+"2"),"Published cancelled copy");
            Directory.CreateDirectory(Path.Combine(client,"Temp"));
            using(var file=File.Open(Path.Combine(client,"Temp/UnityLockfile"),FileMode.CreateNew,FileAccess.Write,FileShare.None))
                Check(PavXLocalCopy.IsOpen(client),"Client lock ignored");
            Check(!PavXLocalCopy.IsOpen(client),"Stale lock");
            File.Delete(Path.Combine(source,"Packages/manifest.json"));
            try {new PavXLocalCopy(source,client+"3").Run();throw new Exception("Partial manifest accepted");} catch(IOException) {}
            Check(!Directory.EnumerateDirectories(root,"*.partial-*").Any(),"Leaked staging folder");
            CheckLoopback();
            Console.WriteLine("PASS second editor: isolated copy, local dependency, reuse, cancellation, lock, cleanup, loopback");
        }
        finally { if(Directory.Exists(root)) Directory.Delete(root,true); }
    }
}
