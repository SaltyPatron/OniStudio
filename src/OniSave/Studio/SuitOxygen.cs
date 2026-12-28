using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public sealed record SuitOxygen(float CapacityKg, float StoredKg, float PendingKg)
{
    public float TotalKg => StoredKg + PendingKg;

    public static SuitOxygen Read(ColonySave save, GearItem gear, GameCatalog catalog, ElementCatalog elements)
    {
        if (catalog.Prefab(gear.Id).Equipment?.OxygenCapacityKg is not float capacity)
            throw new InvalidOperationException("No verified oxygen tank for this equipment.");
        float pending = 0, stored = 0;
        var record = gear.Record;
        if (record.Components.Any(c => c.TypeName == "SuitTank"))
        {
            var tank = SaveContext.FindComponent(record, "SuitTank");
            if (tank?.Find("element") is not KText { Value: "Oxygen" } || tank.Find("amount") is not KReal amount ||
                !float.IsFinite((float)amount.Value) || amount.Value < 0)
                throw new SaveFormatException("Cannot read the oxygen tank.");
            pending = (float)amount.Value;
        }
        if (record.Components.Any(c => c.TypeName == "Storage"))
        {
            var items = InventoryService.BoundItems(save, record)
                ?? throw new SaveFormatException("Cannot read suit storage.");
            foreach (var item in items)
            {
                var primary = SaveContext.FindComponent(item.Object, "PrimaryElement");
                if (primary?.Find("ElementID") is not KEnum hash || !elements.TryGet(hash.Value, out var element) ||
                    primary.Find("Units") is not KReal units || !float.IsFinite((float)units.Value) || units.Value < 0)
                    throw new SaveFormatException("Unknown item in suit storage.");
                if (element.Category == "Breathable") stored += (float)units.Value;
            }
        }
        return new(capacity, stored, pending);
    }

    // ONI converts amount into a gas chunk on spawn. Keep existing gas objects,
    // temperatures, germs, waste and fuel intact. Never count a pending fill twice.
    public static float Fill(ColonySave save, GearItem gear, GameCatalog catalog, ElementCatalog elements)
    {
        var level = Read(save, gear, catalog, elements);
        if (level.TotalKg >= level.CapacityKg) return 0;
        var tank = SaveContext.FindComponent(gear.Record, "SuitTank");
        bool create = tank == null;
        if (create)
        {
            InstalledTemplates.Ensure(save.Templates, "SuitTank");
            tank = InstalledTemplates.Create(save.Templates, "SuitTank");
        }
        if (tank?.Find("element") is not KText element || tank.Find("amount") is not KReal amount)
            throw new SaveFormatException("Unrecognized SuitTank schema.");
        element.Value = "Oxygen";
        amount.Value = level.CapacityKg - level.StoredKg;
        if (create) gear.Record.Components.Add(new ComponentRecord { TypeName = tank.TypeName, Body = tank });
        return (float)amount.Value - level.PendingKg;
    }
}
