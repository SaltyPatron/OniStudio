using OniSave.Host;
using OniSave.Save;
using OniSave.Studio;
using static OniSave.Studio.DuplicantService;

internal static class SkillRepair
{
    // This is an explicit all-grants build. Leave unknown mod IDs alone unless named.
    public static void Run(string source, string target, string[] removeUnknown)
    {
        var save = ColonySave.Load(source);
        var catalog = GameCatalog.Load();
        var dlcs = SaveContext.GetActiveDlcIds(save);
        var crew = GetDuplicants(save);
        if (crew.Count == 0) throw new InvalidDataException("No saved duplicants.");
        foreach (var id in removeUnknown)
            if (catalog.TryGetSkill(id, out _) || !crew.Any(d => GetMasteredSkills(d).Contains(id) || GetGrantedSkills(d).Contains(id)))
                throw new ArgumentException($"Expected a saved, unrecognized skill ID, got {id}.");

        void Apply()
        {
            foreach (var d in crew)
            {
                StripIncompatibleSkills(save, d, catalog);
                foreach (var id in removeUnknown) SetSkillState(d, id, SkillAcquisition.Unlearned);
                MasterAllValidSkills(save, d, catalog);
            }
        }

        var missing = crew.SelectMany(d => catalog.GetSkillsFor(SaveContext.GetDuplicantModel(save, d), dlcs)
            .Select(s => s.Id).Except(GetMasteredSkills(d))).GroupBy(id => id);
        foreach (var group in missing) Console.WriteLine($"Missing {group.Key} on {group.Count()}.");
        Apply();
        byte[] bytes = save.Write();
        Apply();
        if (!save.Write().AsSpan().SequenceEqual(bytes)) throw new InvalidDataException("Second application changed the save.");
        var copy = ColonySave.Load(bytes);
        var saved = GetDuplicants(copy).ToDictionary(SaveContext.GetInstanceId);
        foreach (var original in crew)
        {
            var d = saved[SaveContext.GetInstanceId(original)];
            var skills = catalog.GetSkillsFor(SaveContext.GetDuplicantModel(copy, d), dlcs);
            var summary = SummarizeSkills(copy, d, catalog);
            if (summary.Granted != skills.Count || summary.Learned != 0 || summary.OutsideCatalog.Intersect(removeUnknown).Any() ||
                !GetMasteredSkills(original).SetEquals(GetMasteredSkills(d)) || !GetGrantedSkills(original).SetEquals(GetGrantedSkills(d)))
                throw new InvalidDataException("Reloaded skills differ from the selected build.");
        }
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        output.Write(bytes);
        Console.WriteLine($"Verified {saved.Count} duplicants. Wrote {bytes.Length} bytes.");
    }
}
