using OniSave.Format;
using OniSave.Save;

namespace OniSave.Studio;

public sealed record WarpEndpoint(string Prefab, int? WorldId, string WorldName, int X, int Y, bool Queued);

/// <summary>Candidate endpoints from the save. ONI resolves actual receivers at runtime.</summary>
public static class TeleportNetwork
{
    public static string? Receiver(string id) => id switch
    {
        "WarpPortal" => "WarpReceiver",
        "WarpConduitSender" => "WarpConduitReceiver",
        _ => null
    };

    public static IEnumerable<WarpEndpoint> Candidates(WarpEndpoint sender, IEnumerable<WarpEndpoint> all)
    {
        var receiver = Receiver(sender.Prefab);
        return all.Where(p => receiver != null && p.Prefab == receiver && p.WorldId.HasValue &&
            sender.WorldId.HasValue && p.WorldId != sender.WorldId);
    }

    public static List<WarpEndpoint> Read(ColonySave save)
    {
        var worlds = ColonyWorlds.Read(save);
        var results = new List<WarpEndpoint>();
        static bool IsWarp(string id) => id is "WarpPortal" or "WarpReceiver" or "WarpConduitSender" or "WarpConduitReceiver" or "TeleportalPad";
        void Add(string prefab, int x, int y, bool queued)
        {
            var world = worlds.FirstOrDefault(w => (uint)(x - ColonyWorlds.WorldOriginX(w)) < w.Width &&
                (uint)(y - ColonyWorlds.WorldOriginY(w)) < w.Height);
            results.Add(new(prefab, world?.Id, world?.Name ?? "Unknown world", x, y, queued));
        }

        foreach (var group in save.Body.Groups.Where(g => IsWarp(g.Name)))
            foreach (var record in group.Objects)
                Add(group.Name, (int)Math.Floor(record.X), (int)Math.Floor(record.Y), false);

        if (SaveContext.GetSaveGameComponent(save, "WorldGenSpawner")?.Find("spawnInfos") is KSequence pending)
            foreach (var item in pending.Items.OfType<KObj>())
                if (item.Find("id") is KText { Value: string id } && IsWarp(id) &&
                    item.Find("location_x") is KNumber x && item.Find("location_y") is KNumber y)
                    Add(id, (int)x.Signed, (int)y.Signed, true);

        return results.OrderBy(p => p.WorldId).ThenBy(p => p.Prefab, StringComparer.Ordinal).ToList();
    }
}
