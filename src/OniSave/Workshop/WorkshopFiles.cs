using System.IO.Compression;
using System.Security.Cryptography;

namespace OniSave.Workshop;

internal sealed class WorkshopFiles(string root)
{
    public readonly List<string> ReadOnlyDirectories = [];
    public readonly HashSet<string> Installed = new(StringComparer.OrdinalIgnoreCase);

    public static void CheckPath(string path)
    {
        var parent = new DirectoryInfo(path);
        for (; parent != null; parent = parent.Parent)
        {
            // A OneDrive placeholder may have ReparsePoint without being a link.
            if (parent.LinkTarget != null) throw new IOException("Linked paths require manual inspection.");
        }
    }

    public static WorkshopFiles Inspect(string root)
    {
        CheckPath(root);
        var files = new WorkshopFiles(root);
        if (File.Exists(root)) throw new IOException("A file occupies the mod directory.");
        if (!Directory.Exists(root)) return files;
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new(root));
        while (stack.TryPop(out var dir))
        {
            if (dir.Attributes.HasFlag(FileAttributes.ReadOnly)) files.ReadOnlyDirectories.Add(dir.FullName);
            foreach (var item in dir.EnumerateFileSystemInfos())
            {
                if (item.LinkTarget != null) throw new IOException("Linked mod content requires manual inspection.");
                if (item is DirectoryInfo child) stack.Push(child);
                else files.Installed.Add(item.FullName);
            }
        }
        return files;
    }

    public static ZipArchive Open(SteamPackage package, out FileStream stream)
    {
        CheckPath(Path.GetDirectoryName(package.File)!);
        stream = new FileStream(package.File, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length != package.Size) throw new IOException("Steam archive changed.");
            return new ZipArchive(stream, ZipArchiveMode.Read);
        }
        catch { stream.Dispose(); throw; }
    }

    public static string Fingerprint(FileStream stream)
    {
        stream.Position = 0;
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public Dictionary<string, ZipArchiveEntry> Entries(ZipArchive zip)
    {
        var result = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            var relative = name.TrimEnd('/');
            if (relative.Split('/').Any(InvalidSegment) ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Unsupported path or link in Steam archive.");
            if (name.EndsWith('/')) continue;
            var path = Path.GetFullPath(relative, root);
            if (!path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || !result.TryAdd(path, entry))
                throw new InvalidDataException("Invalid or duplicate archive path.");
        }
        if (!result.ContainsKey(Path.Combine(root, "mod_info.yaml")) || result.Count == 1)
            throw new InvalidDataException("Steam archive lacks ONI mod content.");
        return result;
    }

    private static bool InvalidSegment(string segment)
    {
        if (segment.Length == 0 || segment.EndsWith(' ') || segment.EndsWith('.') ||
            segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || segment.Contains(':')) return true;
        string stem = segment.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "NUL" or "AUX" or "CONIN$" or "CONOUT$" ||
               (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                   stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(stem[3]));
    }

    public static void CopyVerified(ZipArchiveEntry entry, string destination, List<string> created, Stack<string> newFolders)
    {
        var parent = Path.GetDirectoryName(destination)!;
        CheckPath(parent);
        var missing = new Stack<string>();
        for (var p = parent; p != null && !Directory.Exists(p); p = Path.GetDirectoryName(p))
            missing.Push(p);
        while (missing.TryPop(out string? path))
        {
            Directory.CreateDirectory(path);
            newFolders.Push(path);
        }
        CheckPath(parent);
        using (var input = entry.Open())
        using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            created.Add(destination);
            input.CopyTo(output);
            if (output.Length != entry.Length) throw new InvalidDataException("Truncated mod file.");
        }
        Verify(entry, destination);
    }

    public static void Verify(ZipArchiveEntry entry, string file)
    {
        using var input = entry.Open();
        using var output = File.OpenRead(file);
        if (output.Length != entry.Length || !SHA256.HashData(input).AsSpan().SequenceEqual(SHA256.HashData(output)))
            throw new InvalidDataException($"Contents differ from Steam for {entry.Name}. Original kept.");
    }
}
