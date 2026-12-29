using System.Globalization;
using System.Text.Json;
using OniSave.Format;
using OniSave.Sim;
using OniSave.Studio;

namespace OniSave.Save;

/// <summary>
/// What changed between two snapshots of a colony. Temperature drift is counted, not listed.
/// </summary>
public static class ColonyDiff
{
    public static IReadOnlyList<string> Compare(ColonySave older, ColonySave newer)
    {
        var lines = new List<string>();
        int olderCycle = HeaderInt(older, "numberOfCycles");
        int newerCycle = HeaderInt(newer, "numberOfCycles");
        int olderDupes = HeaderInt(older, "numberOfDuplicants");
        int newerDupes = HeaderInt(newer, "numberOfDuplicants");
        if (newerCycle > olderCycle)
        {
            lines.Add("Cycle " + olderCycle + " -> " + newerCycle + " of the same colony.");
        }
        else if (newerCycle == olderCycle)
        {
            lines.Add("Same cycle (" + newerCycle + ") of the same colony. A later save.");
        }
        else
        {
            lines.Add("Cycle went from " + olderCycle + " back to " + newerCycle + ".");
        }

        if (olderDupes != newerDupes)
        {
            lines.Add("Duplicants " + olderDupes + " -> " + newerDupes + ".");
        }

        long? olderNext = Setting(older, "nextUniqueID");
        long? newerNext = Setting(newer, "nextUniqueID");
        if (olderNext != null && newerNext != null && olderNext != newerNext)
        {
            lines.Add("nextUniqueID " + olderNext + " -> " + newerNext + ".");
        }

        if (older.Templates.Templates.Count != newer.Templates.Templates.Count)
        {
            lines.Add("Templates " + older.Templates.Templates.Count + " -> " + newer.Templates.Templates.Count + ".");
        }

        ScheduleSummaryLines(older, newer, lines);
        Dictionary<int, (string Prefab, GameObjectRecord Object)> before = Index(older);
        Dictionary<int, (string Prefab, GameObjectRecord Object)> after = Index(newer);
        var prefabs = new SortedSet<string>(StringComparer.Ordinal);
        foreach ((string prefab, _) in before.Values)
        {
            prefabs.Add(prefab);
        }

        foreach ((string prefab, _) in after.Values)
        {
            prefabs.Add(prefab);
        }

        var oldGroups = before.ToLookup(p => p.Value.Prefab, StringComparer.Ordinal);
        var newGroups = after.ToLookup(p => p.Value.Prefab, StringComparer.Ordinal);
        var countLines = new List<(int Delta, string Text)>();
        foreach (string prefab in prefabs)
        {
            int oldCount = oldGroups[prefab].Count();
            int newCount = newGroups[prefab].Count();
            if (oldCount != newCount)
            {
                countLines.Add((Math.Abs(newCount - oldCount), prefab + " " + oldCount + " -> " + newCount));
            }
        }

        foreach ((int _, string text) in countLines.OrderByDescending(item => item.Delta).ThenBy(item => item.Text, StringComparer.Ordinal).Take(40))
        {
            lines.Add(text);
        }

        if (countLines.Count > 40)
        {
            lines.Add((countLines.Count - 40) + " other prefab counts changed.");
        }

        foreach (int id in before.Keys.Intersect(after.Keys).Order())
        {
            (string prefab, GameObjectRecord left) = before[id];
            (_, GameObjectRecord right) = after[id];
            if (prefab != after[id].Prefab)
                lines.Add($"Instance {id} changed from {prefab} to {after[id].Prefab}.");
            if (prefab is not ("Minion" or "BionicMinion"))
            {
                continue;
            }

            string? sentence = MinionSentence(left, right);
            if (sentence != null)
            {
                lines.Add(sentence);
            }
        }

        int moves = 0;
        foreach (int id in before.Keys.Intersect(after.Keys).Order())
        {
            (string prefab, GameObjectRecord left) = before[id];
            (_, GameObjectRecord right) = after[id];
            if (prefab is "Minion" or "BionicMinion" || !Moved(left, right))
            {
                continue;
            }

            if (moves < 20)
            {
                lines.Add(prefab + " moved " + Place(left) + " -> " + Place(right) + ".");
            }

            moves++;
        }

        if (moves > 20)
        {
            lines.Add((moves - 20) + " other objects moved.");
        }

        var objectLines = new List<string>();
        foreach (string prefab in prefabs)
        {
            List<GameObjectRecord> removed = oldGroups[prefab].Where(pair => !after.ContainsKey(pair.Key)).Select(pair => pair.Value.Object).ToList();
            List<GameObjectRecord> added = newGroups[prefab].Where(pair => !before.ContainsKey(pair.Key)).Select(pair => pair.Value.Object).ToList();
            if (removed.Count == 0 && added.Count == 0)
            {
                continue;
            }

            if (removed.Count == added.Count && SamePlaces(removed, added))
            {
                objectLines.Add(prefab + " reissued " + removed.Count + " instance ids.");
                continue;
            }

            if (added.Count > 0)
            {
                objectLines.Add(ObjectLine(prefab == "Minion" ? "Added duplicant" : "Added " + added.Count + " " + prefab, added));
            }

            if (removed.Count > 0)
            {
                objectLines.Add(ObjectLine(prefab == "Minion" ? "Removed duplicant" : "Removed " + removed.Count + " " + prefab, removed));
            }
        }

        lines.AddRange(objectLines.Take(30));
        if (objectLines.Count > 30)
        {
            lines.Add((objectLines.Count - 30) + " other added, removed, or reissued prefabs.");
        }

        SimSummary(older, newer, lines);
        return lines;
    }

    private static void ScheduleSummaryLines(ColonySave older, ColonySave newer, List<string> lines)
    {
        var before = ScheduleService.GetSchedules(older);
        var after = ScheduleService.GetSchedules(newer);
        if (before.Count != after.Count) lines.Add($"Schedules {before.Count} → {after.Count}.");
        int oldOn = before.Count(s => s.AlarmEnabled == true);
        int newOn = after.Count(s => s.AlarmEnabled == true);
        if (oldOn != newOn) lines.Add($"Shift alarms enabled {oldOn} → {newOn}.");

        // Compare by position only when the names still match. A rebuild or
        // deletion can put an unrelated schedule at the same index.
        for (int i = 0; i < Math.Min(before.Count, after.Count); i++)
        {
            var a = before[i];
            var b = after[i];
            if (a.Name != b.Name) continue;
            if (a.AlarmEnabled != b.AlarmEnabled && a.AlarmEnabled.HasValue && b.AlarmEnabled.HasValue)
                lines.Add($"Shift {i + 1} ({b.Name}) · alarm {(b.AlarmEnabled.Value ? "enabled" : "muted")}.");
            if (!a.Blocks.SequenceEqual(b.Blocks))
                lines.Add($"Shift {i + 1} ({b.Name}) · timetable changed.");
        }
    }

    private static string? MinionSentence(GameObjectRecord left, GameObjectRecord right)
    {
        var bits = new List<string>();
        if (Moved(left, right))
        {
            bits.Add("moved " + Place(left) + " -> " + Place(right));
        }

        string role = Shown(left, "MinionResume", "currentRole");
        string nextRole = Shown(right, "MinionResume", "currentRole");
        if (role != nextRole)
        {
            bits.Add("role " + role + " -> " + nextRole);
        }

        string target = Shown(left, "MinionResume", "targetRole");
        string nextTarget = Shown(right, "MinionResume", "targetRole");
        if (target != nextTarget)
        {
            bits.Add("target role " + target + " -> " + nextTarget);
        }

        string hat = Shown(left, "MinionResume", "currentHat");
        string nextHat = Shown(right, "MinionResume", "currentHat");
        if (hat != nextHat)
        {
            bits.Add("hat " + hat + " -> " + nextHat);
        }

        double? xp = Real(left, "MinionResume", "totalExperienceGained");
        double? nextXp = Real(right, "MinionResume", "totalExperienceGained");
        if (xp != null && nextXp != null && Math.Abs(xp.Value - nextXp.Value) >= 0.05)
        {
            bits.Add("experience " + Format(xp.Value) + " -> " + Format(nextXp.Value));
        }

        int effects = Count(left, "Klei.AI.Effects", "saveLoadEffects");
        int nextEffects = Count(right, "Klei.AI.Effects", "saveLoadEffects");
        if (effects >= 0 && nextEffects >= 0 && effects != nextEffects)
        {
            bits.Add("effects " + effects + " -> " + nextEffects);
        }

        if (bits.Count == 0)
        {
            return null;
        }

        string name = Name(right) ?? Name(left) ?? "Duplicant";
        return name + " " + string.Join(". ", bits) + ".";
    }

    private static void SimSummary(ColonySave older, ColonySave newer, List<string> lines)
    {
        if (!SimGrid.TryRead(older.Body.Sim, out SimGrid? before) || before == null
            || !SimGrid.TryRead(newer.Body.Sim, out SimGrid? after) || after == null)
        {
            return;
        }

        if (before.Width != after.Width || before.Height != after.Height)
        {
            lines.Add("Sim " + before.Width + "x" + before.Height + " -> " + after.Width + "x" + after.Height + ".");
            return;
        }

        if (before.HasDisease != after.HasDisease) lines.Add("Disease layer presence changed.");
        if (before.HasBackwall != after.HasBackwall) lines.Add("Backwall layer presence changed.");

        const int block = 256;
        const int partition = block * 128;
        int cells = before.CellCount;
        var chunks = new (Dictionary<long, int> Changes, int Other, int Germs, int Walls)[(cells + partition - 1) / partition];
        Parallel.For(0, chunks.Length, part =>
        {
            int end = Math.Min(cells, (part + 1) * partition);
            var counts = new Dictionary<long, int>();
            int drift = 0, germs = 0, walls = 0;
            for (int start = part * partition; start < end; start += block)
            {
                int stop = Math.Min(start + block, end);
                if (before.EqualRange(after, start, stop - start)) continue;
                for (int i = start; i < stop; i++)
                {
                    int from = before.Element(i), to = after.Element(i);
                    if (from != to)
                    {
                        long key = ((long)from << 32) | (uint)to;
                        counts[key] = counts.GetValueOrDefault(key) + 1;
                    }
                    else if (!before.Bytes.AsSpan(SimGrid.HeaderSize + i * SimGrid.CellSize, SimGrid.CellSize)
                        .SequenceEqual(after.Bytes.AsSpan(SimGrid.HeaderSize + i * SimGrid.CellSize, SimGrid.CellSize))) drift++;
                    if (before.TryDisease(i, out int a, out int ac) && after.TryDisease(i, out int b, out int bc)
                        && (a != b || ac != bc)) germs++;
                    if (before.HasBackwall && after.HasBackwall && (before.Tail(i, 0) != after.Tail(i, 0)
                        || before.Tail(i, 1) != after.Tail(i, 1) || before.Tail(i, 2) != after.Tail(i, 2))) walls++;
                }
            }
            chunks[part] = (counts, drift, germs, walls);
        });
        var shifts = new Dictionary<long, int>();
        foreach (var chunk in chunks)
            foreach (var pair in chunk.Changes)
                shifts[pair.Key] = shifts.GetValueOrDefault(pair.Key) + pair.Value;
        int elementChanges = shifts.Values.Sum();
        int other = chunks.Sum(c => c.Other);
        int diseases = chunks.Sum(c => c.Germs);
        int backwalls = chunks.Sum(c => c.Walls);
        if (diseases != 0) lines.Add($"{diseases:N0} cells changed germs.");
        if (backwalls != 0) lines.Add($"{backwalls:N0} backwalls changed.");

        if (elementChanges == 0)
        {
            lines.Add("No cell changed element.");
        }
        else
        {
            IEnumerable<string> top = shifts
                .OrderByDescending(pair => pair.Value)
                .Take(6)
                .Select(pair => ElementNames.NameOf((int)(pair.Key >> 32)) + " -> " + ElementNames.NameOf((int)pair.Key) + " " + pair.Value.ToString("N0", CultureInfo.InvariantCulture));
            lines.Add(elementChanges.ToString("N0", CultureInfo.InvariantCulture) + " cells changed element. " + string.Join(", ", top) + ".");
        }

        if (other > 0)
        {
            lines.Add(other.ToString("N0", CultureInfo.InvariantCulture) + " cells retained their element but changed temperature, mass or radiation.");
        }
    }

    private static Dictionary<int, (string Prefab, GameObjectRecord Object)> Index(ColonySave save)
    {
        var map = new Dictionary<int, (string, GameObjectRecord)>();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            foreach (GameObjectRecord obj in group.Objects)
            {
                foreach (var c in obj.Components)
                    if (c.TypeName == "Storage" && c.Body is KObj storage && save.TryBindStorage(storage, out var items))
                        foreach (var item in items)
                        {
                            int storedId = InstanceId(item.Object);
                            if (storedId != 0) map[storedId] = (item.Tag, item.Object);
                        }
                int id = InstanceId(obj);
                if (id != 0)
                {
                    map[id] = (group.Name, obj);
                }
            }
        }

        return map;
    }

    private static int InstanceId(GameObjectRecord obj)
    {
        foreach (ComponentRecord component in obj.Components)
        {
            if (component.TypeName.Contains("KPrefabID", StringComparison.Ordinal)
                && component.Body is KObj body
                && body.Find("InstanceID") is KNumber number)
            {
                return (int)number.Signed;
            }
        }

        return 0;
    }

    private static bool Moved(GameObjectRecord left, GameObjectRecord right)
    {
        return Math.Abs(left.X - right.X) > 0.05f || Math.Abs(left.Y - right.Y) > 0.05f;
    }

    private static bool SamePlaces(List<GameObjectRecord> left, List<GameObjectRecord> right)
    {
        static string Key(GameObjectRecord obj) => Place(obj);
        return left.Select(Key).OrderBy(key => key, StringComparer.Ordinal)
            .SequenceEqual(right.Select(Key).OrderBy(key => key, StringComparer.Ordinal));
    }

    private static string ObjectLine(string title, List<GameObjectRecord> objects)
    {
        List<GameObjectRecord> ordered = objects.OrderBy(obj => obj.Y).ThenBy(obj => obj.X).ToList();
        var places = new List<string>();
        foreach (GameObjectRecord obj in ordered.Take(8))
        {
            string? name = Name(obj);
            places.Add(name == null ? Place(obj) : name + " at " + Place(obj));
        }

        string tail = ordered.Count > 8 ? " and " + (ordered.Count - 8) + " more" : "";
        return title + ": " + string.Join("; ", places) + tail + ".";
    }

    private static string Place(GameObjectRecord obj)
    {
        return obj.X.ToString("0.#", CultureInfo.InvariantCulture) + ", " + obj.Y.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private static string? Name(GameObjectRecord obj)
    {
        foreach (string type in new[] { "MinionIdentity", "KPrefabID" })
        {
            KValue? value = Member(obj, type, "name");
            if (value is KText text && !string.IsNullOrEmpty(text.Value))
            {
                return text.Value;
            }
        }

        return null;
    }

    private static string Shown(GameObjectRecord obj, string type, string name)
    {
        return Member(obj, type, name) switch
        {
            KText text when string.IsNullOrEmpty(text.Value) || text.Value == "NoRole" => "none",
            KText text => text.Value ?? "none",
            KNull or null => "none",
            KValue other => other.Summarize(),
        };
    }

    private static double? Real(GameObjectRecord obj, string type, string name)
    {
        return Member(obj, type, name) is KReal real ? real.Value : null;
    }

    private static int Count(GameObjectRecord obj, string type, string name)
    {
        return Member(obj, type, name) switch
        {
            KSequence sequence => sequence.Items.Count,
            KPod pod => pod.Count,
            _ => -1,
        };
    }

    private static KValue? Member(GameObjectRecord obj, string type, string name)
    {
        foreach (ComponentRecord component in obj.Components)
        {
            if (component.TypeName == type && component.Body is KObj body)
            {
                return body.Find(name);
            }
        }

        return null;
    }

    private static long? Setting(ColonySave save, string name)
    {
        return save.Body.Settings.Find(name) is KNumber number ? number.Signed : null;
    }

    private static int HeaderInt(ColonySave save, string name)
    {
        using JsonDocument document = JsonDocument.Parse(save.HeaderJson);
        if (!document.RootElement.TryGetProperty(name, out JsonElement value))
        {
            return 0;
        }

        return value.TryGetInt32(out int number) ? number : 0;
    }

    private static string Format(double value)
    {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
