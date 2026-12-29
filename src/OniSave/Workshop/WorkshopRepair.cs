using System.Text.Json;
using System.Text.Json.Nodes;

namespace OniSave.Workshop;

public sealed record WorkshopRepairResult(int Folders, int Files, int Recovered, string Backup);

public sealed partial class WorkshopService
{
    public WorkshopRepairResult Repair(WorkshopScan preview, IEnumerable<string> ids, bool usePreviousDlc)
    {
        void CheckGame()
        {
            if (GameRunning()) throw new InvalidOperationException("Close Oxygen Not Included before changing mods.");
        }
        return Apply(preview, ids, usePreviousDlc, CheckGame);
    }

    // The caller supplies the activity check so the file transaction can also be
    // exercised on isolated copies while a game owns the actual installation.
    internal WorkshopRepairResult Apply(WorkshopScan preview, IEnumerable<string> ids, bool usePreviousDlc, Action checkGame)
    {
        checkGame();
        Directory.CreateDirectory(paths.Data);
        using var exclusive = new FileStream(Path.Combine(paths.Data, "repair.lock"),
            FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var fresh = Scan();
        var selected = ids.Distinct().Select(id => fresh.Items.Single(m => m.Id == id)).ToArray();
        var (bytes, document, mods) = ReadIndex();
        if (selected.Length == 0 || Digest(bytes) != preview.Revision || fresh.Revision != preview.Revision ||
            selected.Any(item => !item.CanRepair || !preview.Items.Contains(item)))
            throw new InvalidOperationException("Selection or installation changed. Scan again before repairing.");

        string backup = Path.Combine(paths.Data, "Backups", $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(backup);
        File.WriteAllBytes(Path.Combine(backup, "mods.json"), bytes);
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var created = new List<string>();
        var newFolders = new Stack<string>();
        int recovered = 0;
        bool indexChanged = false;
        try
        {
            foreach (var item in selected)
            {
                checkGame();
                var root = paths.Folder(item.Id);
                var contents = WorkshopFiles.Inspect(root);
                if (item.Restore)
                {
                    var steam = new SteamWorkshop(paths.Cache!);
                    var package = steam.Get(item.Id);
                    var mod = mods[item.Id];
                    using var zip = WorkshopFiles.Open(package, out var stream);
                    if (package.Version != mod["label"]!["version"]!.GetValue<long>() ||
                        WorkshopFiles.Fingerprint(stream) != item.ArchiveHash)
                        throw new IOException($"Steam changed the package for {item.Title}. Scan again.");
                    var entries = contents.Entries(zip);
                    if (entries.Keys.Count(p => !contents.Installed.Contains(p)) != item.MissingCount)
                        throw new IOException($"Files changed for {item.Title}. Scan again.");
                    foreach (var (file, entry) in entries)
                    {
                        if (!contents.Installed.Contains(file)) WorkshopFiles.CopyVerified(entry, file, created, newFolders);
                        else if (file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                                 file.EndsWith("mod_info.yaml", StringComparison.OrdinalIgnoreCase) ||
                                 file.EndsWith("mod.yaml", StringComparison.OrdinalIgnoreCase))
                            WorkshopFiles.Verify(entry, file);
                    }
                    if (mod["status"]!.GetValue<int>() == CannotInstall)
                    {
                        mod["status"] = Installed;
                        if (usePreviousDlc && item.Preference != null)
                            mod["enabledForDlc"] = JsonNode.Parse(item.Preference);
                        indexChanged = true;
                    }
                    recovered++;
                    contents = WorkshopFiles.Inspect(root);
                }
                foreach (var directory in contents.ReadOnlyDirectories)
                {
                    WorkshopFiles.CheckPath(directory);
                    var current = File.GetAttributes(directory);
                    if (!current.HasFlag(FileAttributes.ReadOnly)) continue;
                    File.SetAttributes(directory, current & ~FileAttributes.ReadOnly);
                    flags.Add(directory);
                    if (File.GetAttributes(directory).HasFlag(FileAttributes.ReadOnly))
                        throw new IOException($"The read-only attribute returned on {directory}.");
                }
            }
            File.WriteAllBytes(Path.Combine(backup, "changes.json"), JsonSerializer.SerializeToUtf8Bytes(
                new { ClearedReadOnly = flags, Added = created }, Json));
            checkGame();
            if (!File.ReadAllBytes(paths.Index).AsSpan().SequenceEqual(bytes))
                throw new IOException("ONI's mod list changed. Scan again.");
            if (indexChanged) WriteAtomic(paths.Index, JsonSerializer.SerializeToUtf8Bytes(document, Json));
            return new(flags.Count, created.Count, recovered, backup);
        }
        catch (Exception error)
        {
            // Do not undo a user's existing files, permissions or concurrent mod list changes.
            List<Exception> failures = [];
            foreach (string file in created.AsEnumerable().Reverse())
            {
                try { WorkshopFiles.CheckPath(Path.GetDirectoryName(file)!); File.Delete(file); }
                catch (Exception e) { failures.Add(e); }
            }
            foreach (string directory in newFolders)
            {
                try { WorkshopFiles.CheckPath(directory); Directory.Delete(directory, recursive: false); }
                catch (Exception e) { failures.Add(e); }
            }
            foreach (string directory in flags)
            {
                if (newFolders.Contains(directory)) continue;
                try
                {
                    WorkshopFiles.CheckPath(directory);
                    File.SetAttributes(directory, File.GetAttributes(directory) | FileAttributes.ReadOnly);
                }
                catch (Exception e) { failures.Add(e); }
            }
            if (failures.Count > 0)
                throw new AggregateException($"Rollback incomplete. Check {backup}.", [error, .. failures]);
            throw;
        }
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
