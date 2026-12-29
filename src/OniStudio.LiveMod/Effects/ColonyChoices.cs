using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal static class ColonyChoices
{
    internal static IEnumerable<HarvestDesignatable> VisiblePlants() =>
        Components.HarvestDesignatables.Items.Where(p => p != null && Actions.Visible(Grid.PosToCell(p)));

    internal static object Plants(string name, JObject args)
    {
        var plants = VisiblePlants();
        if (name == "harvest")
        {
            ScreenState.RequireClear();
            int id = Actions.Int(args, "id", 1, int.MaxValue);
            var p = plants.SingleOrDefault(h => h.GetComponent<KPrefabID>().InstanceID == id)
                ?? throw new ArgumentException("Choose a visible plant ID from crops.");
            bool enable = args.Value<bool?>("enabled") ?? throw new ArgumentException("Missing enabled flag.");
            if (!enable) p.GetComponent<Harvestable>()?.ForceCancelHarvest();
            p.SetHarvestWhenReady(enable);
            return new { id, p.HarvestWhenReady, p.MarkedForHarvest };
        }
        return plants.Select(p =>
        {
            int cell = Grid.PosToCell(p);
            Grid.CellToXY(cell, out int x, out int y);
            return new { id = p.GetComponent<KPrefabID>().InstanceID, x, y, prefab = p.PrefabID().Name,
                p.InPlanterBox, p.HarvestWhenReady, p.MarkedForHarvest,
                ready = p.GetComponent<Harvestable>()?.CanBeHarvested, growing = p.GetComponent<Growing>()?.IsGrowing(),
                chore = p.GetComponent<Harvestable>()?.HasChore(), kelvin = Grid.Temperature[cell] };
        }).ToArray();
    }

    private static ITelepadDeliverable Delivery(ITelepadDeliverableContainer entry) => entry switch
    {
        CharacterContainer c => c.Stats,
        CarePackageContainer p => p.carePackageInstanceData,
        _ => throw new InvalidOperationException("Unsupported pod choice.")
    };

    internal static object Pod(string name, JObject args)
    {
        var immigration = Immigration.Instance;
        var screen = ImmigrantScreen.instance;
        bool open = screen != null && screen.isActiveAndEnabled && screen.IsScreenActive();
        if (name == "open_pod")
        {
            ScreenState.RequireClear();
            int cell = Grid.XYToCell(Actions.Int(args, "x", 0, Grid.WidthInCells - 1), Actions.Int(args, "y", 0, Grid.HeightInCells - 1));
            var pod = Actions.Visible(cell) ? Grid.Objects[cell, (int)ObjectLayer.Building]?.GetComponent<Telepad>() : null;
            if (pod == null || !pod.GetComponent<Operational>().IsOperational || !immigration.ImmigrantsAvailable || open)
                throw new InvalidOperationException("No available printing offer at this location.");
            ImmigrantScreen.InitializeImmigrantScreen(pod);
            return new { opened = true };
        }
        var entries = open ? (List<ITelepadDeliverableContainer>)AccessTools.Field(typeof(CharacterSelectionController), "containers").GetValue(screen)
            : new List<ITelepadDeliverableContainer>();
        if (name == "choose_print")
        {
            if (!open || !immigration.ImmigrantsAvailable || ScreenState.TopModal() != screen)
                throw new InvalidOperationException("Open the current Printing Pod offer first.");
            int id = Actions.Int(args, "offer", int.MinValue, int.MaxValue);
            var entry = entries.SingleOrDefault(c => c.GetGameObject().GetInstanceID() == id)
                ?? throw new ArgumentException("This offer is no longer on screen.");
            if (entries.Any(c => c != entry && screen.IsSelected(Delivery(c))))
                throw new InvalidOperationException("A different offer is already selected.");
            if (!screen.IsSelected(Delivery(entry))) entry.SelectDeliverable();
            var button = (KButton)AccessTools.Field(typeof(CharacterSelectionController), "proceedButton").GetValue(screen);
            if (!button.isInteractable || !screen.IsSelected(Delivery(entry))) throw new InvalidOperationException("Offer cannot be printed.");
            AccessTools.Method(typeof(ImmigrantScreen), "OnProceed").Invoke(screen, null);
            return new { id, ended = !immigration.ImmigrantsAvailable };
        }
        return new { available = immigration.ImmigrantsAvailable, remaining = immigration.GetTimeRemaining(), open,
            offers = entries.Select(c => new { id = c.GetGameObject().GetInstanceID(), selected = screen.IsSelected(Delivery(c)),
                package = c is CarePackageContainer p ? new { p.Info.id, p.Info.quantity } : null,
                recruit = c is CharacterContainer d ? new { personality = d.Stats.personality.Id, d.Stats.Name,
                    traits = d.Stats.Traits.Select(t => t.Id).ToArray(), interests = d.Stats.skillAptitudes.Keys.Select(k => k.Id).ToArray() } : null
            }).ToArray() };
    }
}
