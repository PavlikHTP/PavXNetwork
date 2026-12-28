using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using LiteNetLib;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Core = PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXHealth
{
    [Serializable]
    sealed class Sample
    {
        public string unity, pipeline, packages, layers, layout;
        public int objects, missingScripts, missingMaterials, brokenShaders;
        public bool assets, scripts;
        public string Summary => $"{unity}   ·   {pipeline}\n{objects:N0} objects\n{missingScripts} missing scripts   ·   {missingMaterials} empty material slots\n{brokenShaders} missing or unsupported shaders";
    }

    static readonly Dictionary<(int,string),double> next = new();
    static Sample local;
    static string pending;
    public static string Report { get; private set; } = "No checks run yet.";

    internal static void Reset()
    {
        local=null;
        pending=null;
        next.Clear();
        Report="Run checks to inspect the current scene.";
    }
    internal static void Close(int id)
    {
        if (!Core.IsServer) Reset();
        next.Remove((id,"scan"));
        next.Remove((id,"reload"));
    }

    static string Digest(IEnumerable<string> items) =>
        PavXAssets.Digest(Encoding.UTF8.GetBytes(string.Join("\n", items)));

    static Sample Capture()
    {
        var pipeline=GraphicsSettings.currentRenderPipeline;
        var scene=SceneManager.GetActiveScene();
        var objects=Core.Ready ? PavXHierarchyManager.SceneObjects() : scene.GetRootGameObjects()
            .SelectMany(root=>root.GetComponentsInChildren<Transform>(true)).Select(t=>t.gameObject).ToArray();
        var result=new Sample {
            unity=Application.unityVersion,
            pipeline=pipeline ? pipeline.GetType().Name : "Built-in",
            packages=Digest(UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages()
                .Select(p=>p.name+"@"+p.version).OrderBy(n=>n,StringComparer.Ordinal)),
            layers=Digest(Enumerable.Range(0,32).Select(LayerMask.LayerToName)),
            assets=PavXAssets.Enabled, scripts=PavXGuard.AllowScripts, objects=objects.Length
        };
        var layout=new List<string>(objects.Length);
        var parts=new List<Component>();
        var materials=new List<Material>();
        foreach (var go in objects)
        {
            go.GetComponents(parts);
            var identity=go.GetComponent<PavXIdentity>();
            var parent=go.transform.parent;
            var parentId=parent ? parent.GetComponent<PavXIdentity>() : null;
            var line=new StringBuilder(identity ? identity.NetworkId : "-")
                .Append('|').Append(parentId ? parentId.NetworkId : "-").Append('|').Append(go.name);
            foreach (var c in parts)
            {
                if (c is PavXIdentity) continue;
                if (!c) {result.missingScripts++;continue;}
                line.Append('|').Append(c.GetType().FullName);
                if (c is not Renderer renderer) continue;
                renderer.GetSharedMaterials(materials);
                foreach (var mat in materials)
                {
                    if (!mat) result.missingMaterials++;
                    else if (!mat.shader || !mat.shader.isSupported || mat.shader.name=="Hidden/InternalErrorShader") result.brokenShaders++;
                }
            }
            layout.Add(line.ToString());
        }
        layout.Sort(StringComparer.Ordinal);
        result.layout=Digest(layout);
        return result;
    }

    internal static void Scan()
    {
        try
        {
            local=Capture();
            Report="Local   ·   "+DateTime.Now.ToString("HH:mm:ss")+"\n"+local.Summary;
            if (!Core.Ready || Core.IsServer) return;
            pending=Guid.NewGuid().ToString("N");
            Report+="\n\nWaiting for host…";
            Core.SendMessage(new PavXHealthMessage {Op="scan", Data=pending});
        }
        catch (Exception e) { Report="Check failed. "+e.Message; }
    }

    internal static void RequestReload()
    {
        if (!Core.Ready || Core.IsServer || !EditorUtility.DisplayDialog("Replace live scene?",
            "This requests a new snapshot and retries supported assets. Local unsynced edits stay in a backup. Only continue if the host has the version you need.","Request snapshot","Cancel")) return;
        pending=null;
        Report="Requested a new snapshot. Run checks again after loading.";
        Core.SendMessage(new PavXHealthMessage {Op="reload"});
    }

    internal static void Receive(PavXHealthMessage msg, NetPeer peer)
    {
        if (!Core.Ready || !Core.Peers.ContainsKey(peer.Id)) return;
        if (Core.IsServer)
        {
            if (msg.Op!="scan" && msg.Op!="reload") return;
            if (msg.Op=="scan" && !Guid.TryParseExact(msg.Data,"N",out _)) return;
            var key=(peer.Id,msg.Op);
            double now=EditorApplication.timeSinceStartup;
            if (next.TryGetValue(key,out var deadline) && deadline>now)
            {
                Core.SendToPeer(peer,new PavXHealthMessage{Op="wait",Data=msg.Data});
                return;
            }
            next[key]=now+(msg.Op=="scan"?5:30);
            if (msg.Op=="reload")
            {
                PavXAssets.Retry(peer);
                Core.Resync(peer);
                return;
            }
            var sample=Capture();
            Core.SendToPeer(peer,new PavXHealthMessage { Op=msg.Data, Data=JsonUtility.ToJson(sample) });
            return;
        }
        if (msg.Op=="wait")
        {
            if (pending==msg.Data || (pending==null && msg.Data=="")) Report="Please wait before retrying. Checks run every 5 s and snapshots every 30 s at most.";
            return;
        }
        if (pending==null || msg.Op!=pending || msg.Data==null || msg.Data.Length>4096) return;
        pending=null;
        var host=JsonUtility.FromJson<Sample>(msg.Data);
        if(host==null)return;
        var differences=new List<string>();
        if(host.unity!=local.unity) differences.Add("Unity version");
        if(host.pipeline!=local.pipeline) differences.Add("Render pipeline");
        if(host.packages!=local.packages) differences.Add("Installed packages or versions");
        if(host.layers!=local.layers) differences.Add("Layer names or positions");
        if(host.assets!=local.assets) differences.Add("Scene asset transfer settings");
        if(host.scripts!=local.scripts) differences.Add("MonoBehaviour sync settings");
        if(host.layout!=local.layout) differences.Add("Hierarchy, object names or components");
        Report="Local\n"+local.Summary+"\n\nHost\n"+host.Summary+"\n\n"+
            (differences.Count==0?"Checked settings and structure match.":"Differences\n• "+string.Join("\n• ",differences));
    }
}
