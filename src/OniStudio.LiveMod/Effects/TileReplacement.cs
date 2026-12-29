using System;
using System.Collections.Generic;
using UnityEngine;

namespace OniStudio.Live;

internal static class TileReplacement
{
    internal static GameObject Order(GameObject preview, BuildingDef def, int cell, List<Tag> materials, int id)
    {
        if (def.ReplacementLayer == ObjectLayer.NumLayers)
            throw new ArgumentException("This prefab has no replacement layer.");
        var target = def.GetReplacementCandidate(cell);
        if (target == null || target.GetComponent<KPrefabID>()?.InstanceID != id)
            throw new InvalidOperationException("Replacement target changed. Read tooltips_at again.");
        var current = target.GetComponent<BuildingComplete>();
        if (current == null || !current.Def.Replaceable || !def.CanReplace(target))
            throw new InvalidOperationException("ONI cannot replace this building with the requested prefab.");
        if (target.GetComponent<Deconstructable>()?.IsMarkedForDeconstruction() == true)
            throw new InvalidOperationException("Target is already marked for deconstruction.");
        foreach (var offset in def.PlacementOffsets)
        {
            int part = Grid.OffsetCell(cell, offset);
            if (def.IsReplacementLayerOccupied(part))
                throw new InvalidOperationException("A replacement is already planned.");
            if (def.GetReplacementCandidate(part) != target)
                throw new InvalidOperationException("The replacement must cover one target.");
        }
        var material = current.GetComponent<PrimaryElement>().Element;
        var tag = material.id == SimHashes.StableSnow ? SimHashes.Snow.CreateTag() : material.tag;
        if (current.Def == def && materials[0] == tag)
            throw new InvalidOperationException("The target already uses this prefab and material.");
        if (!def.IsValidPlaceLocation(preview, cell, Orientation.Neutral, true, out string why))
            throw new InvalidOperationException("Invalid replacement site. " + why);
        // BuildTool registers the new errand separately. The old tile supports
        // its neighbors until a duplicant finishes the replacement.
        var order = def.TryReplaceTile(preview, Grid.CellToPosCBC(cell, def.SceneLayer), Orientation.Neutral, materials);
        if (order == null) throw new InvalidOperationException("Game rejected the replacement.");
        Grid.Objects[cell, (int)def.ReplacementLayer] = order;
        return order;
    }
}
