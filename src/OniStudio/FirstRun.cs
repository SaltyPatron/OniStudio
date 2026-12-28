using System.IO;
using System.Text;
using OniSave.Host;
using OniSave.Sim;
using OniStudio.Rendering;

namespace OniStudio;

/// <summary>
/// Reads the installed assemblies, element files, personalities CSV, and high-res terrain textures once.
/// Later launches reuse the cache under <c>%LocalAppData%\OniStudio\install</c> while install files keep the same stamp.
/// </summary>
internal static class FirstRun
{
    private static readonly string[] Sources =
    [
        @"OxygenNotIncluded_Data\Managed\Assembly-CSharp.dll",
        @"OxygenNotIncluded_Data\Managed\Assembly-CSharp-firstpass.dll",
        @"OxygenNotIncluded_Data\resources.assets",
        @"OxygenNotIncluded_Data\sharedassets0.assets",
        @"OxygenNotIncluded_Data\sharedassets0.assets.resS",
        @"OxygenNotIncluded_Data\StreamingAssets\elements\solid.yaml",
        @"OxygenNotIncluded_Data\StreamingAssets\elements\liquid.yaml",
        @"OxygenNotIncluded_Data\StreamingAssets\elements\gas.yaml",
        @"OxygenNotIncluded_Data\StreamingAssets\elements\special.yaml",
        @"OxygenNotIncluded_Data\StreamingAssets\strings\strings_template.pot",
    ];

    private static int _done;

    public static string CacheDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OniStudio",
        "install");

    public static void ResetAndRescan(IProgress<string>? progress)
    {
        Volatile.Write(ref _done, 0);
        try
        {
            string stampPath = Path.Combine(CacheDirectory, "stamp_v6.txt");
            if (File.Exists(stampPath)) File.Delete(stampPath);
        }
        catch
        {
        }

        Ensure(progress);
    }

    public static void Ensure(IProgress<string>? progress)
    {
        if (Volatile.Read(ref _done) == 1)
        {
            return;
        }

        string? install = Settings.StudioSettings.ResolveInstall();
        if (install == null)
        {
            progress?.Report("Oxygen Not Included install not found. Set ONI_INSTALL or install via Steam.");
            return;
        }

        string directory = CacheDirectory;
        Directory.CreateDirectory(directory);
        string stamp = Stamp(install);
        string stampPath = Path.Combine(directory, "stamp_v6.txt");
        string catalogPath = Path.Combine(directory, "catalog.json");
        string elementPath = Path.Combine(directory, "elements.json");
        string atlasPath = Path.Combine(directory, "terrain_atlas_v2.bin");

        if (File.Exists(stampPath)
            && File.ReadAllText(stampPath) == stamp
            && GameCatalog.ReadCache(catalogPath) is GameCatalog cached
            && ElementCatalog.ReadCache(elementPath) is ElementCatalog elements
            && GameAssetAtlas.TryReadCache(atlasPath) is GameAssetAtlas atlas)
        {
            GameCatalog.Use(cached);
            ElementCatalog.Use(elements);
            GameAssetAtlas.Use(atlas);
            progress?.Report($"Ready • {cached.SkillInfos.Count} skills, {cached.PersonalitySpecs.Count} personalities, {atlas.TerrainTileCount} HD terrain textures.");
            Volatile.Write(ref _done, 1);
            return;
        }

        progress?.Report("First run: scanning ONI assemblies & personalities CSV…");
        GameCatalog scanned = GameCatalog.LoadFresh(install);
        if (scanned.Amounts.Count == 0)
        {
            progress?.Report("The installed assemblies did not yield an amount list.");
            return;
        }

        scanned.WriteCache(catalogPath);
        GameCatalog.Use(scanned);

        progress?.Report("First run: reading element definitions…");
        ElementCatalog loaded = ElementCatalog.LoadFresh(install);
        loaded.WriteCache(elementPath);
        ElementCatalog.Use(loaded);

        progress?.Report("First run: extracting HD ONI terrain textures from sharedassets0…");
        GameAssetAtlas builtAtlas = GameAssetAtlas.BuildFromInstall(loaded, install);
        builtAtlas.WriteCache(atlasPath);
        GameAssetAtlas.Use(builtAtlas);

        File.WriteAllText(stampPath, stamp);
        progress?.Report($"Install indexed • {scanned.SkillInfos.Count} skills, {scanned.PersonalitySpecs.Count} personalities, {builtAtlas.TerrainTileCount} HD terrain textures.");
        Volatile.Write(ref _done, 1);
    }

    private static string Stamp(string install)
    {
        var text = new StringBuilder();
        text.Append("v6|").Append(Path.GetFullPath(install));
        foreach (string relative in Sources)
        {
            text.Append('\n').Append(relative).Append('|');
            string path = Path.Combine(install, relative);
            if (!File.Exists(path))
            {
                text.Append("missing");
                continue;
            }

            var info = new FileInfo(path);
            text.Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks);
        }

        return text.ToString();
    }
}
