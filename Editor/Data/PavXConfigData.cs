#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

public enum PavXMode { SceneOnly, CollaborativeProject }

[Serializable]
public class PavXConfigData
{
    public string ip = "127.0.0.1";
    public int port = 9050;
    public string nickname = "Developer";
    public Color userColor = Color.cyan;
    public int maxPlayers = 10;
    public int syncInterval = 15;
    public bool host, viewers;
    public PavXMode mode;
}

internal static class PavXProfiles
{
    public static string Folder => PavXLocalTest.IsClient
        ? Path.GetFullPath(Path.Combine(Application.dataPath,"../Library/PavXProfiles"))
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"PavXEngine","Configs");
    public static bool Valid(string name) =>
        !string.IsNullOrWhiteSpace(name) && name==name.Trim() && Regex.IsMatch(name,@"\A[\w -]{1,60}\z") &&
        !Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$",RegexOptions.IgnoreCase);

    static string FileName(string name)
    {
        if(!Valid(name))throw new ArgumentException("Use 1–60 letters, digits, spaces, underscores or hyphens.");
        return Path.Combine(Folder,name+".json");
    }

    public static PavXConfigData Read(string name,bool backup=false)
    {
        var path=FileName(name)+(backup?".bak":"");
        if(!File.Exists(path) && !backup && !File.Exists(path+".bak"))return new PavXConfigData();
        var data=new PavXConfigData();
        var json=File.ReadAllText(path);
        if(string.IsNullOrWhiteSpace(json) || !json.Contains("\"port\""))throw new InvalidDataException("Incomplete profile");
        JsonUtility.FromJsonOverwrite(json,data);
        // Old Full Project Sync profiles must never start sharing automatically.
        if((int)data.mode==2)data.mode=PavXMode.SceneOnly;
        if(data.port<1 || data.port>65535 || !Enum.IsDefined(typeof(PavXMode),data.mode))
            throw new InvalidDataException("Invalid profile port or sync mode");
        data.syncInterval=Mathf.Clamp(data.syncInterval,5,100);
        data.maxPlayers=Mathf.Clamp(data.maxPlayers,1,32);
        return data;
    }

    public static void Save(string name,PavXConfigData data)
    {
        if(data.port<1 || data.port>65535)throw new ArgumentException("Port must be 1–65535");
        string path=FileName(name);
        Directory.CreateDirectory(Folder);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,JsonUtility.ToJson(data,true),new UTF8Encoding(false));
            if(File.Exists(path))File.Replace(temp,path,path+".bak");
            else File.Move(temp,path);
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
}
#endif
