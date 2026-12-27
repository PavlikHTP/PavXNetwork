using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

// Standalone test, compiled with the same Mono references as the editor package.
static class ProjectSync
{
    const int MiB=1024*1024;
    static readonly string Root=Path.Combine(Path.GetTempPath(),"pavx-test-"+Guid.NewGuid().ToString("N"));
    static readonly string Source=Path.Combine(Root,"src");

    static void Check(bool ok,string reason)
    {
        if(!ok)throw new Exception(reason);
    }

    static PavXProjectTransfer Copy(string name,params string[] previous)
    {
        var host=new PavXProjectTransfer(true,Source,Array.Empty<string>());
        var target=Path.Combine(Root,name);
        var client=new PavXProjectTransfer(false,target+".partial",previous.Select(p=>Path.Combine(Root,p)).ToArray());
        var secret=Guid.NewGuid().ToString("N");
        var task=Task.Run(()=>host.Run("",0,secret,IPAddress.Loopback));
        try
        {
            Check(SpinWait.SpinUntil(()=>host.ListeningPort!=0 || task.IsCompleted,5000),"Listener timeout");
            if(task.IsCompleted)task.GetAwaiter().GetResult();
            var download=Task.Run(()=>client.Run("127.0.0.1",host.ListeningPort,secret));
            Check(Task.WaitAll(new[]{task,download},60000),"TCP timeout");
            Check(client.Published,"No published copy");
            foreach(string path in Directory.EnumerateFiles(Source,"*",SearchOption.AllDirectories))
            {
                string copy=target+path.Substring(Source.Length);
                if(path.EndsWith(".env"))Check(!File.Exists(copy),"Private file copied");
                else Check(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(copy)),path);
            }
            Console.WriteLine(name+" | "+client.Stats);
            return client;
        }
        finally {host.Cancel();client.Cancel();}
    }

    static void Main()
    {
        Directory.CreateDirectory(Root);
        try
        {
            var assets=Directory.CreateDirectory(Path.Combine(Source,"Assets")).FullName;
            Directory.CreateDirectory(Path.Combine(Source,"ProjectSettings"));
            File.WriteAllText(Path.Combine(Source,"ProjectSettings/ProjectVersion.txt"),"test");
            File.WriteAllText(Path.Combine(assets,".env"),"excluded");
            File.WriteAllText(Path.Combine(assets,"empty"),"");
            for(int i=0;i<1100;i++)File.WriteAllText(Path.Combine(assets,i+".mat"),new string('a',1000));
            var random=new Random(7);
            var bytes=new byte[17*MiB+123];
            random.NextBytes(bytes);
            var model=Path.Combine(assets,"model.fbx");
            File.WriteAllBytes(model,bytes);
            var first=Copy("first");
            Check(first.BytesOnWire<bytes.Length+256*1024,"Expected compressible materials");
            var repeat=Copy("repeat","first");
            Check(repeat.ReusedBytes>=bytes.Length+1100000 && repeat.BytesOnWire<256*1024,"Repeat sent payload");
            bytes[MiB+2]^=1;
            File.WriteAllBytes(model,bytes);
            var delta=Copy("delta","first");
            Check(delta.BytesOnWire>=MiB && delta.BytesOnWire<MiB+256*1024,"Expected one changed block");
            var partial=Directory.CreateDirectory(Path.Combine(Root,"cut.partial","Assets")).FullName;
            bytes[0]^=1;
            File.WriteAllBytes(Path.Combine(partial,"model.fbx"),bytes.Take(10*MiB+4).ToArray());
            var resumed=Copy("resumed","cut.partial");
            Check(resumed.ReusedBytes==9*MiB,"Bad or incomplete block was reused");
            foreach(var bad in new[]{"Assets/../evil","Packages/c:/test","Assets/con.txt","Assets/a\\b","Library/abc","Assets/secrets.json","Assets/.git/config"})
            {
                try { PavXProjectPaths.ValidateName(bad); throw new Exception("Path accepted: "+bad); }
                catch(InvalidDataException){}
            }
            try { PavXLz4.Decode(new byte[]{0,0,0},3,new byte[4],4); throw new Exception("Invalid offset accepted"); }
            catch(InvalidDataException){}
            Console.WriteLine("PASS");
        }
        finally {Directory.Delete(Root,true);}
    }
}
