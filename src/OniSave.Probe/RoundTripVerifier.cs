using OniSave.Format;
using OniSave.Save;

internal static class RoundTripVerifier
{
    public static int Run()
    {
        int exact = 0, changed = 0, failed = 0, skipped = 0;
        var builds = new SortedSet<uint>();
        foreach (var (entry, index) in ColonyFiles.Discover().Select((f, i) => (f, i)))
        {
            try
            {
                if (File.GetAttributes(entry.Path).HasFlag(FileAttributes.Offline)) { skipped++; continue; }
                byte[] original = File.ReadAllBytes(entry.Path);
                var save = ColonySave.Load(original);
                builds.Add(save.BuildVersion);
                foreach (var component in save.Body.Groups.SelectMany(g => g.Objects).SelectMany(o => o.Components))
                    if (component.TypeName == "Storage" && component.Body is KObj storage)
                        save.TryBindStorage(storage, out _);
                byte[] written = save.Write();
                var check = ColonySave.Load(written);
                bool body = check.OriginalBody.AsSpan().SequenceEqual(save.OriginalBody);
                bool header = check.HeaderJson.AsSpan().SequenceEqual(save.HeaderJson);
                if (header && body && original.AsSpan().SequenceEqual(written)) exact++;
                else
                {
                    changed++;
                    Console.Error.WriteLine($"Save {index} build {save.BuildVersion} changed. Header matched {header}, body matched {body}.");
                }
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine($"Save {index} failed with {ex.GetBaseException().GetType().Name}.");
            }
        }
        Console.WriteLine($"Identical {exact}, changed {changed}, failed {failed}, skipped offline {skipped}. Builds {string.Join(", ", builds)}");
        return changed + failed > 0 || exact == 0 ? 1 : skipped == 0 ? 0 : 2;
    }
}
