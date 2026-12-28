using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using Xunit;

namespace OniSave.Tests;

public sealed class ItemQuantityTests
{
    private static ColonySave Latest() => ColonySave.Load(ColonyFiles.Discover()[0].Path);

    [GameFact(save: true)]
    public void ObjectCountAndUnitsRoundTripIndependently()
    {
        var save = Latest();
        var catalog = GameCatalog.Load();
        var elements = ElementCatalog.Load();
        const string bank = "SelfChargingElectrobank";
        var info = catalog.Prefab(bank);
        var config = GameAssemblies.Load().Require(bank + "Config");
        float Constant(string field) => (float)config.GetField(field)!.GetRawConstantValue()!;
        Assert.Equal(Constant("MASS"), info.Units!.KgPerUnit);
        Assert.Equal(Constant("MASS"), info.Bank!.MassOnLoadKg);
        Assert.Equal(Constant("POWER_DURATION"), info.Bank.LifetimeSeconds);
        int start = (int)((KNumber)save.Body.Settings.Find("nextUniqueID")!).Signed;
        var dupe = DuplicantService.GetDuplicants(save).First();
        Assert.True(InventoryService.SpawnToWorld(save, elements, bank, 1, 300, 32, 38, count: 500));
        Assert.True(InventoryService.SpawnToPockets(save, elements, dupe, bank, 1000, 300, count: 3));
        Assert.True(InventoryService.SpawnToPockets(save, elements, dupe, "FieldRation", 100000, 300));
        var copy = ColonySave.Load(save.Write());
        var added = ColonyItem.Read(copy, catalog).Where(i => SaveContext.GetInstanceId(i.Record) >= start)
            .ToDictionary(i => SaveContext.GetInstanceId(i.Record));
        Assert.Equal(504, added.Count);
        foreach (int id in Enumerable.Range(start, 503))
        {
            var item = added[id];
            Assert.Equal(bank, item.Id);
            var amount = item.Measure(catalog, elements)!;
            Assert.Equal(id < start + 500 ? 1f : 1000f, amount.Units);
            Assert.Equal(amount.Units * Constant("MASS"), amount.Kg);
            var state = SaveContext.FindComponent(item.Record, bank)!;
            Assert.Equal(info.Bank.ChargeJ, ((KReal)state.Find("charge")!).Value);
            Assert.Equal(Constant("POWER_DURATION"), ((KReal)state.Find("lifetimeRemaining")!).Value);
        }
        var bars = added[start + 503].Measure(catalog, elements)!;
        Assert.Equal(100000d, bars.Kg);
        Assert.Equal(100000d * catalog.Prefab("FieldRation").Food!.Kcal, bars.Kcal);
        Assert.Null(bars.ReloadKg);
    }

    [GameFact(save: true)]
    public void FillingAndMovingARealSuitKeepsItsIdentityAndTank()
    {
        var save = Latest();
        var catalog = GameCatalog.Load();
        var elements = ElementCatalog.Load();
        var dupe = DuplicantService.GetDuplicants(save).First(d => !SaveContext.IsBionic(save, d));
        GearItem[] Items() => DuplicantEquipment.Read(save, dupe, catalog).ToArray();
        foreach (var existing in Items().Where(i => i.Slot == "Suit" && !i.Carried && (i.Worn || i.OwnerId > 0)))
            DuplicantEquipment.Move(save, dupe, catalog, existing, false);
        Assert.True(InventoryService.SpawnToPockets(save, elements, dupe, "Atmo_Suit", 1, 295, count: 2));
        var pair = Items().Where(i => i.Carried && i.Id == "Atmo_Suit").TakeLast(2).ToArray();
        float capacity = catalog.Prefab("Atmo_Suit").Equipment!.OxygenCapacityKg!.Value;
        Assert.True(capacity > 0);
        Assert.Equal(capacity, SuitOxygen.Fill(save, pair[0], catalog, elements));
        Assert.Equal(0, SuitOxygen.Fill(save, pair[0], catalog, elements));
        Assert.Equal(0, SuitOxygen.Read(save, pair[1], catalog, elements).TotalKg);
        DuplicantEquipment.Move(save, dupe, catalog, pair[0], true);
        Assert.Throws<InvalidOperationException>(() => DuplicantEquipment.Move(save, dupe, catalog, pair[1], true));
        int identity = SaveContext.GetInstanceId(dupe);
        void Reload()
        {
            save = ColonySave.Load(save.Write());
            dupe = DuplicantService.GetDuplicants(save).Single(d => SaveContext.GetInstanceId(d) == identity);
        }
        Reload();
        var worn = Items().Single(i => i.InstanceId == pair[0].InstanceId);
        Assert.True(worn.Worn);
        Assert.Equal(DuplicantEquipment.ProxyId(dupe), worn.OwnerId);
        Assert.Equal((0f, 0f), (worn.Record.X, worn.Record.Y));
        DuplicantEquipment.Move(save, dupe, catalog, worn, false);
        Reload();
        var carried = Items().Single(i => i.InstanceId == worn.InstanceId);
        Assert.True(carried.Carried);
        Assert.False(carried.Worn);
        Assert.Equal(capacity, SuitOxygen.Read(save, carried, catalog, elements).TotalKg);
    }
}
