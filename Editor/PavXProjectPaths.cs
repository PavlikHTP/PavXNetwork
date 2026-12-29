#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

internal static class PavXProjectPaths
{
    internal static readonly string[] Roots = { "Assets", "Packages", "ProjectSettings" };
    static readonly Regex Reserved = new Regex(@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase);
    static readonly Regex Private = new Regex(@"^(\.git|\.svn|\.hg|\.env|\.npmrc|\.upmconfig\.toml|\.ssh|\.aws|credentials|secrets?)(\.|$)|\.(pem|key|pfx|p12|jks|keystore|local\.json)(\.meta)?$",RegexOptions.IgnoreCase);
    static bool SafePart(string part) =>
        !string.IsNullOrWhiteSpace(part) && !part.EndsWith(".") && !part.EndsWith(" ") &&
        !part.Any(char.IsControl) && part.IndexOfAny("<>:\"/\\|?*".ToCharArray()) < 0 &&
        !Reserved.IsMatch(part) && !Private.IsMatch(part);

    // Seed once so subsequent edits to the folder layout and ignore rules survive reloads.
    internal static bool CreateLocalFolders(string root)
    {
        string marker=Path.Combine(root,"Library","PavX","notsync-v1");
        if(File.Exists(marker))return false;
        const string folder="Assets/NotSync";
        string path=Path.Combine(root,".pavxignore");
        string text=Ignore.Read(path);
        if(!new Ignore(text).Skips(folder,true))
        {
            string entry=(text.Length>0 && !text.EndsWith("\n")?"\n":"")+"/"+folder+"/\n";
            _=new Ignore(text+entry);
            File.AppendAllText(path,entry);
        }
        foreach(string name in new[]{"Scenes","Materials","Prefabs","Textures","Models","Animations","Audio","Scripts","Shaders","UI"})
        {
            string target=CheckedPath(root,folder+"/"+name,true);
            if(!Directory.Exists(target))Directory.CreateDirectory(target);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(marker));
        File.WriteAllText(marker,"1");
        return true;
    }

    internal sealed class Ignore
    {
        internal readonly string Team;
        readonly List<(Regex pattern,bool exclude,bool folder)>[] groups;
        internal Ignore(string team,string local="",string remote="")
        {
            Team=team;
            groups=new[]{Parse(team),Parse(local),Parse(remote)};
        }
        static List<(Regex,bool,bool)> Parse(string text)
        {
            var rules=new List<(Regex,bool,bool)>();
            if(text.Length>60000)throw new IOException(".pavxignore exceeds 60,000 characters");
            foreach(string raw in text.Split('\n'))
            {
                string s=raw.Trim().Replace('\\','/');
                if(s=="" || s.StartsWith("#"))continue;
                bool exclude=!s.StartsWith("!");
                if(!exclude)s=s.Substring(1);
                bool folder=s.EndsWith("/");
                s=s.TrimEnd('/');
                bool anchored=s.Contains("/");
                s=s.TrimStart('/');
                if(s=="" || s.Length>512 || rules.Count>=512 || s.Split('/').Contains(".."))
                    throw new IOException("Invalid or excessive .pavxignore pattern: "+raw);
                string expr=Regex.Escape(s).Replace(@"\*\*/","(?:.*/)?").Replace(@"\*\*",".*").Replace(@"\*","[^/]*").Replace(@"\?","[^/]");
                rules.Add((new Regex((anchored?"^":"(?:^|/)")+expr+"$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50)),exclude,folder));
            }
            return rules;
        }
        bool Match(string path,bool directory)
        {
            foreach(var group in groups)
                for(int i=group.Count-1;i>=0;i--)
                {
                    var r=group[i];
                    if((directory || !r.folder) && r.pattern.IsMatch(path))
                    {
                        if(r.exclude)return true;
                        break;
                    }
                }
            return false;
        }
        internal bool Skips(string path,bool directory=false)
        {
            if(string.IsNullOrEmpty(path))return false;
            path=path.Replace('\\','/').TrimEnd('/');
            if(path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase))
            {
                if(Match(path,false))return true;
                path=path.Substring(0,path.Length-5);
                directory=true;
            }
            if(Match(path,directory))return true;
            for(int i=path.IndexOf('/');i>0;i=path.IndexOf('/',i+1))
                if(Match(path.Substring(0,i),true))return true;
            return false;
        }
        internal static string Read(string path)
        {
            try
            {
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked ignore file");
                return File.ReadAllText(path);
            }
            catch(FileNotFoundException){return "";}
            catch(DirectoryNotFoundException){return "";}
        }
        internal static Ignore Load(string root,string remote="")=>new Ignore(Read(Path.Combine(root,".pavxignore")),
            Read(Path.Combine(root,"Library","PavX","ignore")),remote);
    }

    internal static IEnumerable<string> Walk(string source, string dir,Ignore ignore=null)
    {
        ignore??=Ignore.Load(source);
        if(ignore.Skips(dir,true))yield break;
        var path = Path.Combine(source, dir);
        if (!Directory.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) yield break;
        foreach (var item in Directory.EnumerateFileSystemEntries(path))
        {
            var name = Path.GetFileName(item);
            if (!SafePart(name)) continue;
            var flags = File.GetAttributes(item);
            if ((flags & FileAttributes.ReparsePoint) != 0) continue;
            string relative = dir + "/" + name;
            if(ignore.Skips(relative,(flags & FileAttributes.Directory)!=0))continue;
            if ((flags & FileAttributes.Directory) == 0) yield return relative;
            else foreach (var sub in Walk(source,relative,ignore)) yield return sub;
        }
    }

    internal static string[] ValidateName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 2048) throw new InvalidDataException("Invalid path length");
        var parts = name.Split('/');
        if (parts.Length < 2 || parts.Length > 128 || !Roots.Contains(parts[0]) || !parts.All(SafePart))
            throw new InvalidDataException("Invalid project path");
        return parts;
    }

    internal static string CheckedPath(string root, string name, bool writing)
    {
        var parts=ValidateName(name);
        string path = root;
        for(int i=0;i<parts.Length;i++)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked directory");
            path = Path.Combine(path,parts[i]);
            if (writing && i < parts.Length-1 && !Directory.Exists(path)) Directory.CreateDirectory(path);
        }
        if (!writing && (File.GetAttributes(path) & FileAttributes.ReparsePoint)!=0) throw new IOException("Linked file");
        return path;
    }

}
#endif
