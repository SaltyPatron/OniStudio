using System.IO;
using System.Text.Json;
using OniSave.Host;

namespace OniStudio.Settings;

public sealed class StudioSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public string CustomInstallPath { get; set; } = "";

    public bool DarkTheme { get; set; } = true;

    public bool AutoBackupOnSave { get; set; } = true;

    public int MaxBackups { get; set; } = 25;

    public static string AppDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OniStudio");

    public static string SettingsPath => Path.Combine(AppDirectory, "settings.json");

    public static string InstallOverridePath => Path.Combine(AppDirectory, "install.txt");

    public static string BackupsDirectory => Path.Combine(AppDirectory, "backups");

    public static StudioSettings Current { get; private set; } = Load();

    public static StudioSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                StudioSettings? parsed = JsonSerializer.Deserialize<StudioSettings>(File.ReadAllBytes(SettingsPath), JsonOptions);
                if (parsed != null)
                {
                    parsed.MaxBackups = Math.Clamp(parsed.MaxBackups, 1, 200);
                    Current = parsed;
                    SyncInstallOverride(parsed.CustomInstallPath);
                    return parsed;
                }
            }
        }
        catch
        {
        }

        var defaults = new StudioSettings();
        if (File.Exists(InstallOverridePath))
        {
            defaults.CustomInstallPath = File.ReadAllText(InstallOverridePath).Trim();
        }

        Current = defaults;
        return defaults;
    }

    public void Save()
    {
        Directory.CreateDirectory(AppDirectory);
        MaxBackups = Math.Clamp(MaxBackups, 1, 200);
        File.WriteAllBytes(SettingsPath, JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions));
        SyncInstallOverride(CustomInstallPath);
        Current = this;
    }

    private static void SyncInstallOverride(string path)
    {
        try
        {
            Directory.CreateDirectory(AppDirectory);
            if (!string.IsNullOrWhiteSpace(path))
            {
                File.WriteAllText(InstallOverridePath, path.Trim());
            }
            else if (File.Exists(InstallOverridePath))
            {
                File.Delete(InstallOverridePath);
            }
        }
        catch
        {
        }
    }

    public static bool IsValidInstallDirectory(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return false;
        string asm = Path.Combine(dir.Trim(), "OxygenNotIncluded_Data", "Managed", "Assembly-CSharp.dll");
        return File.Exists(asm);
    }

    public static string? ResolveInstall()
    {
        if (IsValidInstallDirectory(Current.CustomInstallPath))
        {
            return Current.CustomInstallPath.Trim();
        }

        return GameAssemblies.FindInstall();
    }

}
