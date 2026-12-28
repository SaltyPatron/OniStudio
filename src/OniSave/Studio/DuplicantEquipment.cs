using OniSave.Format;
using OniSave.Host;
using OniSave.Save;

namespace OniSave.Studio;

public sealed record GearItem(string Id, string Slot, GameObjectRecord Record, int OwnerId, bool Worn, bool Carried)
{
    public string State => Worn ? "Worn" : Carried ? "Carried" : OwnerId > 0 ? "Assigned" : "Loose";
    public int InstanceId => SaveContext.GetInstanceId(Record);
}

public static class DuplicantEquipment
{
    private static int Reference(GameObjectRecord d, string component, string field) =>
        (SaveContext.FindComponent(d, component)?.Find(field) as KObj)?.Find("id") is KNumber id ? (int)id.Signed : -1;

    public static int ProxyId(GameObjectRecord dupe) => Reference(dupe, "MinionIdentity", "assignableProxy");
    private static int OwnerId(GameObjectRecord item) => Reference(item, "Equippable", "assignee_identityRef");

    internal static KObj NewComponent(ColonySave save)
    {
        var game = GameAssemblies.Load();
        var reference = game.Require("Ref`1").MakeGenericType(game.Require("KMonoBehaviour"));
        InstalledTemplates.Ensure(save.Templates, "Equippable", reference.FullName!);
        var component = InstalledTemplates.Create(save.Templates, "Equippable");
        SetOwner(component, -1, null);
        if (component.Find("unequippable") is KBool canRemove) canRemove.Value = true;
        if (component.Find("canBeAssigned") is KBool canAssign) canAssign.Value = true;
        return component;
    }

    private static void SetOwner(KObj equipment, int owner, string? slot)
    {
        if (equipment.Find("isEquipped") is not KBool equipped ||
            equipment.Find("assignee_identityRef") is not KObj reference || reference.Find("id") is not KNumber id ||
            equipment.Find("assignee_slotInstanceID") is not KText slotId ||
            equipment.Find("assignee_groupID") is not KText group)
            throw new SaveFormatException("Unrecognized Equippable assignment schema.");
        id.Bits = unchecked((uint)owner);
        slotId.Value = slot;
        equipped.Value = slot != null;
        group.Value = "";
    }

    public static IEnumerable<GearItem> Read(ColonySave save, GameObjectRecord dupe, GameCatalog catalog)
    {
        int proxy = ProxyId(dupe);
        int identity = SaveContext.GetInstanceId(dupe);
        foreach (var group in save.Body.Groups)
        {
            if (catalog.Prefab(group.Name).Equipment is not { } spec) continue;
            foreach (var obj in group.Objects)
            {
                if (SaveContext.FindComponent(obj, "Equippable")?.Find("isEquipped") is not KBool worn) continue;
                int owner = OwnerId(obj);
                if (owner > 0 && owner != proxy && owner != identity) continue;
                if (owner <= 0 && worn.Value) continue;
                yield return new(group.Name, spec.Slot, obj, owner, worn.Value, false);
            }
        }
        foreach (var item in InventoryService.GetPocketItems(save, dupe))
        {
            if (catalog.Prefab(item.Tag).Equipment is not { } spec ||
                SaveContext.FindComponent(item.Object, "Equippable")?.Find("isEquipped") is not KBool worn) continue;
            yield return new(item.Tag, spec.Slot, item.Object, OwnerId(item.Object), worn.Value, true);
        }
    }

    // Storage owns the entire serialized object when carried. Equippable.OnSpawn
    // restores worn items from world records through the minion's assignment proxy.
    public static void Move(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, GearItem item, bool wear)
    {
        var all = Read(save, dupe, catalog).ToList();
        if (!all.Contains(item)) throw new InvalidOperationException("This equipment has moved. Select it again.");
        int proxy = ProxyId(dupe), identity = SaveContext.GetInstanceId(dupe);
        if (item.InstanceId <= 0 || (item.OwnerId > 0 && item.OwnerId != proxy && item.OwnerId != identity))
            throw new InvalidOperationException("Equipment is missing an ID or belongs to another duplicant.");
        var eq = SaveContext.FindComponent(item.Record, "Equippable")!;
        if (eq.Find("assignee_groupID") is KText { Value.Length: > 0 })
            throw new InvalidOperationException("Release the group assignment first.");
        var pockets = InventoryService.BoundItems(save, dupe) ?? throw new SaveFormatException("Cannot read this duplicant’s storage.");
        var group = save.Body.Groups.FirstOrDefault(g => g.Name == item.Id);
        if (wear)
        {
            if (item.Worn) throw new InvalidOperationException("This item is already equipped.");
            if (all.Any(a => a.Record != item.Record && a.Slot == item.Slot && (a.Worn || a.OwnerId > 0)))
                throw new InvalidOperationException($"The {item.Slot} slot is occupied. Move its current item to pockets first.");
            var proxyObj = save.Body.Groups.Where(g => g.Name == "MinionAssignablesProxy").SelectMany(g => g.Objects)
                .SingleOrDefault(o => SaveContext.GetInstanceId(o) == proxy);
            if (proxy <= 0 || proxyObj == null || SaveContext.FindComponent(proxyObj, "Equipment") == null ||
                SaveContext.FindComponent(proxyObj, "MinionAssignablesProxy")?.Find("target_instance_id") is not KNumber target ||
                target.Signed != identity)
                throw new InvalidOperationException("Cannot verify the duplicant’s equipment proxy.");
            SetOwner(eq, proxy, item.Slot);
            if (item.Carried)
            {
                pockets.RemoveAll(s => s.Object == item.Record);
                if (group == null) save.Body.Groups.Add(group = new PrefabGroup { Name = item.Id });
                group.Objects.Add(item.Record);
            }
        }
        else
        {
            if (item.Carried || group == null) throw new InvalidOperationException("This item is already in storage.");
            SetOwner(eq, -1, null);
            if (SaveContext.FindComponent(item.Record, "Durability")?.Find("isEquipped") is KBool active)
                active.Value = false;
            if (item.Worn && SaveContext.FindComponent(dupe, "WearableAccessorizer")?.Find("wearables") is KMap layers)
            {
                // RemoveEquipment clears active builds. The customOutfitItems choices survive.
                var type = GameAssemblies.Load().Require("WearableAccessorizer+WearableType");
                layers.Entries.RemoveAll(pair => pair.Key is KEnum key &&
                    (Enum.GetName(type, key.Value) is string name && (name == item.Slot || item.Slot == "Suit" && name == "CustomSuit")));
            }
            group.Objects.Remove(item.Record);
            if (group.Objects.Count == 0) save.Body.Groups.Remove(group);
            pockets.Add(new StoredItem { Tag = item.Id, Object = item.Record });
        }
        item.Record.X = wear ? 0 : dupe.X;
        item.Record.Y = wear ? 0 : dupe.Y;
    }

    internal static void Release(ColonySave save, GameObjectRecord dupe)
    {
        int proxy = ProxyId(dupe), identity = SaveContext.GetInstanceId(dupe);
        foreach (var obj in save.Body.Groups.SelectMany(g => g.Objects))
        {
            int owner = OwnerId(obj);
            if (owner <= 0 || owner != proxy && owner != identity) continue;
            var equipment = SaveContext.FindComponent(obj, "Equippable")!;
            if (equipment.Find("isEquipped") is KBool { Value: true })
            {
                obj.X = dupe.X;
                obj.Y = dupe.Y;
            }
            SetOwner(equipment, -1, null);
            if (SaveContext.FindComponent(obj, "Durability")?.Find("isEquipped") is KBool active) active.Value = false;
        }
    }
}
