namespace OniSave.Save;

/// <summary>Stage a complete, readable colony on the target volume before changing the destination.</summary>
public static class SavePublication
{
    public static string? Publish(ColonySave save, string destination, string? backupFolder,
        int keep = 25, bool createOnly = false)
    {
        destination = Path.GetFullPath(destination);
        string folder = Path.GetDirectoryName(destination)!;
        string token = Guid.NewGuid().ToString("N");
        string stage = Path.Combine(folder, $".onistudio-{token}.tmp");
        string? backup = null;
        try
        {
            byte[] bytes = save.Write();
            using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            var readBack = ColonySave.Load(stage);
            if (!save.HeaderJson.AsSpan().SequenceEqual(readBack.HeaderJson)
                || !save.WriteBody().AsSpan().SequenceEqual(readBack.OriginalBody))
                throw new SaveFormatException("Staged save did not round-trip. Original file unchanged.");

            if (createOnly || !File.Exists(destination))
            {
                File.Move(stage, destination);
                return null;
            }
            if (backupFolder != null)
            {
                Directory.CreateDirectory(backupFolder);
                string stem = Path.GetFileNameWithoutExtension(destination);
                backup = Path.Combine(backupFolder, $"{stem}.onistudio_{DateTime.UtcNow:yyyyMMdd_HHmmss_fffffff}_{token}.sav");
                File.Copy(destination, backup, overwrite: false);
                File.SetLastWriteTimeUtc(backup, DateTime.UtcNow);
            }

            File.Replace(stage, destination, null);
            if (backup != null)
            {
                try
                {
                    string prefix = Path.GetFileNameWithoutExtension(destination) + ".onistudio_";
                    var older = new DirectoryInfo(backupFolder!).EnumerateFiles("*.sav")
                        .Where(f => f.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                            f.Name.Length == prefix.Length + 23 + 1 + 32 + 4 &&
                            DateTime.TryParseExact(f.Name.Substring(prefix.Length, 23), "yyyyMMdd_HHmmss_fffffff",
                                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _) &&
                            f.Name[prefix.Length + 23] == '_' && Guid.TryParseExact(f.Name.Substring(prefix.Length + 24, 32), "N", out _))
                        .Where(f => !string.Equals(f.FullName, Path.GetFullPath(backup), StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(f => f.LastWriteTimeUtc).Skip(Math.Max(0, keep - 1)).ToList();
                    foreach (var file in older) file.Delete();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    return $"Saved and backed up. Old backups could not be pruned. {e.Message}";
                }
            }
            return backup == null ? null : $"Backup created at {backup}";
        }
        finally
        {
            if (File.Exists(stage)) File.Delete(stage);
        }
    }
}
