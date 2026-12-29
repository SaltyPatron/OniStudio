using System.IO.Compression;
using System.Text.Json.Nodes;
using OniSave.Workshop;
using Xunit;

namespace OniSave.Tests;

public sealed class WorkshopTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("OniStudio-Workshop-").FullName;
    private readonly WorkshopPaths _paths;
    private readonly WorkshopService _service;
    private readonly string _folder;
    private readonly string _archive;
    private const string Item = "123456789";

    public WorkshopTests()
    {
        _paths = new(Path.Combine(_root, "mods"), Path.Combine(_root, "workshop"), Path.Combine(_root, "data"));
        _service = new(_paths);
        _folder = _paths.Folder(Item);
        Directory.CreateDirectory(_folder);
        _archive = Path.Combine(_paths.Cache!, "content", "457140", Item, "18446744073709551614_legacy.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(_archive)!);
        WritePackage();
        Index();
    }

    private void Index(int status = 1, int version = 45, int crashes = 0, string id = Item)
    {
        File.WriteAllText(_paths.Index, $$$"""
            {"version":1,"mods":[
              {"label":{"id":"{{{id}}}","title":"Workshop test","distribution_platform":1,"version":{{{version}}}},
               "staticID":"Author.Example","status":{{{status}}},"crash_count":{{{crashes}}},
               "enabledForDlc":{{{(status == 1 ? "[\"EXPANSION1_ID\"]" : "[]")}}},"enabled":false,"extra":17},
              {"label":{"id":"Local","distribution_platform":0},"status":1},
              {"label":{"id":"472","distribution_platform":1},"status":2}]}
            """);
    }

    private void WritePackage(string? extra = null, int latest = 45)
    {
        using (var zip = new ZipArchive(File.Create(_archive), ZipArchiveMode.Create))
        {
            foreach (string file in new[] { "mod_info.yaml", "assets/logic.dll", "config.json", extra }.OfType<string>())
            {
                using var writer = new StreamWriter(zip.CreateEntry(file).Open());
                writer.Write(file);
            }
        }
        File.WriteAllText(Path.Combine(_paths.Cache!, "appworkshop_457140.acf"), $$$"""
            "AppWorkshop" {
                "appid" "457140"
                "WorkshopItemsInstalled" { "{{{Item}}}" {
                    "size" "{{{new FileInfo(_archive).Length}}}" "timeupdated" "45" "ugchandle" "-2" } }
                "WorkshopItemDetails" { "{{{Item}}}" {
                    "latest_timeupdated" "{{{latest}}}" "timeupdated" "45" "ugchandle" "-2" } }
            }
            """);
    }

    private WorkshopRepairResult Repair(WorkshopScan scan, bool restorePrefs = false) =>
        _service.Apply(scan, [Item], restorePrefs, () => { });

    [Fact]
    public void DetectBeforeUpdatePreserveConfigAndRestoreOnlyMissing()
    {
        File.WriteAllText(Path.Combine(_folder, "config.json"), "player settings");
        byte[] before = File.ReadAllBytes(_paths.Index);
        var scan = _service.Scan();
        Assert.Equal(2, Assert.Single(scan.Items).MissingCount);
        var result = Repair(scan);
        Assert.Equal(2, result.Files);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(result.Backup, "mods.json")));
        Assert.Equal(before, File.ReadAllBytes(_paths.Index));
        Assert.Equal("player settings", File.ReadAllText(Path.Combine(_folder, "config.json")));
        Assert.Equal(0, _service.Scan().Issues);
    }

    [WindowsFact]
    public void RepairReadOnlyDirectoryBeforeUpdatePreservesArchiveAttribute()
    {
        Repair(_service.Scan());
        string assets = Path.Combine(_folder, "assets");
        File.SetAttributes(assets, File.GetAttributes(assets) | FileAttributes.ReadOnly | FileAttributes.Archive);
        Index(version: 44);
        var scan = _service.Scan();
        var item = Assert.Single(scan.Items);
        Assert.True(item.Pending);
        Assert.False(item.Restore);
        Assert.Equal(1, item.ReadOnlyCount);
        Assert.Equal(1, Repair(scan).Folders);
        Assert.False(File.GetAttributes(assets).HasFlag(FileAttributes.ReadOnly));
        Assert.True(File.GetAttributes(assets).HasFlag(FileAttributes.Archive));
        Assert.Equal(0, _service.Scan().Issues);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ReinstallWithOnlyKnownAndRequestedPreferences(bool known, bool optIn)
    {
        if (known)
        {
            Repair(_service.Scan());
            _service.Scan(remember: true);
            Directory.Delete(_folder, true);
        }
        Index(status: 4);
        var scan = _service.Scan();
        Assert.Equal(known, Assert.Single(scan.Items).Preference != null);
        Assert.Equal(3, Repair(scan, optIn).Files);
        var doc = JsonNode.Parse(File.ReadAllBytes(_paths.Index))!["mods"]!;
        Assert.Equal(1, doc[0]!["status"]!.GetValue<int>());
        Assert.Equal(17, doc[0]!["extra"]!.GetValue<int>());
        Assert.Equal(known && optIn ? 1 : 0, doc[0]!["enabledForDlc"]!.AsArray().Count);
        Assert.Equal("Local", doc[1]!["label"]!["id"]!.GetValue<string>());
        Assert.Equal(2, doc[2]!["status"]!.GetValue<int>());
        Assert.Equal(0, _service.Scan().Issues);
    }

    [Fact]
    public void NeverChangeAStaleSelectionOrCrashDisabledItem()
    {
        var scan = _service.Scan();
        Index(status: 4, crashes: 3);
        Assert.Throws<InvalidOperationException>(() => Repair(scan));
        Assert.False(Assert.Single(_service.Scan().Items).CanRepair);
        Assert.Empty(Directory.GetFiles(_folder));
        Index(id: "../other");
        Assert.Throws<InvalidDataException>(() => _service.Scan());
    }

    [Theory]
    [InlineData("../escape.dll")]
    [InlineData("assets\\..\\test.dll")]
    [InlineData("/absolute")]
    [InlineData("CON.txt")]
    [InlineData("Config.JSON")]
    [InlineData("file:stream")]
    public void RefuseAmbiguousOrEscapingArchives(string file)
    {
        WritePackage(file);
        var entry = Assert.Single(_service.Scan().Items);
        Assert.NotNull(entry.Problem);
        Assert.False(entry.CanRepair);
    }

    [Fact]
    public void NoUnverifiedRecoveryIfSteamIsBehindOrUnavailable()
    {
        WritePackage(latest: 46);
        Assert.False(Assert.Single(_service.Scan().Items).CanRepair);
        File.Delete(_archive);
        Assert.False(Assert.Single(_service.Scan().Items).CanRepair);
    }

    [Fact]
    public void RollBackOnInterruptionBeforeCommittingStatus()
    {
        Index(status: 4);
        byte[] before = File.ReadAllBytes(_paths.Index);
        int checks = 0;
        Assert.Throws<InvalidOperationException>(() => _service.Apply(_service.Scan(), [Item], false, () =>
        {
            if (++checks == 3) throw new InvalidOperationException("Concurrent launch");
        }));
        Assert.Equal(3, checks);
        Assert.Equal(before, File.ReadAllBytes(_paths.Index));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }

    [Fact]
    public void RefuseToMixDifferentInstalledCodeWithMissingFiles()
    {
        var assets = Directory.CreateDirectory(Path.Combine(_folder, "assets"));
        string library = Path.Combine(assets.FullName, "logic.dll");
        File.WriteAllText(library, "different");
        Assert.Throws<InvalidDataException>(() => Repair(_service.Scan()));
        Assert.False(File.Exists(Path.Combine(_folder, "mod_info.yaml")));
        Assert.Equal("different", File.ReadAllText(library));
    }

    [Fact]
    public void RefuseChangedPackageEvenIfSizeAndVersionAreUnchanged()
    {
        var before = _service.Scan();
        byte[] data = File.ReadAllBytes(_archive);
        data[14] ^= 1;
        File.WriteAllBytes(_archive, data);
        Assert.Throws<InvalidOperationException>(() => Repair(before));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }

    public void Dispose()
    {
        foreach (string dir in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories))
            if (File.GetAttributes(dir).HasFlag(FileAttributes.ReadOnly))
                File.SetAttributes(dir, File.GetAttributes(dir) & ~FileAttributes.ReadOnly);
        Directory.Delete(_root, true);
    }
}
