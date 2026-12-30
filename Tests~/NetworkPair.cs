using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class NetworkPair
{
    static bool host;
    static string dir;
    static double start,until,first,previewStart,nextSample,offsetSum,maxOffset;
    static int samples;
    static long origin;
    static int step,total,dropped,blackout,changes;
    static UdpClient proxy;
    static IPEndPoint server,client;
    static readonly Queue<(byte[] bytes,IPEndPoint dest,double when)> queue=new();
    static double Now=>EditorApplication.timeSinceStartup;
    static bool Has(string key)=>File.Exists(dir+key);
    static void Flag(string key,string value="ok")
    {
        File.WriteAllText(dir+key+".tmp",value);
        File.Move(dir+key+".tmp",dir+key);
    }
    public static void Run()
    {
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR");
        if(!Application.isBatchMode || string.IsNullOrEmpty(dir))throw new Exception();
        dir+="/";
        host=Application.dataPath.EndsWith("Host/Assets");
        start=Now;
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(host)
        {
            new GameObject("Marker");
            var ps=new GameObject("Preview FX").AddComponent<ParticleSystem>();
            var main=ps.main;main.playOnAwake=false;
        }
        EditorSceneManager.SaveScene(scene,"Assets/Network.unity");
        PavXTeam.Configure(false);
        if(host)
        {
            Core.StartHost(0,"NetworkPair2026","Host",Color.red,3,1,true);
            server=new IPEndPoint(IPAddress.Loopback,Core.Manager.LocalPort);
            proxy=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
            Flag("port",((IPEndPoint)proxy.Client.LocalEndPoint).Port.ToString());
        }
        EditorApplication.update+=Tick;
    }
    static void Pump()
    {
        double now=Now;
        for(int i=0;i<512 && proxy.Available>0;i++)
        {
            IPEndPoint source=null;
            var bytes=proxy.Receive(ref source);
            bool outbound=source.Equals(server);
            if(!outbound)client=source;
            if(now<until){blackout++;continue;}
            if(++total%10==0){dropped++;continue;}
            queue.Enqueue((bytes,outbound?client:server,now+.06));
        }
        while(queue.Count>0 && queue.Peek().when<=now)
        {
            var p=queue.Dequeue();
            proxy.Send(p.bytes,p.bytes.Length,p.dest);
        }
    }
    static void Tick()
    {
        try
        {
            if(Has("failed") || Now-start>100)throw new Exception("Timeout or peer failure "+step+" "+PavXRecovery.Status);
            if(host)
            {
                Pump();
                if(step==0 && Has("ready"))
                {
                    var go=GameObject.Find("Marker");
                    for(int i=0;i<25 && changes<2000;i++)
                    {
                        go.transform.position=Vector3.right*(++changes);
                        PavXHierarchyManager.SyncTransform(go);
                    }
                    if(changes==2000)step++;
                }
                if(step==1 && Has("received"))
                {
                    if(!Has("clock"))
                    {
                        if(!PavXLivePreview.Start(GameObject.Find("Preview FX"),PavXLivePreview.Kind.Particles,duration:60))
                            throw new Exception(PavXLivePreview.Feedback);
                        Flag("clock",DateTime.UtcNow.Ticks.ToString());
                    }
                    if(!Has("preview"))return;
                    if(dropped==0)throw new Exception("No loss");
                    queue.Clear();until=Now+6;step++;
                    Core.Manager.DisconnectTimeout=2500;
                    Flag("cut");
                }
                if(Has("done"))
                {
                    if(blackout==0 || Core.Peers.Count!=1 || GameObject.Find("LocalDraft"))throw new Exception("Invalid host after retry");
                    Debug.Log($"NETWORK changes={changes} packets={total} dropped={dropped} blackout={blackout}");
                    proxy.Dispose();Flag("checked");Pass();
                }
                return;
            }
            if(step==0 && Has("port"))
            {
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"NetworkPair2026","Guest",Color.blue,true);
                Core.Manager.DisconnectTimeout=3500;
                step++;
            }
            if(step==1 && Core.Ready){Flag("ready");step++;}
            if(step==2 && GameObject.Find("Marker")?.transform.position.x==2000){Flag("received");step++;}
            if(step==3 && Has("clock") && !Has("preview") && PavXLivePreview.Active(-1))
            {
                if(previewStart==0)
                {
                    previewStart=Now;
                    nextSample=Now+.5;
                    origin=long.Parse(File.ReadAllText(dir+"clock"));
                }
                if(Now>=nextSample)
                {
                    nextSample=Now+.1;
                    double expected=(DateTime.UtcNow.Ticks-origin)/(double)TimeSpan.TicksPerSecond;
                    double actual=PavXLivePreview.Position(-1);
                    double error=1000*Math.Abs(expected-actual);
                    offsetSum+=error;maxOffset=Math.Max(maxOffset,error);
                    if(++samples==30)
                    {
                        Debug.Log($"NETWORK preview samples={samples} mean={offsetSum/samples:F1} ms max={maxOffset:F1} ms");
                        if(offsetSum/samples>100 || maxOffset>350)throw new Exception("Excessive preview drift");
                        Flag("preview");
                    }
                }
            }
            if(step==3 && Has("cut"))
            {
                new GameObject("LocalDraft");
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                first=Now;step++;
            }
            if(step==4 && !Core.Ready)
            {
                if(PavXLivePreview.Active(-1))throw new Exception("Preview leaked after outage");
                if(!GameObject.Find("LocalDraft"))throw new Exception("Local scene lost");
                new GameObject("OfflineChange");
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                step++;
            }
            if(step==5 && Core.Ready)
            {
                if(GameObject.Find("LocalDraft") || !GameObject.Find("Marker") || GameObject.Find("Marker").transform.position.x!=2000)
                    throw new Exception("Reconnect state");
                bool safe=false;
                foreach(string file in Directory.GetFiles(PavXRecovery.Folder,"*-before-swap.unity"))
                {
                    var text=File.ReadAllText(file);
                    if(text.Contains("LocalDraft") && text.Contains("OfflineChange"))safe=true;
                }
                if(!safe || !Array.Exists(PavXCrashRecovery.Entries(),e=>e.reason=="before-swap" &&
                    File.ReadAllText(e.PathOnDisk).Contains("OfflineChange")))throw new Exception("Draft not saved");
                Debug.Log($"NETWORK restored in {Now-first:F2}s with local draft");
                Flag("done");step++;
            }
            if(step==6 && Has("checked"))Pass();
        }
        catch(Exception ex){Debug.LogException(ex);if(!Has("failed"))Flag("failed");EditorApplication.Exit(1);}
    }
    static void Pass(){EditorApplication.update-=Tick;Debug.Log("PASS NetworkPair");EditorApplication.Exit(0);}
}
