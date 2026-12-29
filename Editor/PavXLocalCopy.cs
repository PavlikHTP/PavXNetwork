using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed class PavXLocalCopy
{
    internal const string Marker = ".pavx-client";
    internal readonly string Source, Destination;
    internal volatile string Status = "Preparing copy…";
    internal volatile float Progress;
    readonly CancellationTokenSource cancellation = new();
    readonly byte[] buffer = new byte[256 * 1024];

    internal PavXLocalCopy(string source, string destination)
    {
        Source = new DirectoryInfo(source).FullName;
        Destination = new DirectoryInfo(destination).FullName;
        ValidateDestination(Source, Destination);
    }

    internal static void ValidateDestination(string source, string destination)
    {
        var dir = new DirectoryInfo(destination);
        if (dir.Parent == null || !dir.Parent.Exists)
            throw new IOException("Choose an existing parent folder.");
        for (var p = dir; p != null; p = p.Parent)
        {
            if (string.Equals(p.FullName,source,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a folder outside the source project.");
            if (!p.Exists) continue;
            if ((p.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Choose a folder outside linked directories.");
            if (p != dir && ((Directory.Exists(Path.Combine(p.FullName,"Assets")) &&
                File.Exists(Path.Combine(p.FullName,"ProjectSettings","ProjectVersion.txt"))) ||
                File.Exists(Path.Combine(p.FullName,Marker))))
                throw new IOException("The client must be outside other Unity projects.");
        }
    }

    internal static bool Matches(string source, string destination)
    {
        if (string.IsNullOrEmpty(destination) || !Directory.Exists(destination)) return false;
        ValidateDestination(source,destination);
        var marker = new FileInfo(Path.Combine(destination, Marker));
        if (!marker.Exists || marker.Length > 8192 || (marker.Attributes & FileAttributes.ReparsePoint) != 0 ||
            !string.Equals(File.ReadAllText(marker.FullName),source,StringComparison.Ordinal)) return false;
        foreach (var name in PavXProjectPaths.Roots)
        {
            var dir = new DirectoryInfo(Path.Combine(destination,name));
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        }
        return File.Exists(Path.Combine(destination,"Packages","manifest.json")) &&
            File.Exists(Path.Combine(destination,"ProjectSettings","ProjectVersion.txt"));
    }

    internal static bool IsOpen(string destination)
    {
        var file = Path.Combine(destination,"Temp","UnityLockfile");
        if (!File.Exists(file)) return false;
        try { using var stream = File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None); return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    internal void Cancel() => cancellation.Cancel();

    internal void Run()
    {
        var token = cancellation.Token;
        token.ThrowIfCancellationRequested();
        ValidateDestination(Source,Destination);
        if (Directory.Exists(Destination) || File.Exists(Destination))
            throw new IOException("Client folder already exists. Choose a new location.");
        string stage = Destination + ".partial-" + Guid.NewGuid().ToString("N");
        var files = new List<(string name, long size, DateTime write)>();
        long total = 0, copied = 0;
        Status = "Indexing saved files…";
        var ignore=PavXProjectPaths.Ignore.Load(Source);
        foreach (string dir in PavXProjectPaths.Roots)
        {
            foreach (string name in PavXProjectPaths.Walk(Source,dir,ignore))
            {
                token.ThrowIfCancellationRequested();
                var item = new FileInfo(Path.Combine(Source,name));
                files.Add((name,item.Length,item.LastWriteTimeUtc));
                total += item.Length;
            }
        }
        var drive = new DriveInfo(Path.GetPathRoot(Destination));
        if (drive.IsReady && drive.AvailableFreeSpace < total)
            throw new IOException("Not enough disk space for the project copy.");
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var dir in PavXProjectPaths.Roots) Directory.CreateDirectory(Path.Combine(stage,dir));
            int index=0;
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                Status = $"Copying {++index:N0} / {files.Count:N0} files";
                var path = PavXProjectPaths.CheckedPath(Source,file.name,false);
                var output = PavXProjectPaths.CheckedPath(stage,file.name,true);
                using (var input = File.OpenRead(path))
                using (var writer = File.Open(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    if (input.Length != file.size) throw Changed(file.name);
                    int n;
                    while ((n=input.Read(buffer,0,buffer.Length)) != 0)
                    {
                        token.ThrowIfCancellationRequested();
                        writer.Write(buffer,0,n);
                        copied+=n;
                        Progress = (float)copied / Math.Max(1L,total);
                    }
                    if (writer.Length != file.size || File.GetLastWriteTimeUtc(path) != file.write)
                        throw Changed(file.name);
                }
                if (file.name.EndsWith(".meta",StringComparison.OrdinalIgnoreCase))
                {
                    string folder = path.Substring(0,path.Length-5);
                    if (Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint)==0)
                        Directory.CreateDirectory(output.Substring(0,output.Length-5));
                }
            }
            token.ThrowIfCancellationRequested();
            if(ignore.Team.Length>0)File.WriteAllText(Path.Combine(stage,".pavxignore"),ignore.Team);
            FixLocalPackages(stage);
            if (!File.Exists(Path.Combine(stage,"ProjectSettings","ProjectVersion.txt")))
                throw new IOException("ProjectVersion.txt is missing.");
            File.WriteAllText(Path.Combine(stage,Marker),Source,new UTF8Encoding(false));
            token.ThrowIfCancellationRequested();
            Directory.Move(stage,Destination);
            Status = "Copy ready";
            Progress = 1;
        }
        catch
        {
            // Only the unique, unpublished staging folder belongs to this operation.
            try { Directory.Delete(stage,true); } catch (IOException) {} catch (UnauthorizedAccessException) {}
            throw;
        }
    }

    static IOException Changed(string name) => new IOException("File changed during copy. Save and retry. " + name);

    void FixLocalPackages(string stage)
    {
        string path = Path.Combine(stage,"Packages","manifest.json");
        var manifest = File.ReadAllText(path);
        var updated = Regex.Replace(manifest, @"(:\s*""file:)([^""\\]+)""", match =>
        {
            string relative = match.Groups[2].Value;
            if (Path.IsPathRooted(relative)) return match.Value;
            string full = Path.GetFullPath(Path.Combine(Source,"Packages",relative));
            string prefix = Source + Path.DirectorySeparatorChar;
            if (full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) return match.Value;
            return match.Groups[1].Value + full.Replace('\\','/') + "\"";
        });
        if (updated != manifest) File.WriteAllText(path,updated,new UTF8Encoding(false));
    }
}
