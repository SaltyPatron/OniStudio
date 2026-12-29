using OniSave.Host;
using OniSave.Save;
using OniSave.Studio;

internal static class SuperVerifier
{
    public static int Run()
    {
        var catalog = GameCatalog.Load();
        if (!catalog.TryGetPersonality("MEEP", out var meep) || !catalog.TryGetPersonality("NIKOLA", out var nikola))
            throw new InvalidOperationException("Missing Meep or Nikola.");
        int organic = 0, bionic = 0, verified = 0, failed = 0, skipped = 0;
        foreach (var (file, index) in ColonyFiles.Discover().Select((file, i) => (file, i)))
        {
            try
            {
                if (File.GetAttributes(file.Path).HasFlag(FileAttributes.Offline)) { skipped++; continue; }
                var save = ColonySave.Load(file.Path);
                var samples = DuplicantService.GetDuplicants(save).GroupBy(d => SaveContext.GetDuplicantModel(save, d))
                    .Select(group => group.First()).ToList();
                if (samples.Count == 0) { skipped++; continue; }
                var ids = samples.Select(d => (Id: SaveContext.GetInstanceId(d), IsBot: SaveContext.IsBionic(save, d),
                    Original: DuplicantService.GetPersonality(d, catalog))).ToArray();
                void Apply()
                {
                    foreach (var d in samples)
                    {
                        DuplicantService.MakeSuperMeep(save, d, catalog, new SuperConfig());
                        DuplicantService.Dress(save, d, catalog, SuperOutfit.Atmo);
                    }
                }
                Apply();
                var first = save.WriteBody();
                Apply();
                if (!first.AsSpan().SequenceEqual(save.WriteBody())) throw new InvalidDataException("Second application changed the body.");
                var copy = ColonySave.Load(save.Write());
                foreach (var (id, isBot, original) in ids)
                {
                    var d = DuplicantService.GetDuplicants(copy).Single(d => SaveContext.GetInstanceId(d) == id);
                    var skills = catalog.GetSkillsFor(SaveContext.GetDuplicantModel(copy, d), SaveContext.GetActiveDlcIds(copy));
                    var summary = DuplicantService.SummarizeSkills(copy, d, catalog);
                    var groups = DuplicantService.GetAptitudes(d, catalog);
                    if (summary.Granted != skills.Count || summary.Learned != 0 || summary.Expectation != 0 ||
                        skills.Any(s => s.SkillGroup.Length > 0 && groups.GetValueOrDefault(s.SkillGroup) < new SuperConfig().Aptitude))
                        throw new InvalidDataException("Compatible skills or interests missing after reload.");
                    if (DuplicantService.GetPersonality(d, catalog) != original ||
                        DuplicantService.GetAccessorySlot(d, "headshape") != meep.HeadShape ||
                        DuplicantService.GetAccessorySlot(d, "eyes") != meep.Eyes ||
                        DuplicantService.GetAccessorySlot(d, "mouth") != meep.Mouth ||
                        DuplicantService.GetAccessorySlot(d, "hair") != nikola.Hair ||
                        DuplicantService.GetOutfitItem(d, "DupeTops", catalog) != "TopRaglanCobalt" ||
                        DuplicantService.GetOutfitItem(d, "AtmoSuitBelt", catalog) != "AtmoBeltBasicGold")
                        throw new InvalidDataException("Identity, hair or clothing mismatch.");
                    if (isBot) bionic++;
                    else organic++;
                }
                verified++;
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine($"Colony {index} failed. {ex.GetBaseException().Message}");
            }
        }
        Console.WriteLine($"Verified {verified} colonies, {organic} organic samples, {bionic} bionic samples. Failed {failed}, skipped {skipped}.");
        return failed > 0 || verified == 0 ? 1 : skipped > 0 ? 2 : 0;
    }
}
