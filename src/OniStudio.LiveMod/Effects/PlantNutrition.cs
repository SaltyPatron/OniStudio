using System;
using System.Linq;
using Klei.AI;
using UnityEngine;

namespace OniStudio.Live;

internal static class PlantNutrition
{
    // These are the configured alternatives for each monitor, not a debit
    // against the colony. A wild or stalled plant may absorb nothing.
    private static object Inputs(PlantElementAbsorber.ConsumeInfo[] inputs, GameObject source, float? multiplier)
    {
        var storage = source == null ? null : source.GetComponent<Storage>();
        return inputs?.Select(i => new
        {
            tag = i.tag.Name, baseKgPerSecond = i.massConsumptionRate,
            modifiedKgPerSecond = i.massConsumptionRate * multiplier,
            storedKg = storage?.GetMassAvailable(i.tag)
        }).ToArray();
    }

    private static float? Finite(float? value) =>
        value.HasValue && !float.IsNaN(value.Value) && !float.IsInfinity(value.Value) ? value : null;

    internal static object Read(int id)
    {
        var plant = ColonyChoices.VisiblePlants().SingleOrDefault(p => p.GetComponent<KPrefabID>().InstanceID == id)
            ?? throw new ArgumentException("No visible harvestable plant with this ID on the active asteroid.");
        var go = plant.gameObject;
        int cell = Grid.PosToCell(plant);
        Grid.CellToXY(cell, out int x, out int y);
        var growing = go.GetComponent<Growing>();
        var harvest = go.GetComponent<Harvestable>();
        var crop = go.GetComponent<Crop>()?.cropVal;
        var fertilizer = go.GetSMI<FertilizationMonitor.Instance>();
        var irrigation = go.GetSMI<IrrigationMonitor.Instance>();
        var scale = go.GetAttributes()?.Get(Db.Get().PlantAttributes.FertilizerUsageMod)?.GetTotalValue();
        var selectable = go.GetComponent<KSelectable>();
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), world = ClusterManager.Instance.activeWorldId,
            id, x, y, prefab = plant.PrefabID().Name, plant.InPlanterBox, plant.HarvestWhenReady, plant.MarkedForHarvest,
            wild = growing?.IsWildPlanted(), growing = growing?.IsGrowing(), ready = harvest?.CanBeHarvested,
            growthFraction = Finite(growing?.PercentGrown()),
            harvestSeconds = harvest?.CanBeHarvested == true ? 0f :
                growing?.IsGrowing() == true ? Finite(growing.TimeUntilNextHarvest()) : null,
            baseGrowthSeconds = crop?.cropDuration,
            products = crop?.products?.Select(p => new
            {
                id = p.cropId, p.quantity,
                kcalPerUnit = EdiblesManager.TryGetFoodInfo(p.cropId, out var food) ? food.CaloriesPerUnit / 1000 : (float?)null
            }).ToArray(),
            kelvin = Grid.Temperature[cell], element = Grid.Element[cell].id.ToString(),
            kg = Grid.Mass[cell], lux = Grid.LightIntensity[cell],
            fertilizer = Inputs(fertilizer?.def.consumedElements, fertilizer?.sm.fertilizerStorage.Get(fertilizer), scale),
            irrigation = Inputs(irrigation?.def.consumedElements, irrigation?.sm.resourceStorage.Get(irrigation), scale),
            status = selectable == null ? null : Tooltips.Inspect(selectable)
        };
    }
}
