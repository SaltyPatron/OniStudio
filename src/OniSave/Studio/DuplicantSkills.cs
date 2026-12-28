using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public enum SkillAcquisition { Unlearned, Learned, Granted }

public sealed record SkillSummary(int Learned, int Granted, int Morale, int Expectation,
    string[] MissingPrerequisites, string[] OrphanGrants, string[] OutsideCatalog);

public static partial class DuplicantService
{
    public static HashSet<string> GetGrantedSkills(GameObjectRecord dupe) =>
        SaveContext.FindComponent(dupe, "MinionResume")?.Find("GrantedSkillIDs") is KSequence grants
            ? grants.Items.OfType<KText>().Select(t => t.Value).OfType<string>().ToHashSet(StringComparer.Ordinal) : [];

    public static Dictionary<string, float> GetAptitudes(GameObjectRecord dupe, GameCatalog catalog)
    {
        var result = new Dictionary<string, float>(StringComparer.Ordinal);
        if (SaveContext.FindComponent(dupe, "MinionResume")?.Find("AptitudeBySkillGroup") is KMap map)
        {
            var byHash = catalog.SkillGroups.ToDictionary(g => ElementNames.Sdbm(g));
            foreach (KPair pair in map.Entries)
                if (pair.Key is KObj hs && hs.Find("hash") is KNumber num && pair.Value is KReal r &&
                    byHash.TryGetValue((int)num.Signed, out string? group))
                    result[group] = (float)r.Value;
        }
        return result;
    }

    public static HashSet<string> GetInterests(GameObjectRecord dupe, GameCatalog catalog) =>
        GetAptitudes(dupe, catalog).Where(p => p.Value > 0).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);

    // Mirrors MinionResume.UpdateMorale / UpdateExpectations. Neither the UI
    // heart nor the skill picker preview indicates the actual modifier value.
    public static SkillSummary SummarizeSkills(ColonySave save, GameObjectRecord dupe, GameCatalog catalog)
    {
        var skills = catalog.GetSkillsFor(SaveContext.GetDuplicantModel(save, dupe), SaveContext.GetActiveDlcIds(save));
        var mastered = GetMasteredSkills(dupe);
        var granted = GetGrantedSkills(dupe);
        var aptitudes = GetAptitudes(dupe, catalog);
        int learned = 0, gifts = 0, morale = 0, expectation = 0;
        HashSet<string> missing = new(StringComparer.Ordinal);
        foreach (var skill in skills)
        {
            if (!mastered.Contains(skill.Id)) continue;
            if (granted.Contains(skill.Id)) { gifts++; continue; }
            learned++;
            expectation += skill.Tier + 1;
            morale += (int)aptitudes.GetValueOrDefault(skill.SkillGroup);
            missing.UnionWith(skill.PriorSkills.Except(mastered));
        }
        return new(learned, gifts, Math.Max(0, morale), expectation, [.. missing.Order()],
            [.. granted.Except(mastered).Order()], [.. mastered.Union(granted).Except(skills.Select(s => s.Id)).Order()]);
    }

    // Earlier callers used "mastered" to mean a free grant.
    public static void SetSkillMastered(GameObjectRecord dupe, string skillId, bool mastered) =>
        SetSkillState(dupe, skillId, mastered ? SkillAcquisition.Granted : SkillAcquisition.Unlearned);

    public static void SetSkillState(GameObjectRecord dupe, string skillId, SkillAcquisition state)
    {
        ArgumentException.ThrowIfNullOrEmpty(skillId);
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        var resume = SaveContext.FindComponent(dupe, "MinionResume");
        if (resume?.Find("MasteryBySkillID") is not KMap map || resume.Find("GrantedSkillIDs") is not KSequence grants)
            throw new SaveFormatException("MinionResume lacks the skill mastery dictionary or grant list.");

        bool Matches(KPair pair) => pair.Key is KText key && key.Value == skillId;
        var existing = map.Entries.FirstOrDefault(Matches);
        if (state == SkillAcquisition.Unlearned) map.Entries.RemoveAll(Matches);
        else if (existing == null)
            map.Entries.Add(new KPair { Key = new KText { Value = skillId }, Value = new KBool { Value = true } });
        else if (existing.Value is KBool flag)
        {
            flag.Value = true;
            map.Entries.RemoveAll(p => p != existing && Matches(p));
        }
        else throw new SaveFormatException("Expected Boolean mastery for " + skillId);

        bool retained = false;
        grants.Items.RemoveAll(item =>
        {
            if (item is not KText key || key.Value != skillId) return false;
            if (state != SkillAcquisition.Granted || retained) return true;
            retained = true;
            return false;
        });
        if (!retained && state == SkillAcquisition.Granted) grants.Items.Add(new KText { Value = skillId });
    }

    public static int MasterAllValidSkills(ColonySave save, GameObjectRecord dupe, GameCatalog catalog,
        SkillAcquisition acquisition = SkillAcquisition.Granted)
    {
        if (acquisition is not (SkillAcquisition.Granted or SkillAcquisition.Learned))
            throw new ArgumentOutOfRangeException(nameof(acquisition));
        var skills = catalog.GetSkillsFor(SaveContext.GetDuplicantModel(save, dupe), SaveContext.GetActiveDlcIds(save));
        if (skills.Count == 0 || catalog.SkillInfos.Count == 0)
            throw new InvalidOperationException("No compatible skills found. Check the installed game catalog.");
        foreach (var skill in skills) SetSkillState(dupe, skill.Id, acquisition);
        return skills.Count;
    }
}
