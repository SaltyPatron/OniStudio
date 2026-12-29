using System;
using System.Linq;
using System.Reflection;
using Klei.AI;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

internal static class MinionMechanics
{
    internal static object Boosters(MinionIdentity dupe)
    {
        var monitor = dupe.gameObject.GetSMI<BionicUpgradesMonitor.Instance>();
        if (monitor == null) throw new ArgumentException("This duplicant has no bionic upgrade monitor.");
        return new
        {
            model = dupe.model.Name, unlocked = monitor.UnlockedSlotCount, assigned = monitor.AssignedSlotCount,
            slots = monitor.upgradeComponentSlots.Select((slot, index) =>
            {
                var installed = slot.HasUpgradeInstalled ? slot.installedUpgradeComponent : null;
                var assigned = slot.assignedUpgradeComponent;
                return new
                {
                    index, locked = slot.IsLocked,
                    installed = slot.HasUpgradeInstalled ? slot.InstalledUpgradeID.Name : null,
                    assigned = assigned == null ? null : assigned.GetComponent<KPrefabID>()?.PrefabTag.Name,
                    watts = installed == null ? (float?)null : installed.CurrentWattage,
                    potentialWatts = installed == null ? (float?)null : installed.PotentialWattage
                };
            }).ToArray()
        };
    }

    internal static object AttributeSources(MinionIdentity dupe, string id)
    {
        var a = dupe.gameObject.GetAttributes().AttributeTable.SingleOrDefault(v => v.Id == id)
            ?? throw new ArgumentException("Attribute is absent on this duplicant.");
        var level = dupe.GetComponent<AttributeLevels>()?.GetAttributeLevel(id);
        return new
        {
            id, baseValue = a.GetBaseValue(), level = level?.GetLevel(), experience = level?.experience,
            effective = a.GetTotalValue(), displayed = a.GetTotalDisplayValue(),
            modifiers = Enumerable.Range(0, a.Modifiers.Count).Select(i =>
            {
                var m = a.Modifiers[i];
                return new { source = m.GetDescription(), m.Value, m.IsMultiplier, m.UIOnly };
            }).ToArray(),
            converters = Db.Get().AttributeConverters.resources.Select(c => c.Lookup(dupe))
                .Where(c => c != null && c.converter.attribute.Id == id)
                .Select(c => new { id = c.converter.Id, c.converter.multiplier, c.converter.baseValue, value = c.Evaluate() }).ToArray()
        };
    }

    internal static object Interest(MinionIdentity dupe, MinionResume resume, JObject args)
    {
        string id = args.Value<string>("group");
        var group = Db.Get().SkillGroups.resources.SingleOrDefault(g => g.Id == id)
            ?? throw new ArgumentException("Unknown skill group.");
        float amount = args.Value<float>("aptitude");
        if (float.IsNaN(amount) || float.IsInfinity(amount)) throw new ArgumentException("Specify a finite aptitude.");
        // SetAptitude updates only the dictionary. Recompute the skill modifier
        // through ONI itself, without reapplying perks or changing any mastery.
        var refresh = typeof(MinionResume).GetMethod("UpdateMorale", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("This build lacks the morale refresh method.");
        bool existed = resume.AptitudeBySkillGroup.TryGetValue(group.IdHash, out float before);
        try
        {
            if (amount == 0) resume.AptitudeBySkillGroup.Remove(group.IdHash);
            else resume.SetAptitude(group.IdHash, amount);
            refresh.Invoke(resume, null);
        }
        catch
        {
            if (existed) resume.SetAptitude(group.IdHash, before);
            else resume.AptitudeBySkillGroup.Remove(group.IdHash);
            refresh.Invoke(resume, null);
            throw;
        }
        return new { group = id, existed, before, aptitude = amount,
            morale = Db.Get().Attributes.QualityOfLife.Lookup(dupe)?.GetTotalValue(),
            expectation = Db.Get().Attributes.QualityOfLifeExpectation.Lookup(dupe)?.GetTotalValue() };
    }
}
