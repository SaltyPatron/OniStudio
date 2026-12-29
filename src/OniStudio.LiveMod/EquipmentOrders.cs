using System;
using System.Linq;
using Klei.AI;
using UnityEngine;

namespace OniStudio.Live;

// An accepted assignment is an order. Report equipped only after ONI's own workable
// completes and the proxy slot, item's flag and owner agree on a later read.
internal static class EquipmentOrders
{
    private static int Id(Component c) => c.GetComponent<KPrefabID>().InstanceID;
    internal static MinionIdentity Find(int id) =>
        Components.LiveMinionIdentities.Items.SingleOrDefault(d => Id(d) == id && d.GetMyWorldId() == ClusterManager.Instance.activeWorldId)
        ?? throw new ArgumentException("No living duplicant with this ID on the active world.");

    private static bool Visible(Equippable item)
    {
        int cell = Grid.PosToCell(item.gameObject);
        return Grid.IsValidCellInWorld(cell, ClusterManager.Instance.activeWorldId) && Grid.IsVisible(cell);
    }

    private static bool Loose(Equippable item) => !item.isEquipped && !item.IsAssigned() && !item.HasTag(GameTags.Stored) &&
        item.GetComponent<Pickupable>() != null && item.CanBeAssigned;

    private static Equipment Slots(MinionAssignablesProxy owner) =>
        owner.GetSoleOwner().GetComponent<Equipment>() ?? throw new InvalidOperationException("Missing equipment proxy.");

    internal static object Inspect(int dupe, string prefab)
    {
        var d = Find(dupe);
        var owner = d.assignableProxy.Get();
        var gear = Slots(owner);
        var matching = Components.AssignableItems.Items.OfType<Equippable>()
            .Where(q => q.GetComponent<KPrefabID>().PrefabTag.Name == prefab && (ReferenceEquals(q.assignee, owner) || Visible(q)))
            .OrderBy(Id).ToArray();
        var prototype = Assets.GetPrefab(new Tag(prefab))?.GetComponent<Equippable>();
        var reference = matching.FirstOrDefault() ?? prototype;
        if (reference == null || reference.slot == null) throw new ArgumentException("No equipment slot for this prefab.");
        var slot = gear.GetSlot(reference.slot);
        if (slot == null) throw new InvalidOperationException("This duplicant lacks the requested slot.");
        var occupant = slot.assignable as Equippable;
        var attributes = d.gameObject.GetAttributes();
        var tank = occupant == null ? null : occupant.GetComponent<SuitTank>();
        return new
        {
            dupe, name = d.GetProperName(), proxy = Id(owner), prefab, slot = slot.ID, frame = GameClock.Instance.GetFrame(),
            x = Mathf.FloorToInt(d.transform.position.x), y = Mathf.FloorToInt(d.transform.position.y),
            item = occupant == null ? (int?)null : Id(occupant),
            assigned = occupant != null && ReferenceEquals(occupant.assignee, owner),
            worn = occupant != null && ReferenceEquals(occupant.assignee, owner) && occupant.isEquipped && gear.IsEquipped(occupant),
            oxygenKg = tank?.GetTankAmount(), capacityKg = tank?.capacity,
            durability = occupant == null ? null : occupant.GetComponent<Durability>()?.GetDurability(),
            scaldingK = attributes.GetValue("ScaldingThreshold"), scoldingK = attributes.GetValue("ScoldingThreshold"),
            digging = attributes.GetValue("Digging"),
            available = matching.Where(q => Loose(q) && q.CanAssignTo(owner)).Select(q => new
            {
                id = Id(q), oxygenKg = q.GetComponent<SuitTank>()?.GetTankAmount(), capacityKg = q.GetComponent<SuitTank>()?.capacity,
                durability = q.GetComponent<Durability>()?.GetDurability(), x = Mathf.FloorToInt(q.transform.position.x), y = Mathf.FloorToInt(q.transform.position.y)
            }).ToArray()
        };
    }

    internal static object Assign(int dupe, int item)
    {
        var d = Find(dupe);
        var owner = d.assignableProxy.Get();
        var candidate = Components.AssignableItems.Items.OfType<Equippable>().SingleOrDefault(q => Id(q) == item);
        if (candidate == null || !Visible(candidate) || candidate.GetMyWorldId() != d.GetMyWorldId() ||
            !Loose(candidate) || !candidate.CanAssignTo(owner))
            throw new InvalidOperationException("Need a visible, loose and assignable item on the same world.");
        var slot = Slots(owner).GetSlot(candidate.slot);
        if (slot == null || slot.assignable != null) throw new InvalidOperationException("Missing or occupied equipment slot.");
        candidate.Assign(owner);
        if (!ReferenceEquals(candidate.assignee, owner) || slot.assignable != candidate)
            throw new InvalidOperationException("The game did not confirm this assignment.");
        return new { dupe, item, slot = slot.ID, assigned = true, worn = candidate.isEquipped, frame = GameClock.Instance.GetFrame() };
    }
}
