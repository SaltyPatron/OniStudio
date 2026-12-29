using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using OniSave.Host;

namespace OniSave.Workshop;

public sealed record WorkshopPaths(string Mods, string? Cache, string Data)
{
    public string Index => Path.Combine(Mods, "mods.json");
    public string Folder(string id) => Path.Combine(Mods, "Steam", id);
    internal string Preferences => Path.Combine(Data, "enabled.json");

    public static WorkshopPaths Discover(string? install, string appData)
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents)) throw new IOException("Windows Documents folder unavailable.");
        string? library = install == null ? null : Directory.GetParent(install)?.Parent?.FullName;
        var candidates = new[] { library }.Concat(GameAssemblies.FindSteamRoots().Select(p => Path.Combine(p, "steamapps")));
        string? cache = candidates.Where(p => p != null).Select(p => Path.Combine(p!, "workshop"))
            .FirstOrDefault(p => File.Exists(Path.Combine(p, "appworkshop_457140.acf")));
        return new(Path.Combine(documents, "Klei", "OxygenNotIncluded", "mods"), cache, Path.Combine(appData, "Workshop"));
    }
}

public sealed record WorkshopItem(string Id, string Title, int ReadOnlyCount, int MissingCount, bool Restore,
    bool Pending, string? Problem, string? ArchiveHash, string? Preference)
{
    public bool CanRepair => Restore || ReadOnlyCount > 0;
    public bool Attention => CanRepair || Problem != null;
    public string State => Restore ? "Restore" : Problem != null ? "Review" : ReadOnlyCount > 0 ? "At risk"
        : Pending ? "Update pending" : "Ready";
    public string Detail => string.Join(" · ", new[] {
        ReadOnlyCount == 0 ? null : $"{ReadOnlyCount} read-only " + (ReadOnlyCount == 1 ? "folder" : "folders"),
        Restore ? (MissingCount == 0 ? "Recover install status" : $"Restore {MissingCount} missing " + (MissingCount == 1 ? "file" : "files")) : null,
        Preference == null ? null : "Previous DLC selection available",
        Pending ? "ONI will apply the update" : null,
        Problem,
        !Attention && !Pending ? "All expected files present" : null
    }.Where(s => s != null));
}

public sealed record WorkshopScan(IReadOnlyList<WorkshopItem> Items, string Revision, bool Running)
{
    public int Issues => Items.Count(i => i.Attention);
}

public sealed partial class WorkshopService(WorkshopPaths paths)
{
    private const int Installed = 1, UninstallPending = 2, ReinstallPending = 3, CannotInstall = 4;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public WorkshopPaths Paths => paths;

    public static bool GameRunning()
    {
        var processes = Process.GetProcessesByName("OxygenNotIncluded");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private (byte[] Bytes, JsonObject Document, Dictionary<string, JsonObject> Mods) ReadIndex()
    {
        WorkshopFiles.CheckPath(paths.Mods);
        if (new FileInfo(paths.Index).LinkTarget != null) throw new IOException("Linked mods.json requires manual inspection.");
        byte[] bytes = File.ReadAllBytes(paths.Index);
        var document = JsonNode.Parse(new MemoryStream(bytes))?.AsObject();
        if (document?["version"]?.GetValue<int>() != 1 || document["mods"] is not JsonArray items)
            throw new InvalidDataException("Unsupported ONI mod list. No changes made.");
        var mods = new Dictionary<string, JsonObject>();
        foreach (var node in items)
        {
            if (node is not JsonObject mod || mod["label"] is not JsonObject label ||
                label["distribution_platform"]?.GetValue<int>() != 1) continue;
            string? id = label["id"]?.GetValue<string>();
            if (id == null || !ulong.TryParse(id, out var n) || n == 0 || id != n.ToString() || !mods.TryAdd(id, mod))
                throw new InvalidDataException("Invalid or duplicate Steam ID in mods.json.");
        }
        return (bytes, document, mods);
    }

    private static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    public WorkshopScan Scan(bool remember = false)
    {
        if (!File.Exists(paths.Index) && !Directory.Exists(Path.Combine(paths.Mods, "Steam")))
            return new([], "", GameRunning());
        var (bytes, _, mods) = ReadIndex();
        SteamWorkshop? steam = null;
        string cacheIssue = "Steam cache unavailable. Check the ONI installation in Settings.";
        try { if (paths.Cache != null) steam = new SteamWorkshop(paths.Cache); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        { cacheIssue = e.Message; }

        var preferences = File.Exists(paths.Preferences)
            ? JsonNode.Parse(File.ReadAllBytes(paths.Preferences))!.AsObject() : new JsonObject();
        string previous = preferences.ToJsonString();
        var items = new List<WorkshopItem>();
        foreach (var (id, mod) in mods)
        {
            string title = mod["label"]!["title"]?.GetValue<string>() ?? id;
            int status = mod["status"]!.GetValue<int>();
            if (status == UninstallPending) continue;
            int count = 0;
            bool pending = status == ReinstallPending;
            WorkshopItem Review(string message) => new(id, title, count, 0, false, pending, message, null, null);
            try
            {
                var files = WorkshopFiles.Inspect(paths.Folder(id));
                count = files.ReadOnlyDirectories.Count;
                if (status is not (Installed or CannotInstall or ReinstallPending) || mod["crash_count"]?.GetValue<int>() != 0)
                {
                    items.Add(Review("Check mod compatibility in ONI. Crash and disable settings are preserved."));
                    continue;
                }
                if (steam == null) { items.Add(Review(cacheIssue)); continue; }
                var package = steam.Get(id);
                if (package.Version != mod["label"]!["version"]!.GetValue<long>() || pending || mod["reinstall_path"] != null)
                {
                    items.Add(new(id, title, count, 0, false, true, null, null, null));
                    continue;
                }
                using var zip = WorkshopFiles.Open(package, out var stream);
                var entries = files.Entries(zip);
                int missing = entries.Keys.Count(p => !files.Installed.Contains(p));
                bool restore = missing > 0 || status == CannotInstall;
                string? prior = null;
                if (status == CannotInstall && mod["enabledForDlc"] is JsonArray { Count: 0 }
                    && preferences[id] is JsonObject old && JsonNode.DeepEquals(old["staticID"], mod["staticID"])
                    && old["enabledForDlc"] is JsonArray { Count: > 0 } enabled)
                    prior = enabled.ToJsonString();
                if (status == Installed && !restore && mod["enabledForDlc"] is JsonArray enabledNow)
                    preferences[id] = new JsonObject { ["staticID"] = mod["staticID"]?.DeepClone(), ["enabledForDlc"] = enabledNow.DeepClone() };
                items.Add(new(id, title, count, missing, restore, false, null, restore ? WorkshopFiles.Fingerprint(stream) : null, prior));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or OverflowException)
            {
                items.Add(Review(status == CannotInstall ? $"Install failed. {e.Message}" : e.Message));
            }
        }
        if (remember && previous != preferences.ToJsonString())
        {
            Directory.CreateDirectory(paths.Data);
            WriteAtomic(paths.Preferences, JsonSerializer.SerializeToUtf8Bytes(preferences, Json));
        }
        return new(items.OrderByDescending(m => m.Restore).ThenByDescending(m => m.Attention)
            .ThenByDescending(m => m.Pending).ThenBy(m => m.Title).ToArray(), Digest(bytes), GameRunning());
    }
}
