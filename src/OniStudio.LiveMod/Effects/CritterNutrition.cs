using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal static class CritterNutrition
{
    private static IEnumerable<CreatureBrain> Visible() => Components.Brains.Items.OfType<CreatureBrain>()
        .Where(b => b != null && Actions.Visible(Grid.PosToCell(b)) && !b.HasTag(GameTags.Dead));

    internal static CreatureBrain Find(int id) =>
        Visible().SingleOrDefault(b => b.GetComponent<KPrefabID>().InstanceID == id)
        ?? throw new ArgumentException("No visible creature with this ID on the active asteroid.");

    private static object Identify(CreatureBrain brain)
    {
        var prefab = brain.GetComponent<KPrefabID>();
        int cell = Grid.PosToCell(brain);
        Grid.CellToXY(cell, out int x, out int y);
        var nutrition = brain.gameObject.GetSMI<CreatureCalorieMonitor.Instance>();
        var calories = nutrition?.calories;
        var job = brain.GetComponent<ChoreDriver>()?.GetCurrentChore();
        var flop = brain.gameObject.GetSMI<FlopMonitor.Instance>();
        var amounts = Db.Get().Amounts;
        return new
        {
            id = prefab.InstanceID, prefab = prefab.PrefabTag.Name, species = brain.species.Name, x, y,
            element = Grid.Element[cell].id.ToString(), kg = Grid.Mass[cell], kelvin = Grid.Temperature[cell],
            substantialLiquid = Grid.IsSubstantialLiquid(cell), shouldFlop = flop?.ShouldBeginFlopping(),
            chore = job?.choreType?.Id, flopping = job is Chore<FlopStates.Instance>,
            kcal = calories?.value / 1000, maxKcal = calories?.GetMax() / 1000,
            hungry = nutrition?.IsHungry(), hungryRatio = nutrition?.HungryRatio,
            kcalDeltaPerSecond = calories?.GetDelta() / 1000,
            wildness = amounts.Wildness.Lookup(brain)?.value, fertility = amounts.Fertility.Lookup(brain)?.value,
            tracking = FeedingObserver.IsTracking(brain)
        };
    }

    internal static object List() => new
    {
        seconds = GameClock.Instance.GetTimeAsDouble(), world = ClusterManager.Instance.activeWorldId,
        critters = Visible().OrderBy(b => b.GetComponent<KPrefabID>().InstanceID).Select(Identify).ToArray()
    };

    private static object Egg(FertilityMonitor.BreedingChance chance)
    {
        var conditions = new List<Klei.AI.FertilityModifier>();
        Db.Get().FertilityModifiers.CollectForTag(chance.egg, conditions);
        return new
        {
            egg = chance.egg.Name, chance.weight,
            modifiers = conditions.Select(m => new { id = m.Id, name = m.Name, tooltip = m.GetTooltip() }).ToArray()
        };
    }

    internal static object Read(int id)
    {
        var brain = Find(id);
        var monitor = brain.gameObject.GetSMI<CreatureCalorieMonitor.Instance>();
        var stomach = monitor?.stomach;
        var fertility = brain.gameObject.GetSMI<FertilityMonitor.Instance>();
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), world = ClusterManager.Instance.activeWorldId,
            critter = Identify(brain),
            diet = stomach?.diet?.infos?.Select(info => new
            {
                foods = info.consumedTags.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray(),
                type = info.foodType.ToString(), kcalPerKg = info.caloriesPerKg / 1000,
                output = info.producedElement == Tag.Invalid ? null : info.producedElement.Name,
                info.producedConversionRate, info.produceSolidTile, info.diseasePerKgProduced
            }).ToArray(),
            // ONI retains a per-tag balance, then subtracts excreted material.
            stomach = stomach?.GetCalorieEntries().Select(e => new { food = e.tag.Name, kcal = e.calories / 1000 }).ToArray(),
            observed = FeedingObserver.Read(brain),
            eggs = fertility?.breedingChances?.Select(Egg).ToArray()
        };
    }
}
