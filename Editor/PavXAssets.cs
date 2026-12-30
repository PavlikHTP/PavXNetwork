#if UNITY_EDITOR
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using UnityEngine;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
public static partial class PavXAssets
{
    public static string Digest(byte[] bytes)
    {
        using(var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","");
    }
    static bool ValidId(string id) => id!=null && Regex.IsMatch(id,@"\A[a-f0-9]{32}\z");
    internal static bool Safe(string path)
    {
        if(PavXTeam.Ignored(path) || string.IsNullOrEmpty(path) || !path.StartsWith("Assets/",StringComparison.Ordinal) ||
            path.Contains("..") || path.Contains("\\"))return false;
        for(var p=path;p!=null && p!="Assets";p=Path.GetDirectoryName(p)?.Replace('\\','/'))
            if((File.Exists(p)||Directory.Exists(p)) && (File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }

    internal static bool DiskSpace(long bytes)
    {
        try { return new DriveInfo(Path.GetPathRoot(Application.dataPath)).AvailableFreeSpace-64L*1024*1024>=bytes; }
        catch(IOException){ return false; }
    }
}
#endif
