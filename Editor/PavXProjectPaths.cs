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

    internal static IEnumerable<string> Walk(string source, string dir)
    {
        var path = Path.Combine(source, dir);
        if (!Directory.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) yield break;
        foreach (var item in Directory.EnumerateFileSystemEntries(path))
        {
            var name = Path.GetFileName(item);
            if (!SafePart(name)) continue;
            var flags = File.GetAttributes(item);
            if ((flags & FileAttributes.ReparsePoint) != 0) continue;
            string relative = dir + "/" + name;
            if ((flags & FileAttributes.Directory) == 0) yield return relative;
            else foreach (var sub in Walk(source,relative)) yield return sub;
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
