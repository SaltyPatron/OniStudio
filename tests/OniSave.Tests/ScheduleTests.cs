using OniSave.Host;
using OniSave.Save;
using OniSave.Studio;
using Xunit;

namespace OniSave.Tests;

public sealed class ScheduleTests
{
    private static ColonySave Latest() => ColonySave.Load(ColonyFiles.Discover().First().Path);

    [Theory]
    [InlineData(ShiftPattern.Standard, "HWWWWWWWWWWWWWWWWWWDDSSS")]
    [InlineData(ShiftPattern.Marathon, "HWWWWWWWWWWWWWWWWWWWWDSS")]
    [InlineData(ShiftPattern.SleepThenBreak, "SDDWWWWWWWWWWWWWWWWWWWWS")]
    public void TimetableHasExpectedCyclicOrder(ShiftPattern pattern, string expected)
    {
        var ids = new Dictionary<char, string>
        {
            ['H'] = "Hygene", ['W'] = "Worktime", ['D'] = "Recreation", ['S'] = "Sleep"
        };
        Assert.Equal(24, expected.Length);
        for (int h = 0; h < 24; h++) Assert.Equal(ids[expected[h]], ScheduleService.ShiftBlock(pattern, h));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScheduleService.ShiftBlock(pattern, 24));
    }

    [GameFact(save: true)]
    public void AlarmSwitchesPreserveScheduleDataAndRoundTrip()
    {
        var save = Latest();
        var baseline = ColonySave.Load(save.Write());
        var rows = ScheduleService.GetSchedules(save);
        Assert.NotEmpty(rows);
        var initial = rows.Select(s => s.AlarmEnabled).ToArray();
        Assert.All(initial, flag => Assert.True(flag.HasValue));
        Assert.Equal(initial.Count(flag => flag == true), ScheduleService.SetAllScheduleAlarms(save, false));
        Assert.Equal(0, ScheduleService.SetAllScheduleAlarms(save, false));
        Assert.True(ScheduleService.SetScheduleAlarm(rows[0].RawSchedule, true));
        var reopened = ScheduleService.GetSchedules(ColonySave.Load(save.Write()));
        Assert.True(reopened[0].AlarmEnabled);
        Assert.All(reopened.Skip(1), s => Assert.False(s.AlarmEnabled));
        for (int i = 0; i < rows.Count; i++)
        {
            Assert.Equal(rows[i].Blocks, reopened[i].Blocks);
            Assert.Equal(rows[i].AssignedDuplicantNames, reopened[i].AssignedDuplicantNames);
            ScheduleService.SetScheduleAlarm(rows[i].RawSchedule, initial[i]!.Value);
        }
        Assert.True(baseline.OriginalBody.AsSpan().SequenceEqual(ColonySave.Load(save.Write()).OriginalBody));
        ScheduleService.SetScheduleAlarm(rows[0].RawSchedule, !initial[0]!.Value);
        Assert.Contains(ColonyDiff.Compare(baseline, save), line => line.Contains("Shift alarms enabled"));
    }

    [GameFact(save: true)]
    public void AddedAndRebuiltShiftsStartSilentAndSaveAllOffsets()
    {
        var save = Latest();
        ScheduleService.SetAllScheduleAlarms(save, true);
        Assert.True(ScheduleService.CreateSchedule(save, "Extra"));
        var added = ScheduleService.GetSchedules(ColonySave.Load(save.Write()));
        Assert.False(added[^1].AlarmEnabled);
        Assert.All(added.SkipLast(1), s => Assert.True(s.AlarmEnabled));

        var bionic = added.Where(s => s.IsBionic).ToArray();
        foreach (var pattern in Enum.GetValues<ShiftPattern>())
        {
            Assert.Equal(24, ScheduleService.StaggerSchedules(save, 24, pattern));
            var rows = ScheduleService.GetSchedules(ColonySave.Load(save.Write()));
            Assert.Equal(24 + bionic.Length, rows.Count);
            for (int i = 0; i < 24; i++)
            {
                Assert.False(rows[i].AlarmEnabled);
                Assert.Equal(24, rows[i].Blocks.Count);
                for (int h = 0; h < 24; h++)
                    Assert.Equal(ScheduleService.ShiftBlock(pattern, (h + 24 - i) % 24), rows[i].Blocks[h]);
            }
            for (int i = 0; i < bionic.Length; i++)
            {
                Assert.True(rows[24 + i].AlarmEnabled);
                Assert.Equal(bionic[i].Blocks, rows[24 + i].Blocks);
            }
        }
    }

    [GameFact]
    public void InstalledChoresLinkTheirActualAttributeInterestsAndTraitRestrictions()
    {
        var catalog = GameCatalog.Load();
        var work = catalog.ChoreDefinitions;
        Assert.Equal("Digging", work["Combat"].Attribute);
        Assert.Contains("ScaredyCat", work["Combat"].DisablingTraits);
        Assert.Contains("Joshua", work["Combat"].DisablingTraits);
        Assert.Equal("Botanist", work["Farming"].Attribute);
        Assert.Equal("Cooking", work["Cook"].Label);
        Assert.Contains("Farming", work["Farming"].Interests);
        Assert.Equal(["Mining"], work["Dig"].Interests);
        Assert.Contains("Suits", work["Hauling"].Interests);
        Assert.Contains("MedicalAid", work["MedicalAid"].Interests);
        Assert.Contains("Uncultured", work["Art"].DisablingTraits);
        Assert.False(work["Recreation"].UserPrioritizable);
        Assert.All(work.Values.SelectMany(c => c.Interests), id => Assert.Contains(id, catalog.SkillGroups));
    }

    [GameFact(save: true)]
    public void WorkOptimizerPreservesDisabledChoresAndRecreationOverrides()
    {
        var save = Latest();
        var catalog = GameCatalog.Load();
        var dupe = DuplicantService.GetDuplicants(save).First();
        ScheduleService.SetChorePriority(dupe, "Dig", 0);
        ScheduleService.SetChorePriority(dupe, "Recreation", 4);
        DuplicantService.AddTrait(dupe, "CantCook");
        ScheduleService.SetChorePriority(dupe, "Cook", 1);
        ScheduleService.AutoOptimizePriorities(save, catalog);
        var after = DuplicantService.GetDuplicants(ColonySave.Load(save.Write())).First();
        var priorities = ScheduleService.GetChorePriorities(after, catalog).ToDictionary(p => p.ChoreGroupId, p => p.Priority);
        Assert.Equal(0, priorities["Dig"]);
        Assert.Equal(4, priorities["Recreation"]);
        Assert.Equal(1, priorities["Cook"]);
        ScheduleService.SetWorkPriorities(after, catalog, 5);
        Assert.All(ScheduleService.GetChorePriorities(after, catalog),
            p => Assert.Equal(p.ChoreGroupId == "Recreation" ? 4 : 5, p.Priority));
    }
}
