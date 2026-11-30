using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

/// <summary>
/// Colony-wide operations: Sandbox mode, Printing Pod, DLC-aware Research unlock, Map reveal,
/// Building cooling/repair, Battery charging, Critter care, Asteroid terraforming, and Custom Game Settings.
/// </summary>
public static class WorldMaintenanceService
{
    public static bool GetSandboxEnabled(ColonySave save) =>
        (SaveContext.GetSaveGameComponent(save, "SaveGame")?.Find("sandboxEnabled") as KBool)?.Value ?? false;

    public static void SetSandboxEnabled(ColonySave save, bool enabled)
    {
        if (SaveContext.GetSaveGameComponent(save, "SaveGame")?.Find("sandboxEnabled") is KBool b)
        {
            b.Value = enabled;
        }

        try
        {
            save.SetHeaderField("sandboxEnabled", enabled ? "true" : "false");
        }
        catch
        {
        }
    }

    public static bool ReadyPrintingPod(ColonySave save)
    {
        KObj? imm = SaveContext.GetSaveGameComponent(save, "Immigration");
        if (imm == null) return false;
        if (imm.Find("timeBeforeSpawn") is KReal time) time.Value = 0f;
        if (imm.Find("bImmigrantAvailable") is KBool avail) avail.Value = true;
        return true;
    }

    public static int UnlockAllResearch(ColonySave save, GameCatalog catalog)
    {
        KObj? research = SaveContext.GetSaveGameComponent(save, "Research");
        if (research?.Find("saveData") is not KObj saveData || saveData.Find("techs") is not KSequence techs)
        {
            return 0;
        }

        bool isSpacedOut = SaveContext.GetActiveDlcIds(save).Contains("EXPANSION1_ID");
        int unlocked = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (KObj tech in techs.Items.OfType<KObj>())
        {
            if (tech.Find("techId") is KText id && id.Value != null) seen.Add(id.Value);
            if (tech.Find("complete") is KBool complete && !complete.Value)
            {
                complete.Value = true;
                unlocked++;
            }
        }

        foreach (string techId in catalog.Techs)
        {
            // Skip vanilla-only tech on Spaced Out saves and vice-versa
            if (isSpacedOut && techId == "DataScienceBaseGame") continue;
            if (!isSpacedOut && techId is "DataScience" or "NuclearResearch" or "NuclearStorage" or "NuclearPropulsion" or "NuclearRefinement" or "AdvancedNuclearResearch" or "RadiationProtection" or "CryoFuelPropulsion" or "HydrocarbonPropulsion" or "BetterHydroCarbonPropulsion" or "CrashPlan" or "Bioengineering" or "DurableLifeSupport")
            {
                continue;
            }

            if (seen.Add(techId))
            {
                var node = new KObj { TypeName = "TechInstance+SaveData" };
                node.Members.Add(new KMember { Name = "techId", Value = new KText { Value = techId } });
                node.Members.Add(new KMember { Name = "complete", Value = new KBool { Value = true } });
                node.Members.Add(new KMember { Name = "inventoryIDs", Value = new KSequence { Kind = SerializationKind.Array } });
                node.Members.Add(new KMember { Name = "inventoryValues", Value = new KPod { Collection = SerializationKind.Array, Element = SerializationKind.Single, Count = 0, Raw = [] } });
                node.Members.Add(new KMember { Name = "unlockedPOIIDs", Value = new KSequence { Kind = SerializationKind.Array } });
                techs.Items.Add(node);
                unlocked++;
            }
        }

        return unlocked;
    }

    public readonly record struct UndiscoveredSpawnRepairResult(
        int AsteroidsRepaired,
        int CellsReset,
        int PendingSpawnsRescued);

    /// <summary>
    /// Reveals cells ONLY on discovered asteroids (or a specific discovered asteroid).
    /// Never sets <c>GridVisible</c>/<c>GridSpawnable</c> on undiscovered asteroids, because doing so
    /// deadlocks ONI's <c>WorldGenSpawner</c> and prevents geysers, critters, plants, and POIs from
    /// spawning when the player later visits those planets via rocket or teleporter.
    /// </summary>
    public static int RevealMap(ColonySave save, byte visibility = 255, ColonyWorld? onlyWorld = null)
    {
        int width = ColonyWorlds.WorldWidth(save);
        if (width <= 0 || save.Body.Root.Find("streamed") is not KMap streamed) return 0;

        byte[]? visible = null;
        byte[]? spawnable = null;
        foreach (KPair pair in streamed.Entries)
        {
            if (pair.Key is KText key && pair.Value is KPod pod)
            {
                if (key.Value == "GridVisible") visible = pod.Raw;
                else if (key.Value == "GridSpawnable") spawnable = pod.Raw;
            }
        }

        if (visible == null) return 0;

        List<ColonyWorld> worlds = ColonyWorlds.Read(save);
        List<ColonyWorld> targets = onlyWorld != null
            ? (onlyWorld.Discovered ? [onlyWorld] : [])
            : worlds.Where(w => w.Discovered).ToList();

        if (worlds.Count == 0 && onlyWorld == null)
        {
            // Legacy/base-game save with no WorldContainer asteroids
            Array.Fill(visible, visibility);
            if (spawnable != null && visibility > 0) Array.Fill(spawnable, visibility);
            if (visibility > 0 && SaveContext.GetSaveGameComponent(save, "PreventFOWRevealTracker")?.Find("preventFOWRevealCells") is KPod legacyPrevent)
            {
                legacyPrevent.Count = 0;
                legacyPrevent.Raw = [];
            }

            return visible.Length;
        }

        int changed = 0;
        var revealedCells = new HashSet<int>();
        foreach (ColonyWorld world in targets)
        {
            int ox = ColonyWorlds.WorldOriginX(world);
            int oy = ColonyWorlds.WorldOriginY(world);
            for (int ly = 0; ly < world.Height; ly++)
            {
                int rowOffset = (oy + ly) * width;
                for (int lx = 0; lx < world.Width; lx++)
                {
                    int idx = ox + lx + rowOffset;
                    if ((uint)idx >= (uint)visible.Length) continue;
                    visible[idx] = visibility;
                    if (spawnable != null && visibility > 0 && (uint)idx < (uint)spawnable.Length)
                    {
                        spawnable[idx] = visibility;
                    }

                    if (visibility > 0) revealedCells.Add(idx);
                    changed++;
                }
            }
        }

        // Only strip PreventFOWRevealTracker entries belonging to the revealed discovered asteroids
        if (visibility > 0 && revealedCells.Count > 0 && SaveContext.GetSaveGameComponent(save, "PreventFOWRevealTracker")?.Find("preventFOWRevealCells") is KPod prevent && prevent.Count > 0 && prevent.Raw.Length >= prevent.Count * 4)
        {
            var kept = new List<int>(prevent.Count);
            for (int i = 0; i < prevent.Count; i++)
            {
                int cell = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(prevent.Raw.AsSpan(i * 4, 4));
                if (!revealedCells.Contains(cell)) kept.Add(cell);
            }

            if (kept.Count != prevent.Count)
            {
                var nextRaw = new byte[kept.Count * 4];
                for (int i = 0; i < kept.Count; i++)
                {
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(nextRaw.AsSpan(i * 4, 4), kept[i]);
                }

                prevent.Count = kept.Count;
                prevent.Raw = nextRaw;
            }
        }

        return changed;
    }

    /// <summary>
    /// Repairs saves whose undiscovered asteroids had <c>GridVisible</c>/<c>GridSpawnable</c> set to non-zero,
    /// resetting those cells back to 0 so ONI's <c>WorldGenSpawner</c> properly registers listeners and spawns
    /// all pending geysers, critters, plants, and POIs when the player visits via rocket or teleporter.
    /// </summary>
    public static UndiscoveredSpawnRepairResult RepairUndiscoveredPlanetSpawns(ColonySave save)
    {
        int width = ColonyWorlds.WorldWidth(save);
        if (width <= 0 || save.Body.Root.Find("streamed") is not KMap streamed)
        {
            return new UndiscoveredSpawnRepairResult(0, 0, 0);
        }

        byte[]? visible = null;
        byte[]? spawnable = null;
        foreach (KPair pair in streamed.Entries)
        {
            if (pair.Key is KText key && pair.Value is KPod pod)
            {
                if (key.Value == "GridVisible") visible = pod.Raw;
                else if (key.Value == "GridSpawnable") spawnable = pod.Raw;
            }
        }

        List<ColonyWorld> undiscovered = ColonyWorlds.Read(save).Where(w => !w.Discovered).ToList();
        if (undiscovered.Count == 0 || (visible == null && spawnable == null))
        {
            return new UndiscoveredSpawnRepairResult(0, 0, 0);
        }

        int asteroidsRepaired = 0;
        int cellsReset = 0;
        foreach (ColonyWorld world in undiscovered)
        {
            bool touched = false;
            int ox = ColonyWorlds.WorldOriginX(world);
            int oy = ColonyWorlds.WorldOriginY(world);
            for (int ly = 0; ly < world.Height; ly++)
            {
                int rowOffset = (oy + ly) * width;
                for (int lx = 0; lx < world.Width; lx++)
                {
                    int idx = ox + lx + rowOffset;
                    bool hadVis = visible != null && (uint)idx < (uint)visible.Length && visible[idx] > 0;
                    bool hadSpw = spawnable != null && (uint)idx < (uint)spawnable.Length && spawnable[idx] > 0;
                    if (hadVis || hadSpw)
                    {
                        if (visible != null && (uint)idx < (uint)visible.Length) visible[idx] = 0;
                        if (spawnable != null && (uint)idx < (uint)spawnable.Length) spawnable[idx] = 0;
                        cellsReset++;
                        touched = true;
                    }
                }
            }

            if (touched) asteroidsRepaired++;
        }

        int pendingRescued = 0;
        KObj? wgs = SaveContext.GetSaveGameComponent(save, "WorldGenSpawner");
        if (wgs?.Find("spawnInfos") is KSequence infos)
        {
            foreach (KObj item in infos.Items.OfType<KObj>())
            {
                if (item.Find("location_x") is not KNumber xNum || item.Find("location_y") is not KNumber yNum) continue;
                int lx = (int)xNum.Signed;
                int ly = (int)yNum.Signed;
                foreach (ColonyWorld w in undiscovered)
                {
                    int ox = ColonyWorlds.WorldOriginX(w);
                    int oy = ColonyWorlds.WorldOriginY(w);
                    if (lx >= ox && lx < ox + w.Width && ly >= oy && ly < oy + w.Height)
                    {
                        pendingRescued++;
                        break;
                    }
                }
            }
        }

        return new UndiscoveredSpawnRepairResult(asteroidsRepaired, cellsReset, pendingRescued);
    }

    public static void RevealCellsAround(ColonySave save, int worldX, int worldY, int radius = 4)
    {
        int width = ColonyWorlds.WorldWidth(save);
        if (width <= 0 || save.Body.Root.Find("streamed") is not KMap streamed) return;

        List<ColonyWorld> worlds = ColonyWorlds.Read(save);
        ColonyWorld? owner = worlds.FirstOrDefault(w =>
        {
            int ox = ColonyWorlds.WorldOriginX(w);
            int oy = ColonyWorlds.WorldOriginY(w);
            return worldX >= ox && worldX < ox + w.Width && worldY >= oy && worldY < oy + w.Height;
        });

        // Never poison GridSpawnable/GridVisible on an undiscovered asteroid!
        if (owner != null && !owner.Discovered) return;

        byte[]? visible = null;
        byte[]? spawnable = null;
        foreach (KPair pair in streamed.Entries)
        {
            if (pair.Key is KText key && pair.Value is KPod pod)
            {
                if (key.Value == "GridVisible") visible = pod.Raw;
                else if (key.Value == "GridSpawnable") spawnable = pod.Raw;
            }
        }

        int minX = owner != null ? ColonyWorlds.WorldOriginX(owner) : 0;
        int maxX = owner != null ? minX + owner.Width - 1 : width - 1;
        int minY = owner != null ? ColonyWorlds.WorldOriginY(owner) : 0;
        int maxY = owner != null ? minY + owner.Height - 1 : int.MaxValue;

        for (int dy = -radius; dy <= radius; dy++)
        {
            int y = worldY + dy;
            if (y < minY || y > maxY) continue;
            for (int dx = -radius; dx <= radius; dx++)
            {
                int x = worldX + dx;
                if (x < minX || x > maxX) continue;
                int idx = x + (y * width);
                if (visible != null && (uint)idx < (uint)visible.Length) visible[idx] = 255;
                if (spawnable != null && (uint)idx < (uint)spawnable.Length) spawnable[idx] = 255;
            }
        }
    }

    public static int SandboxFlattenWorld(SimGrid grid, ColonyWorld world, CellBrush interiorBrush, int borderThickness = 3)
    {
        int unobtainium = ElementNames.Sdbm("Unobtanium");
        int painted = 0;
        for (int y = 0; y < world.Height; y++)
        {
            for (int x = 0; x < world.Width; x++)
            {
                bool isBorder = x < borderThickness || y < borderThickness || x >= world.Width - borderThickness || y >= world.Height - borderThickness;
                if (isBorder)
                {
                    CellEdit.Apply(grid, world, x, y, new CellBrush(unobtainium, 293.15f, 20000f, 0f));
                }
                else
                {
                    int simIdx = grid.Index(world.SimX + x, world.SimY + y);
                    if (grid.Element(simIdx) == unobtainium) continue;
                    CellEdit.Apply(grid, world, x, y, interiorBrush);
                    painted++;
                }
            }
        }

        return painted;
    }

    public static int CoolAndRepairAllBuildings(ColonySave save, float targetTempKelvin = 293.15f)
    {
        int cooled = 0;
        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Name is SaveContext.OrganicModel or SaveContext.BionicModel or "SaveGame" or "Asteroid") continue;
            foreach (GameObjectRecord obj in group.Objects)
            {
                bool isBuilding = obj.Components.Any(c =>
                    c.TypeName is "BuildingComplete" or "BuildingHP" or "Deconstructable" or "Repairable"
                    || c.TypeName.Contains("Battery", StringComparison.Ordinal)
                    || c.TypeName.Contains("Generator", StringComparison.Ordinal)
                    || c.TypeName.Contains("Conduit", StringComparison.Ordinal)
                    || c.TypeName.Contains("Wire", StringComparison.Ordinal));
                if (!isBuilding) continue;

                if (SaveContext.FindComponent(obj, "PrimaryElement") is KObj pe)
                {
                    if (pe.Find("_Temperature") is KReal temp && temp.Value > targetTempKelvin + 5.0)
                    {
                        temp.Value = targetTempKelvin;
                        cooled++;
                    }

                    if (pe.Find("diseaseCount") is KNumber dc) dc.Bits = 0;
                    if (pe.Find("diseaseID") is KObj dhs && dhs.Find("hash") is KNumber dh) dh.Bits = 0;
                }
            }
        }

        return cooled;
    }

    public static int ChargeAllBatteries(ColonySave save)
    {
        int charged = 0;
        foreach (PrefabGroup group in save.Body.Groups)
        {
            foreach (GameObjectRecord obj in group.Objects)
            {
                foreach (ComponentRecord comp in obj.Components)
                {
                    if (comp.Body is KObj body && body.Find("joulesAvailable") is KReal joules)
                    {
                        if (joules.Value < 40000.0) joules.Value = 40000.0;
                        charged++;
                    }
                }
            }
        }

        return charged;
    }

    public static int TameAndCareAllCritters(ColonySave save)
    {
        int tamed = 0;
        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Name is SaveContext.OrganicModel or SaveContext.BionicModel or "SaveGame" or "Asteroid") continue;
            foreach (GameObjectRecord obj in group.Objects)
            {
                ComponentRecord? modComp = obj.Components.FirstOrDefault(c => c.TypeName.EndsWith("Modifiers", StringComparison.Ordinal));
                if (modComp?.Body is not KObj modObj || !save.TryBindModifiers(modObj, out ModifierTail tail)) continue;
                if (!tail.Amounts.Any(a => a.Id is "Wildness" or "Fertility" or "Age" or "CritterReproduction")) continue;

                tail.Sicknesses.Clear();
                foreach (ModifierEntry amount in tail.Amounts)
                {
                    if (amount.Body?.Find("value") is not KReal val) continue;
                    switch (amount.Id)
                    {
                        case "Wildness":
                        case "Age": val.Value = 0f; break;
                        case "Fertility": val.Value = 95f; break;
                        case "HitPoints":
                        case "Happiness": val.Value = 100f; break;
                        case "Calories": if (val.Value < 10000f) val.Value = 10000f; break;
                    }
                }

                tamed++;
            }
        }

        return tamed;
    }

    public static List<(string Key, string Value)> GetCustomGameSettings(ColonySave save)
    {
        var result = new List<(string, string)>();
        KObj? cgs = save.Body.GameData.Find("customGameSettings") as KObj ?? SaveContext.GetSaveGameComponent(save, "CustomGameSettings");
        if (cgs?.Find("CurrentQualityLevelsBySetting") is KMap map)
        {
            foreach (KPair pair in map.Entries)
            {
                if (pair.Key is KText k && k.Value is string key && pair.Value is KText v && v.Value is string val)
                {
                    result.Add((key, val));
                }
            }
        }

        if (save.Body.GameData.Find("debugWasUsed") is KBool dbg)
        {
            result.Add(("debugWasUsed (Achievement Lock)", dbg.Value ? "True" : "False"));
        }

        return result;
    }

    public static void SetCustomGameSetting(ColonySave save, string key, string value)
    {
        if (key == "debugWasUsed (Achievement Lock)" && save.Body.GameData.Find("debugWasUsed") is KBool dbg)
        {
            dbg.Value = bool.TryParse(value, out bool b) && b;
            return;
        }

        KObj? cgs = save.Body.GameData.Find("customGameSettings") as KObj ?? SaveContext.GetSaveGameComponent(save, "CustomGameSettings");
        if (cgs?.Find("CurrentQualityLevelsBySetting") is not KMap map) return;

        KPair? existing = map.Entries.FirstOrDefault(p => p.Key is KText k && k.Value == key);
        if (existing != null && existing.Value is KText v) v.Value = value;
    }
}
