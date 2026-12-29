using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

/// <summary>Item identity is the outer save tag. PrimaryElement describes its material.</summary>
public sealed record ColonyItem(string Id, GameObjectRecord Record, string Location, string Owner,
    float X, float Y, StoredItem? Stored)
{
    public sealed record Amount(float Units, float? KgPerUnit, float? KcalPerUnit, float? ReloadKg)
    {
        public double? Kg => (double)Units * KgPerUnit;
        public double? Kcal => (double)Units * KcalPerUnit;
    }

    public Amount? Measure(GameCatalog catalog, ElementCatalog elements)
    {
        if (SaveContext.FindComponent(Record, "PrimaryElement")?.Find("Units") is not KReal value) return null;
        var info = catalog.Prefab(Id);
        float? kg = elements.TryGet(Id, out _) ? 1 : info.Units?.KgPerUnit;
        return new((float)value.Value, kg, info.Food?.Kcal, info.Bank?.MassOnLoadKg);
    }

    public static IEnumerable<ColonyItem> Read(ColonySave save, GameCatalog catalog)
    {
        var elements = ElementCatalog.Load();
        var owners = new Dictionary<int, string>();
        foreach (var d in DuplicantService.GetDuplicants(save))
        {
            var name = DuplicantService.GetName(d);
            int id = SaveContext.GetInstanceId(d), proxy = DuplicantEquipment.ProxyId(d);
            if (id > 0) owners[id] = name;
            if (proxy > 0) owners[proxy] = name;
        }
        foreach (var group in save.Body.Groups)
        {
            var prefab = catalog.Prefab(group.Name);
            bool material = elements.TryGet(group.Name, out _);
            bool loose = group.Name is not (SaveContext.OrganicModel or SaveContext.BionicModel) && (prefab.Id != null || material) && !prefab.InGroup("Plant") && !prefab.InGroup("Critter");
            // A freshly created record can lack Pickupable until ONI spawns the prefab.
            bool knownItem = material || prefab.Units != null || prefab.Food != null || prefab.Medical != null || prefab.InGroup("Ingredients");
            foreach (var obj in group.Objects)
            {
                if (SaveContext.FindComponent(obj, "Equippable") is KObj eq)
                {
                    int id = (eq.Find("assignee_identityRef") as KObj)?.Find("id") is KNumber ownerId ? (int)ownerId.Signed : -1;
                    string state = eq.Find("isEquipped") is KBool { Value: true } ? "Worn" : id > 0 ? "Assigned" : "Loose";
                    yield return new(group.Name, obj, state, owners.GetValueOrDefault(id, id > 0 ? $"#{id}" : ""), obj.X, obj.Y, null);
                }
                else if (loose && (SaveContext.FindComponent(obj, "Pickupable") != null ||
                    knownItem && SaveContext.FindComponent(obj, "PrimaryElement") != null && SaveContext.FindComponent(obj, "BuildingComplete") == null))
                    yield return new(group.Name, obj, "Loose", "", obj.X, obj.Y, null);

                foreach (var c in obj.Components)
                {
                    if (c.TypeName != "Storage" || c.Body is not KObj storage || !save.TryBindStorage(storage, out var items) || items.Count == 0)
                        continue;
                    bool pocket = group.Name is SaveContext.OrganicModel or SaveContext.BionicModel;
                    string owner = pocket ? DuplicantService.GetName(obj) : catalog.LabelOf(group.Name);
                    foreach (var item in items)
                        yield return new(item.Tag, item.Object, pocket ? "Pockets" : "Stored", owner, obj.X, obj.Y, item);
                }
            }
        }
    }

    // A food swap deliberately keeps the stack's ID, units, temperature, germs and component data.
    // Components initialized at runtime depend on the destination prefab and game version.
    public void Retag(ColonySave save, GameCatalog catalog, string target)
    {
        var source = catalog.Prefab(Id);
        var next = catalog.Prefab(target);
        if (source.Food == null || next.Food == null ||
            !GameCatalog.IsDlcAllowed(next.Food.RequiredDlc, next.Food.ForbiddenDlc, SaveContext.GetActiveDlcIds(save)) ||
            !ElementCatalog.Load().TryGet("Creature", out var material) ||
            InventoryService.ReadPrimaryElement(Record).ElementHash != material.Hash)
            throw new InvalidOperationException("Select two food definitions compatible with this colony and a stack made of Creature.");
        if (Stored != null)
        {
            if (Stored.Tag != Id || Stored.Object != Record) throw new InvalidOperationException("The stored item changed.");
            Stored.Tag = target;
            return;
        }
        var from = save.Body.Groups.Single(g => g.Name == Id && g.Objects.Contains(Record));
        if (Id == target) return;
        var to = save.Body.Groups.FirstOrDefault(g => g.Name == target);
        if (to == null) save.Body.Groups.Add(to = new PrefabGroup { Name = target });
        from.Objects.Remove(Record);
        to.Objects.Add(Record);
        if (from.Objects.Count == 0) save.Body.Groups.Remove(from);
    }
}
