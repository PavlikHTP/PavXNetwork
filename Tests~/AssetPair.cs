using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Core=PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static class AssetPair
{
    static bool host;
    static string dir,local,remote;
    static int step;
    static double start;
    static long initial;
    static string Hash(string path)
    {
        using var sha=SHA256.Create();
        using var file=File.OpenRead(path);
        return Convert.ToBase64String(sha.ComputeHash(file));
    }
    // A tiny picture with legal private ancillary PNG chunks. Exercise incompressible
    // file transfer without turning this into a GPU or texture resolution benchmark.
    static void Picture(string path,int mib)
    {
        var tex=new Texture2D(8,8,TextureFormat.RGBA32,false);
        var png=tex.EncodeToPNG();
        UnityEngine.Object.DestroyImmediate(tex);
        using var output=File.Create(path);
        output.Write(png,0,png.Length-12);
        var table=new uint[256];
        for(uint i=0;i<256;i++)
        {
            uint v=i;
            for(int j=0;j<8;j++)v=(v&1)==1?0xedb88320u^(v>>1):v>>1;
            table[i]=v;
        }
        void Number(uint n)
        {
            for(int shift=24;shift>=0;shift-=8)output.WriteByte((byte)(n>>shift));
        }
        var block=new byte[1048576];
        using var rng=RandomNumberGenerator.Create();
        for(int i=0;i<mib;i++)
        {
            rng.GetBytes(block);
            block[0]=112;block[1]=120;block[2]=65;block[3]=97;
            Number((uint)block.Length-4);
            output.Write(block,0,block.Length);
            uint crc=0xffffffff;
            foreach(byte b in block)crc=table[(crc^b)&255]^(crc>>8);
            Number(~crc);
        }
        output.Write(png,png.Length-12,12);
    }
    public static void Run()
    {
        if(!Application.isBatchMode || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAVX_TEST_DIR")))throw new Exception();
        dir=Environment.GetEnvironmentVariable("PAVX_TEST_DIR")+"/";
        host=Application.dataPath.EndsWith("Host/Assets");
        local=host?"Host":"Guest";remote=host?"Guest":"Host";
        start=EditorApplication.timeSinceStartup;
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        EditorSceneManager.SaveScene(scene,"Assets/test.unity");
        PavXProjectPaths.CreateLocalFolders(PavXTeam.Root);
        File.AppendAllText(".pavxignore","\nAssets/Editor/\nAssets/Runtime/\n");
        PavXReview.BatchApproval=entries=>true;
        PavXTeam.Configure(true);
        if(host)
        {
            CreateAssets();
            Core.StartHost(0,"AssetTestPassword","Host",Color.red,1,1,true);
            File.WriteAllText(dir+"port.tmp",Core.Manager.LocalPort.ToString());
            File.Move(dir+"port.tmp",dir+"port");
        }
        EditorApplication.update+=Tick;
    }
    static void CreateAssets()
    {
        string file="Assets/"+local+".png";
        Picture(file,host?300:260);
        AssetDatabase.ImportAsset(file,ImportAssetOptions.ForceSynchronousImport);
        if(!AssetDatabase.LoadAssetAtPath<Texture2D>(file))throw new Exception("Test texture failed to import");
        var mat=new Material(Shader.Find("Standard"));
        mat.mainTexture=AssetDatabase.LoadAssetAtPath<Texture2D>(file);
        AssetDatabase.CreateAsset(mat,"Assets/"+local+".mat");
        var cube=GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.GetComponent<Renderer>().sharedMaterial=mat;
        PrefabUtility.SaveAsPrefabAsset(cube,"Assets/"+local+".prefab");
        UnityEngine.Object.DestroyImmediate(cube);
        string guid=AssetDatabase.AssetPathToGUID("Assets/"+local+".prefab");
        File.WriteAllLines(dir+local,new[]{guid,AssetDatabase.AssetPathToGUID(file),Hash(file)});
    }
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup-start>260)throw new Exception("Timeout at step "+step+" "+PavXTeam.Status);
            if(!host && step==0 && File.Exists(dir+"port"))
            {
                Core.JoinSavedScene("127.0.0.1",int.Parse(File.ReadAllText(dir+"port")),"AssetTestPassword","Guest",Color.blue,true);
                step=1;
            }
            if(step==3)
            {
                if(host)
                {
                    if(!File.Exists(dir+"cancelled"))return;
                }
                else
                {
                    if(PavXTeam.ReceivedBytes-initial<8*1048576)return;
                    Core.Stop();
                    if(File.Exists("Assets/Cancel.png"))throw new Exception("Partial asset imported");
                    File.WriteAllText(dir+"cancelled","ok");
                }
                Debug.Log("PASS AssetPair");EditorApplication.Exit(0);return;
            }
            if(!Core.Ready || Core.Peers.Count==0 || PavXRecovery.Receiving)return;
            if(step<2)
            {
                string path="Assets/"+remote;
                if(!File.Exists(path+".prefab") || !File.Exists(path+".png"))return;
                var info=File.ReadAllLines(dir+remote);
                var texture=AssetDatabase.GUIDToAssetPath(info[1]);
                var root=AssetDatabase.LoadAssetAtPath<GameObject>(path+".prefab");
                if(!root || texture!=path+".png" || AssetDatabase.AssetPathToGUID(path+".prefab")!=info[0] ||
                   !root.GetComponent<Renderer>().sharedMaterial.mainTexture ||
                   AssetDatabase.GetAssetPath(root.GetComponent<Renderer>().sharedMaterial.mainTexture)!=texture ||
                   new FileInfo(texture).Length<=256L*1024*1024 || Hash(texture)!=info[2] ||
                   Directory.Exists("Assets/PavXShared"))throw new Exception("Asset mismatch");
                if(!host)CreateAssets();
                initial=PavXTeam.ReceivedBytes;
                File.WriteAllText(dir+local+".ok","ok");
                step=2;
            }
            if(!File.Exists(dir+remote+".ok"))return;
            if(host)
            {
                Picture(dir+"cancel.tmp",270);
                File.Move(dir+"cancel.tmp","Assets/Cancel.png");
                AssetDatabase.ImportAsset("Assets/Cancel.png");
            }
            step=3;
        }
        catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
}
