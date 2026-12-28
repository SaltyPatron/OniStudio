using OniSave.Format;
using OniSave.Save;
using OniSave.Studio;

internal static class RoundTripVerifier
{
    public static int Run()
    {
        int exact = 0, changed = 0, failed = 0, skipped = 0;
        var builds = new SortedSet<uint>();
        var coverage = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int bound = 0, nested = 0, opaque = 0, rawComponents = 0;
        foreach (var (entry, index) in ColonyFiles.Discover().Select((f, i) => (f, i)))
        {
            try
            {
                if (File.GetAttributes(entry.Path).HasFlag(FileAttributes.Offline)) { skipped++; continue; }
                byte[] original = File.ReadAllBytes(entry.Path);
                var save = ColonySave.Load(original);
                builds.Add(save.BuildVersion);
                var dlcs = SaveContext.GetActiveDlcIds(save);
                string mods = save.Body.Root.Find("active_mods") switch
                {
                    KSequence list => list.Items.Count > 0 ? "active mods" : "empty mod list",
                    _ => "mod list unavailable"
                };
                string key = $"{save.BuildVersion} · {(dlcs.Count == 0 ? "no DLC listed" : string.Join("+", dlcs.Order()))} · {mods}";
                coverage[key] = coverage.GetValueOrDefault(key) + 1;
                void Inspect(GameObjectRecord record, bool inside)
                {
                    foreach (var component in record.Components)
                    {
                        if (component.Body is KBlob) rawComponents++;
                        if (component.TypeName != "Storage" || component.Body is not KObj storage) continue;
                        if (!save.TryBindStorage(storage, out var items)) { opaque++; continue; }
                        bound++;
                        if (inside) nested++;
                        foreach (var item in items) Inspect(item.Object, true);
                    }
                }
                foreach (var record in save.Body.Groups.SelectMany(g => g.Objects)) Inspect(record, false);
                byte[] written = save.Write();
                var check = ColonySave.Load(written);
                bool body = check.OriginalBody.AsSpan().SequenceEqual(save.OriginalBody);
                bool header = original.AsSpan(0, save.OriginalTemplatesOffset).SequenceEqual(written.AsSpan(0, check.OriginalTemplatesOffset));
                bool directory = original.AsSpan(save.OriginalTemplatesOffset, save.OriginalPayloadOffset - save.OriginalTemplatesOffset)
                    .SequenceEqual(written.AsSpan(check.OriginalTemplatesOffset, check.OriginalPayloadOffset - check.OriginalTemplatesOffset));
                bool payload = original.AsSpan(save.OriginalPayloadOffset).SequenceEqual(written.AsSpan(check.OriginalPayloadOffset));
                if (header && directory && payload && body && original.AsSpan().SequenceEqual(written)) exact++;
                else
                {
                    changed++;
                    Console.Error.WriteLine($"Save {index} build {save.BuildVersion} changed. Matched header {header}, templates {directory}, " +
                        $"stored payload {payload} (compression {save.Compression}), uncompressed body {body}.");
                }
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine($"Save {index} failed with {ex.GetBaseException().GetType().Name}.");
            }
        }
        foreach (var (key, count) in coverage) Console.WriteLine($"{count} read · {key}");
        Console.WriteLine($"Storage bound {bound} including {nested} nested, unparsed storage {opaque}, raw components {rawComponents}.");
        Console.WriteLine($"Identical {exact}, changed {changed}, failed {failed}, skipped offline {skipped}. Builds {string.Join(", ", builds)}");
        return changed + failed > 0 || exact == 0 ? 1 : skipped == 0 ? 0 : 2;
    }
}
