using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public sealed class ScheduleSummary
{
    public required KObj RawSchedule { get; init; }

    public required string Name { get; set; }

    public required bool IsBionic { get; init; }

    public required List<string> Blocks { get; init; }

    public required List<string> AssignedDuplicantNames { get; init; }
}

/// <summary>
/// Chore priority editor, passion-based priority optimizer, and staggered shift builder
/// supporting both organic and bionic Duplicant schedules.
/// </summary>
public static class ScheduleService
{
    private const string SchedulableRefType = "Ref`1[[Schedulable, Assembly-CSharp, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null]]";

    private static readonly (string ChoreGroup, string[] SkillGroups, string[] Attributes)[] ChoreGroupMappings =
    [
        ("Dig", ["Mining"], ["Digging"]),
        ("Build", ["Building"], ["Construction"]),
        ("Research", ["Research"], ["Learning"]),
        ("Cook", ["Cooking"], ["Cooking"]),
        ("Farming", ["Farming"], ["Botanist"]),
        ("Ranching", ["Ranching"], ["Ranching"]),
        ("MachineOperating", ["Technicals"], ["Machinery"]),
        ("MedicalAid", ["MedicalAid"], ["Caring"]),
        ("Art", ["Art"], ["Art"]),
        ("Combat", ["Combat"], ["Athletics", "Strength"]),
        ("Rocketry", ["Rocketry"], ["SpaceNavigation", "Learning"]),
        ("Hauling", ["Hauling", "Suits"], ["Strength", "Athletics"]),
        ("Storage", ["Hauling"], ["Strength"]),
        ("Basekeeping", ["Basekeeping"], ["Strength", "Athletics"]),
        ("LifeSupport", ["Hauling", "Technicals"], ["Strength", "Machinery"]),
        ("Toggle", ["Technicals", "Basekeeping"], ["Athletics", "Machinery"]),
        ("Recreation", [], []),
    ];

    public static List<(string ChoreGroupId, int Priority)> GetChorePriorities(GameObjectRecord dupe, GameCatalog catalog)
    {
        var result = new List<(string, int)>();
        KObj? cc = SaveContext.FindComponent(dupe, "ChoreConsumer");
        if (cc?.Find("choreGroupPriorities") is not KMap map) return result;

        var hashToChore = new Dictionary<int, string>();
        foreach (string cg in catalog.ChoreGroups) hashToChore[ElementNames.Sdbm(cg)] = cg;
        foreach (var (cg, _, _) in ChoreGroupMappings) hashToChore.TryAdd(ElementNames.Sdbm(cg), cg);

        var byId = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (KPair pair in map.Entries)
        {
            if (pair.Key is KObj k && k.Find("hash") is KNumber h && pair.Value is KObj v && v.Find("priority") is KNumber p)
            {
                if (hashToChore.TryGetValue((int)h.Signed, out string? name))
                {
                    byId[name] = (int)p.Signed;
                }
            }
        }

        foreach (var (cg, _, _) in ChoreGroupMappings)
        {
            if (byId.TryGetValue(cg, out int prio)) result.Add((cg, prio));
            else if (catalog.ChoreGroups.Contains(cg, StringComparer.Ordinal)) result.Add((cg, 3));
        }

        return result;
    }

    public static void SetChorePriority(GameObjectRecord dupe, string choreGroupId, int priority)
    {
        priority = Math.Clamp(priority, 0, 5);
        KObj? cc = SaveContext.FindComponent(dupe, "ChoreConsumer");
        if (cc?.Find("choreGroupPriorities") is not KMap map) return;

        int targetHash = ElementNames.Sdbm(choreGroupId);
        foreach (KPair pair in map.Entries)
        {
            if (pair.Key is KObj k && k.Find("hash") is KNumber h && (int)h.Signed == targetHash)
            {
                if (pair.Value is KObj v && v.Find("priority") is KNumber p) p.Bits = unchecked((uint)priority);
                return;
            }
        }

        var keyObj = new KObj { TypeName = "HashedString" };
        keyObj.Members.Add(new KMember { Name = "hash", Value = new KNumber { Kind = SerializationKind.Int32, Bits = unchecked((uint)targetHash) } });
        var valObj = new KObj { TypeName = "ChoreConsumer+PriorityInfo" };
        valObj.Members.Add(new KMember { Name = "priority", Value = new KNumber { Kind = SerializationKind.Int32, Bits = unchecked((uint)priority) } });
        map.Entries.Add(new KPair { Key = keyObj, Value = valObj });
    }

    public static void SetAllPriorities(ColonySave save, GameCatalog catalog, int priority)
    {
        priority = Math.Clamp(priority, 0, 5);
        foreach (GameObjectRecord dupe in DuplicantService.GetDuplicants(save))
        {
            foreach (var (cg, _, _) in ChoreGroupMappings)
            {
                SetChorePriority(dupe, cg, cg == "Recreation" ? 3 : priority);
            }
        }
    }

    public static int AutoOptimizePriorities(ColonySave save, GameCatalog catalog)
    {
        IReadOnlyList<GameObjectRecord> dupes = DuplicantService.GetDuplicants(save);
        if (dupes.Count == 0) return 0;

        var scores = new Dictionary<(int DupeIdx, string ChoreGroup), float>();
        for (int i = 0; i < dupes.Count; i++)
        {
            GameObjectRecord dupe = dupes[i];
            HashSet<string> interests = DuplicantService.GetInterests(dupe, catalog);
            var attrDict = DuplicantService.GetAttributeLevels(dupe, catalog)
                .ToDictionary(a => a.AttributeId, a => a.Level, StringComparer.OrdinalIgnoreCase);
            var traits = new HashSet<string>(DuplicantService.GetTraits(dupe), StringComparer.OrdinalIgnoreCase);

            foreach (var (cg, skillGroups, attrs) in ChoreGroupMappings)
            {
                if (cg == "Recreation")
                {
                    SetChorePriority(dupe, cg, 3);
                    continue;
                }

                if ((cg == "Research" && traits.Contains("CantResearch"))
                    || (cg == "Cook" && traits.Contains("CantCook"))
                    || (cg == "Dig" && traits.Contains("CantDig"))
                    || (cg == "Build" && traits.Contains("CantBuild"))
                    || (cg == "Combat" && traits.Contains("ScaredyCat"))
                    || (cg == "Art" && traits.Contains("Uncultured"))
                    || (cg == "MedicalAid" && traits.Contains("Hemophobia")))
                {
                    scores[(i, cg)] = -100f;
                    SetChorePriority(dupe, cg, 0);
                    continue;
                }

                float score = 0f;
                foreach (string sg in skillGroups)
                {
                    if (interests.Contains(sg)) score += 25f;
                }

                if (attrs.Length > 0) score += (float)attrs.Average(a => attrDict.GetValueOrDefault(a, 0));
                scores[(i, cg)] = score;

                int prio = score >= 25f ? 5 : score >= 8f ? 4 : 3;
                SetChorePriority(dupe, cg, prio);
            }

            var ranked = ChoreGroupMappings
                .Where(m => m.ChoreGroup is not ("Recreation" or "Combat" or "Rocketry"))
                .Select(m => (m.ChoreGroup, Score: scores.GetValueOrDefault((i, m.ChoreGroup), 0f)))
                .Where(x => x.Score >= 0f)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => (i + x.ChoreGroup.GetHashCode()) & 0x7FFFFFFF)
                .ToList();

            for (int r = 0; r < ranked.Count; r++)
            {
                if (r < 3) SetChorePriority(dupe, ranked[r].ChoreGroup, 5);
                else if (r < 6 && scores.GetValueOrDefault((i, ranked[r].ChoreGroup), 0f) < 25f) SetChorePriority(dupe, ranked[r].ChoreGroup, 4);
            }
        }

        string[] essential = ["Dig", "Build", "Research", "Cook", "Farming", "Ranching", "MachineOperating", "LifeSupport", "Hauling", "Basekeeping"];
        int minSpecialists = Math.Max(1, (int)Math.Ceiling(dupes.Count / 6.0));
        foreach (string cg in essential)
        {
            foreach (int idx in Enumerable.Range(0, dupes.Count)
                .OrderByDescending(idx => scores.GetValueOrDefault((idx, cg), -100f))
                .ThenBy(idx => idx)
                .Take(minSpecialists))
            {
                if (scores.GetValueOrDefault((idx, cg), -100f) >= 0f)
                {
                    SetChorePriority(dupes[idx], cg, 5);
                }
            }
        }

        return dupes.Count;
    }

    public static void SetScheduleBlock(KObj schedule, int hour, string groupId)
    {
        if (hour < 0 || schedule.Find("blocks") is not KSequence blockSeq || hour >= blockSeq.Items.Count) return;
        if (blockSeq.Items[hour] is not KObj block) return;

        string normalized = groupId switch
        {
            "Hygene" => "Hygene",
            "Recreation" => "Recreation",
            "Sleep" => "Sleep",
            _ => "Worktime",
        };
        string blockName = normalized switch
        {
            "Hygene" => "Bathtime",
            "Recreation" => "Downtime",
            "Sleep" => "Bedtime",
            _ => "Work",
        };

        if (block.Find("GroupId") is KText g) g.Value = normalized;
        if (block.Find("name") is KText n) n.Value = blockName;
    }

    public static void RenameSchedule(KObj schedule, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        if (schedule.Find("name") is KText nameField) nameField.Value = newName.Trim();
    }

    public static void AssignDuplicantToSchedule(ColonySave save, KObj targetSchedule, int dupeInstanceId)
    {
        if (dupeInstanceId <= 0) return;
        RemoveDuplicantFromSchedules(save, dupeInstanceId);
        if (targetSchedule.Find("assigned") is KSequence assigned)
        {
            AddSchedulableRef(assigned, dupeInstanceId);
        }
    }

    public static bool CreateSchedule(ColonySave save, string name)
    {
        KObj? sm = SaveContext.GetSaveGameComponent(save, "ScheduleManager");
        if (sm?.Find("schedules") is not KSequence schedules || schedules.Items.Count == 0) return false;

        KObj? template = schedules.Items.OfType<KObj>().FirstOrDefault(s => (s.Find("isDefaultForBionics") as KBool)?.Value != true)
            ?? schedules.Items.OfType<KObj>().FirstOrDefault();
        if (template == null) return false;

        byte[] tones = (template.Find("tones") as KPod)?.Raw.ToArray() ?? new byte[16];
        int toneCount = (template.Find("tones") as KPod)?.Count ?? 4;
        var cloneBlocks = new List<KValue>();
        if (template.Find("blocks") is KSequence tmplBlocks)
        {
            foreach (KObj tb in tmplBlocks.Items.OfType<KObj>())
            {
                string gid = (tb.Find("GroupId") as KText)?.Value ?? "Worktime";
                string bName = (tb.Find("name") as KText)?.Value ?? "Work";
                var nb = new KObj { TypeName = tb.TypeName };
                nb.Members.Add(new KMember { Name = "name", Value = new KText { Value = bName } });
                nb.Members.Add(new KMember { Name = "GroupId", Value = new KText { Value = gid } });
                cloneBlocks.Add(nb);
            }
        }

        var sched = new KObj { TypeName = template.TypeName };
        foreach (KMember m in template.Members)
        {
            KValue val;
            if (m.Name == "blocks")
            {
                var seq = new KSequence { Kind = SerializationKind.List, ItemType = (m.Value as KSequence)?.ItemType };
                seq.Items.AddRange(cloneBlocks);
                val = seq;
            }
            else
            {
                val = m.Name switch
                {
                    "name" => new KText { Value = string.IsNullOrWhiteSpace(name) ? $"Shift {schedules.Items.Count + 1}" : name.Trim() },
                    "assigned" => new KSequence { Kind = SerializationKind.List, ItemType = (m.Value as KSequence)?.ItemType },
                    "tones" => new KPod { Collection = SerializationKind.Array, Element = SerializationKind.Int32, Count = toneCount, Raw = tones.ToArray() },
                    "isDefaultForBionics" => new KBool { Value = false },
                    "alarmActivated" => new KBool { Value = true },
                    _ => m.Value,
                };
            }

            sched.Members.Add(new KMember { Name = m.Name, Value = val });
        }

        schedules.Items.Add(sched);
        return true;
    }

    public static bool DeleteSchedule(ColonySave save, KObj schedule)
    {
        KObj? sm = SaveContext.GetSaveGameComponent(save, "ScheduleManager");
        if (sm?.Find("schedules") is not KSequence schedules || schedules.Items.Count <= 1) return false;
        if (!schedules.Items.Remove(schedule)) return false;

        // Reassign any Duplicants that were on the deleted shift
        KObj? fallback = schedules.Items.OfType<KObj>().FirstOrDefault();
        if (fallback?.Find("assigned") is KSequence fallbackAssigned && schedule.Find("assigned") is KSequence oldAssigned)
        {
            foreach (KObj r in oldAssigned.Items.OfType<KObj>())
            {
                int id = (int)((r.Find("id") as KNumber)?.Signed ?? -1);
                if (id > 0) AddSchedulableRef(fallbackAssigned, id);
            }
        }

        return true;
    }

    public static void AssignDuplicantToLeastLoadedSchedule(ColonySave save, int dupeInstanceId, bool isBionic = false)
    {
        if (dupeInstanceId <= 0) return;
        KObj? sm = SaveContext.GetSaveGameComponent(save, "ScheduleManager");
        if (sm?.Find("schedules") is not KSequence schedules || schedules.Items.Count == 0) return;

        RemoveDuplicantFromSchedules(save, dupeInstanceId);

        KObj? targetSchedule = schedules.Items
            .OfType<KObj>()
            .Where(s => ((s.Find("isDefaultForBionics") as KBool)?.Value == true) == isBionic)
            .OrderBy(s => (s.Find("assigned") as KSequence)?.Items.Count ?? 0)
            .FirstOrDefault()
            ?? schedules.Items.OfType<KObj>().FirstOrDefault();

        if (targetSchedule?.Find("assigned") is KSequence assigned)
        {
            AddSchedulableRef(assigned, dupeInstanceId);
        }
    }

    public static void RemoveDuplicantFromSchedules(ColonySave save, int dupeInstanceId)
    {
        KObj? sm = SaveContext.GetSaveGameComponent(save, "ScheduleManager");
        if (sm?.Find("schedules") is not KSequence schedules) return;

        foreach (KObj sched in schedules.Items.OfType<KObj>())
        {
            if (sched.Find("assigned") is KSequence assigned)
            {
                assigned.Items.RemoveAll(item => item is KObj r && (r.Find("id") as KNumber)?.Signed == dupeInstanceId);
            }
        }
    }

    public static List<ScheduleSummary> GetSchedules(ColonySave save)
    {
        var result = new List<ScheduleSummary>();
        KObj? sm = SaveContext.GetSaveGameComponent(save, "ScheduleManager");
        if (sm?.Find("schedules") is not KSequence schedules) return result;

        var dupeNameById = new Dictionary<int, string>();
        foreach (GameObjectRecord dupe in DuplicantService.GetDuplicants(save))
        {
            int id = SaveContext.GetInstanceId(dupe);
            if (id > 0) dupeNameById[id] = DuplicantService.GetName(dupe);
        }

        foreach (KObj sched in schedules.Items.OfType<KObj>())
        {
            string name = (sched.Find("name") as KText)?.Value ?? "Schedule";
            bool isBionic = (sched.Find("isDefaultForBionics") as KBool)?.Value == true;
            var blocks = new List<string>(24);
            if (sched.Find("blocks") is KSequence blockSeq)
            {
                foreach (KObj b in blockSeq.Items.OfType<KObj>())
                {
                    blocks.Add((b.Find("GroupId") as KText)?.Value ?? "Worktime");
                }
            }

            var assignedNames = new List<string>();
            if (sched.Find("assigned") is KSequence assignedSeq)
            {
                foreach (KObj r in assignedSeq.Items.OfType<KObj>())
                {
                    int id = (int)((r.Find("id") as KNumber)?.Signed ?? -1);
                    if (dupeNameById.TryGetValue(id, out string? dName)) assignedNames.Add(dName);
                }
            }

            result.Add(new ScheduleSummary
            {
                RawSchedule = sched,
                Name = name,
                IsBionic = isBionic,
                Blocks = blocks,
                AssignedDuplicantNames = assignedNames,
            });
        }

        return result;
    }

    public static int StaggerSchedules(ColonySave save, int shiftCount, bool marathonMode = false)
    {
        KObj? sm = SaveContext.GetSaveGameComponent(save, "ScheduleManager");
        if (sm?.Find("schedules") is not KSequence schedules || schedules.Items.Count == 0) return 0;

        IReadOnlyList<GameObjectRecord> allDupes = DuplicantService.GetDuplicants(save);
        var organicDupes = allDupes.Where(d => SaveContext.GetInstanceId(d) > 0 && !SaveContext.IsBionic(save, d)).ToList();
        var bionicDupes = allDupes.Where(d => SaveContext.GetInstanceId(d) > 0 && SaveContext.IsBionic(save, d)).ToList();
        if (organicDupes.Count == 0 && bionicDupes.Count == 0) return 0;

        shiftCount = Math.Clamp(shiftCount, 1, 24);
        KObj? templateSchedule = schedules.Items.OfType<KObj>()
            .FirstOrDefault(s => (s.Find("isDefaultForBionics") as KBool)?.Value != true)
            ?? schedules.Items.OfType<KObj>().FirstOrDefault();
        if (templateSchedule == null) return 0;

        byte[] defaultTones = (templateSchedule.Find("tones") as KPod)?.Raw.ToArray() ?? new byte[16];
        int toneCount = (templateSchedule.Find("tones") as KPod)?.Count ?? 4;
        var bionicSchedules = schedules.Items.OfType<KObj>().Where(s => (s.Find("isDefaultForBionics") as KBool)?.Value == true).ToList();

        schedules.Items.Clear();

        static (string BlockName, string GroupId) BlockAtBaseHour(int baseHour, bool marathon)
        {
            if (baseHour == 0) return ("Bathtime", "Hygene");
            if (marathon)
            {
                if (baseHour <= 20) return ("Work", "Worktime");
                if (baseHour == 21) return ("Downtime", "Recreation");
                return ("Bedtime", "Sleep");
            }

            if (baseHour <= 18) return ("Work", "Worktime");
            if (baseHour <= 20) return ("Downtime", "Recreation");
            return ("Bedtime", "Sleep");
        }

        KSequence? templateBlocks = templateSchedule.Find("blocks") as KSequence;
        KSequence? templateAssigned = templateSchedule.Find("assigned") as KSequence;

        var createdShifts = new List<(KObj Schedule, int OffsetHours, KSequence Assigned)>(shiftCount);
        for (int s = 0; s < shiftCount; s++)
        {
            int offsetHours = (int)Math.Round(s * 24.0 / shiftCount) % 24;
            string shiftLabel = marathonMode
                ? $"Marathon Shift {s + 1} ({offsetHours:D2}:00)"
                : $"Staggered Shift {s + 1} ({offsetHours:D2}:00)";

            var blockSeq = new KSequence
            {
                Kind = templateBlocks?.Kind ?? SerializationKind.List,
                ItemType = templateBlocks?.ItemType ?? new TypeNode { Info = (byte)SerializationKind.UserDefined, Name = "ScheduleBlock" },
            };

            for (int h = 0; h < 24; h++)
            {
                int baseHour = (h - offsetHours + 24) % 24;
                (string bName, string gId) = BlockAtBaseHour(baseHour, marathonMode);
                var blockObj = new KObj { TypeName = "ScheduleBlock" };
                blockObj.Members.Add(new KMember { Name = "name", Value = new KText { Value = bName } });
                blockObj.Members.Add(new KMember { Name = "GroupId", Value = new KText { Value = gId } });
                blockSeq.Items.Add(blockObj);
            }

            var assignedSeq = new KSequence
            {
                Kind = templateAssigned?.Kind ?? SerializationKind.List,
                ItemType = templateAssigned?.ItemType ?? new TypeNode { Info = (byte)SerializationKind.UserDefined, Name = SchedulableRefType },
            };

            var schedObj = new KObj { TypeName = "Schedule" };
            schedObj.Members.Add(new KMember { Name = "blocks", Value = blockSeq });
            schedObj.Members.Add(new KMember { Name = "assigned", Value = assignedSeq });
            schedObj.Members.Add(new KMember { Name = "name", Value = new KText { Value = shiftLabel } });
            schedObj.Members.Add(new KMember { Name = "alarmActivated", Value = new KBool { Value = true } });
            schedObj.Members.Add(new KMember
            {
                Name = "tones",
                Value = new KPod { Collection = SerializationKind.Array, Element = SerializationKind.Int32, Count = toneCount, Raw = defaultTones.ToArray() },
            });
            schedObj.Members.Add(new KMember { Name = "isDefaultForBionics", Value = new KBool { Value = false } });
            schedObj.Members.Add(new KMember { Name = "progressTimetableIdx", Value = new KNumber { Kind = SerializationKind.Int32, Bits = 0 } });

            schedules.Items.Add(schedObj);
            createdShifts.Add((schedObj, offsetHours, assignedSeq));
        }

        // Keep bionic schedules and re-seat bionic duplicants on them cleanly
        foreach (KObj bionic in bionicSchedules)
        {
            if (bionic.Find("assigned") is KSequence bAssigned) bAssigned.Items.Clear();
            schedules.Items.Add(bionic);
        }

        for (int i = 0; i < bionicDupes.Count; i++)
        {
            int id = SaveContext.GetInstanceId(bionicDupes[i]);
            if (bionicSchedules.Count > 0 && bionicSchedules[i % bionicSchedules.Count].Find("assigned") is KSequence bAssigned)
            {
                AddSchedulableRef(bAssigned, id);
            }
            else if (createdShifts.Count > 0)
            {
                AddSchedulableRef(createdShifts[i % createdShifts.Count].Assigned, id);
            }
        }

        if (sm.Find("scheduleNameIncrementor") is KNumber inc)
        {
            inc.Bits = unchecked((uint)schedules.Items.Count);
        }

        // Trait-aware assignment for organic duplicants
        var earlyBirds = new List<GameObjectRecord>();
        var nightOwls = new List<GameObjectRecord>();
        var regular = new List<GameObjectRecord>();
        foreach (GameObjectRecord dupe in organicDupes)
        {
            List<string> traits = DuplicantService.GetTraits(dupe);
            bool night = traits.Contains("NightOwl", StringComparer.OrdinalIgnoreCase);
            bool early = traits.Contains("EarlyBird", StringComparer.OrdinalIgnoreCase);
            if (night && !early) nightOwls.Add(dupe);
            else if (early && !night) earlyBirds.Add(dupe);
            else regular.Add(dupe);
        }

        bool IsWorkingDuring(int offsetHours, int startHour, int endHourInclusive)
        {
            for (int h = startHour; h <= endHourInclusive; h++)
            {
                if (BlockAtBaseHour((h - offsetHours + 24) % 24, marathonMode).GroupId != "Worktime") return false;
            }

            return true;
        }

        void SeatGroup(List<GameObjectRecord> group, Func<int, bool> preferred)
        {
            foreach (GameObjectRecord dupe in group)
            {
                var best = createdShifts
                    .OrderByDescending(x => preferred(x.OffsetHours) ? 1 : 0)
                    .ThenBy(x => x.Assigned.Items.Count)
                    .First();
                AddSchedulableRef(best.Assigned, SaveContext.GetInstanceId(dupe));
            }
        }

        SeatGroup(earlyBirds, off => IsWorkingDuring(off, 0, 4));
        SeatGroup(nightOwls, off => IsWorkingDuring(off, 21, 23));
        SeatGroup(regular, _ => true);

        return createdShifts.Count;
    }

    private static void AddSchedulableRef(KSequence assigned, int instanceId)
    {
        var refObj = new KObj { TypeName = SchedulableRefType };
        refObj.Members.Add(new KMember
        {
            Name = "id",
            Value = new KNumber { Kind = SerializationKind.Int32, Bits = unchecked((uint)instanceId) },
        });
        assigned.Items.Add(refObj);
    }
}
