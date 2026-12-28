using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public sealed class GeyserRecord
{
    public GameObjectRecord? LiveObject { get; init; }

    public PrefabGroup? LiveGroup { get; init; }

    public KObj? BuriedSpawnInfo { get; init; }

    public bool IsBuried => BuriedSpawnInfo != null;

    public string Kind => IsBuried ? "Buried (WorldGen)" : "Spawned Entity";

    public int X { get; set; }

    public int Y { get; set; }

    public string TypeId { get; set; } = "";

    public string DisplayName { get; set; } = "";

    public bool Uncovered { get; set; }

    public float RateRoll { get; set; }

    public float IterationLengthRoll { get; set; }

    public float IterationPercentRoll { get; set; }

    public float YearLengthRoll { get; set; }

    public float YearPercentRoll { get; set; }
}

public readonly record struct GeyserOutputStats(
    string ElementName,
    float TemperatureC,
    float EruptionGramsPerSec,
    float AverageGramsPerSec,
    float AverageKgPerCycle,
    float EruptionSeconds,
    float PeriodSeconds,
    float ActiveCycles,
    float DormantCycles,
    float MaxPressureKg);

/// <summary>
/// Live and buried WorldGen geyser, vent, and volcano inspection, editing, physics calculation, and spawning.
/// </summary>
public static class GeyserService
{
    public static bool TryComputeOutput(GeyserRecord g, GameCatalog catalog, ElementCatalog elements, out GeyserOutputStats stats)
    {
        stats = default;
        if (!catalog.TryGetGeyserSpec(g.TypeId, out GameCatalog.GeyserTypeSpec spec))
        {
            return false;
        }

        // GeyserInstanceConfiguration.Resample maps the uniform roll through a truncated logit.
        static float Resample(float a, float b, float t)
        {
            const float edge = 0.002472623f;
            float p = Math.Clamp(t, 0, 1) * (1 - 2 * edge) + edge;
            return (6 - MathF.Log(1 / p - 1)) / 12 * (b - a) + a;
        }

        float scaledRate = Resample(spec.MinRatePerCycle, spec.MaxRatePerCycle, g.RateRoll);
        float iterLen = Resample(spec.MinIterationLength, spec.MaxIterationLength, g.IterationLengthRoll);
        float iterPct = Math.Max(float.Epsilon, Resample(spec.MinIterationPercent, spec.MaxIterationPercent, g.IterationPercentRoll));
        float yearLen = Resample(spec.MinYearLength, spec.MaxYearLength, g.YearLengthRoll);
        float yearPct = Math.Clamp(Resample(spec.MinYearPercent, spec.MaxYearPercent, g.YearPercentRoll), 0.01f, 1f);

        // Klei stores kilograms per active cycle. A cycle lasts 600 seconds.
        float eruptRate = scaledRate / (600f / iterLen) / (iterLen * iterPct) * 1000f;
        float avgKgPerCycle = scaledRate * yearPct;
        float avgGramsPerSec = avgKgPerCycle * 1000f / 600f;
        float activeCycles = (yearLen * yearPct) / 600f;
        float dormantCycles = (yearLen * (1f - yearPct)) / 600f;
        string elemName = spec.ElementHash != 0 ? elements.NameOf(spec.ElementHash) : "Unknown";

        stats = new GeyserOutputStats(
            elemName,
            spec.TemperatureK - ElementThermalPhysics.KelvinOffset,
            eruptRate,
            avgGramsPerSec,
            avgKgPerCycle,
            iterLen * iterPct,
            iterLen,
            activeCycles,
            dormantCycles,
            spec.MaxPressure);
        return true;
    }
    public static List<GeyserRecord> GetGeysers(ColonySave save, GameCatalog catalog)
    {
        var list = new List<GeyserRecord>();
        var byHash = catalog.Geysers.ToDictionary(g => ElementNames.Sdbm(g), g => g);

        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (!group.Name.StartsWith("GeyserGeneric_", StringComparison.Ordinal)) continue;

            foreach (GameObjectRecord obj in group.Objects)
            {
                string typeId = group.Name["GeyserGeneric_".Length..];
                float rate = 0.5f, iterLen = 0.5f, iterPct = 0.5f, yearLen = 0.5f, yearPct = 0.5f;

                KObj? geyser = SaveContext.FindComponent(obj, "Geyser");
                if (geyser?.Find("configuration") is KObj cfg)
                {
                    if (cfg.Find("typeId") is KObj hs && hs.Find("hash") is KNumber h && byHash.TryGetValue((int)h.Signed, out string? resolved))
                    {
                        typeId = resolved;
                    }

                    rate = (cfg.Find("rateRoll") as KReal)?.Value is double r ? (float)r : 0.5f;
                    iterLen = (cfg.Find("iterationLengthRoll") as KReal)?.Value is double il ? (float)il : 0.5f;
                    iterPct = (cfg.Find("iterationPercentRoll") as KReal)?.Value is double ip ? (float)ip : 0.5f;
                    yearLen = (cfg.Find("yearLengthRoll") as KReal)?.Value is double yl ? (float)yl : 0.5f;
                    yearPct = (cfg.Find("yearPercentRoll") as KReal)?.Value is double yp ? (float)yp : 0.5f;
                }

                bool uncovered = (SaveContext.FindComponent(obj, "Uncoverable")?.Find("hasBeenUncovered") as KBool)?.Value ?? true;
                list.Add(new GeyserRecord
                {
                    LiveObject = obj,
                    LiveGroup = group,
                    X = (int)Math.Floor(obj.X),
                    Y = (int)Math.Floor(obj.Y),
                    TypeId = typeId,
                    DisplayName = catalog.DisplayOf(typeId),
                    Uncovered = uncovered,
                    RateRoll = rate,
                    IterationLengthRoll = iterLen,
                    IterationPercentRoll = iterPct,
                    YearLengthRoll = yearLen,
                    YearPercentRoll = yearPct,
                });
            }
        }

        KObj? spawner = SaveContext.GetSaveGameComponent(save, "WorldGenSpawner");
        if (spawner?.Find("spawnInfos") is KSequence spawnInfos)
        {
            foreach (KObj info in spawnInfos.Items.OfType<KObj>())
            {
                if (info.Find("id") is KText idText && idText.Value is string id
                    && (id == "GeyserGeneric" || id.StartsWith("GeyserGeneric_", StringComparison.Ordinal)))
                {
                    string typeId = id == "GeyserGeneric" ? "GeyserGeneric" : id["GeyserGeneric_".Length..];
                    int x = (info.Find("location_x") as KNumber)?.Signed is long lx ? (int)lx : 0;
                    int y = (info.Find("location_y") as KNumber)?.Signed is long ly ? (int)ly : 0;
                    list.Add(new GeyserRecord
                    {
                        BuriedSpawnInfo = info,
                        X = x,
                        Y = y,
                        TypeId = typeId,
                        DisplayName = typeId == "GeyserGeneric" ? "Random Geyser (GeyserGeneric)" : catalog.DisplayOf(typeId),
                        Uncovered = false,
                        RateRoll = 0.5f,
                        IterationLengthRoll = 0.5f,
                        IterationPercentRoll = 0.5f,
                        YearLengthRoll = 0.5f,
                        YearPercentRoll = 0.5f,
                    });
                }
            }
        }

        return list;
    }

    public static void ApplyEdit(
        ColonySave save,
        GeyserRecord record,
        GameCatalog catalog,
        string newTypeId,
        bool uncovered,
        float rateRoll,
        float iterPctRoll,
        float yearPctRoll)
    {
        if (string.IsNullOrWhiteSpace(newTypeId)) return;

        string cleanType = newTypeId.Trim();
        if (cleanType.StartsWith("GeyserGeneric_", StringComparison.Ordinal))
        {
            cleanType = cleanType["GeyserGeneric_".Length..];
        }

        string prefabName = cleanType == "GeyserGeneric" ? "GeyserGeneric" : "GeyserGeneric_" + cleanType;
        if (record.BuriedSpawnInfo is KObj spawnInfo)
        {
            if (spawnInfo.Find("id") is KText idText) idText.Value = prefabName;
            if (uncovered)
            {
                WorldMaintenanceService.RevealCellsAround(save, record.X, record.Y, 4);
                record.Uncovered = true;
            }

            record.TypeId = cleanType;
            record.DisplayName = cleanType == "GeyserGeneric" ? "Random Geyser (GeyserGeneric)" : catalog.DisplayOf(cleanType);
            return;
        }

        if (record.LiveObject is not GameObjectRecord obj) return;
        if (cleanType == "GeyserGeneric")
        {
            cleanType = record.TypeId;
            prefabName = "GeyserGeneric_" + cleanType;
        }

        if (SaveContext.FindComponent(obj, "Geyser")?.Find("configuration") is KObj cfg)
        {
            if (cfg.Find("typeId") is KObj hs && hs.Find("hash") is KNumber h) h.Bits = unchecked((uint)ElementNames.Sdbm(cleanType));
            if (cfg.Find("rateRoll") is KReal r) r.Value = Math.Clamp(rateRoll, 0f, 1f);
            if (cfg.Find("iterationPercentRoll") is KReal ip) ip.Value = Math.Clamp(iterPctRoll, 0f, 1f);
            if (cfg.Find("yearPercentRoll") is KReal yp) yp.Value = Math.Clamp(yearPctRoll, 0f, 1f);
            if (cfg.Find("didInit") is KBool didInit) didInit.Value = false;
        }

        if (SaveContext.FindComponent(obj, "Uncoverable")?.Find("hasBeenUncovered") is KBool ub) ub.Value = uncovered;
        if (uncovered && SaveContext.FindComponent(obj, "Studyable") is KObj studyable)
        {
            if (studyable.Find("studied") is KBool studied) studied.Value = true;
            if (studyable.Find("workTimeRemaining") is KReal workLeft) workLeft.Value = 0f;
        }

        if (SaveContext.FindComponent(obj, "UserNameable")?.Find("savedName") is KText savedName)
        {
            savedName.Value = catalog.LabelOf(cleanType);
        }

        if (record.LiveGroup != null && record.LiveGroup.Name != prefabName)
        {
            record.LiveGroup.Objects.Remove(obj);
            if (record.LiveGroup.Objects.Count == 0) save.Body.Groups.Remove(record.LiveGroup);

            PrefabGroup? targetGroup = save.Body.Groups.FirstOrDefault(g => g.Name == prefabName);
            if (targetGroup == null)
            {
                targetGroup = new PrefabGroup { Name = prefabName };
                save.Body.Groups.Add(targetGroup);
            }

            targetGroup.Objects.Add(obj);
        }

        record.TypeId = cleanType;
        record.DisplayName = catalog.DisplayOf(cleanType);
        record.Uncovered = uncovered;
        record.RateRoll = rateRoll;
        record.IterationPercentRoll = iterPctRoll;
        record.YearPercentRoll = yearPctRoll;
    }

    public static bool SpawnGeyser(ColonySave save, GameCatalog catalog, string typeId, int x, int y)
    {
        if (string.IsNullOrWhiteSpace(typeId)) return false;

        string cleanType = typeId.Trim();
        if (cleanType.StartsWith("GeyserGeneric_", StringComparison.Ordinal))
        {
            cleanType = cleanType["GeyserGeneric_".Length..];
        }

        string prefabName = cleanType == "GeyserGeneric" ? "GeyserGeneric" : "GeyserGeneric_" + cleanType;
        WorldMaintenanceService.RevealCellsAround(save, x, y, 4);

        PrefabGroup? donorGroup = save.Body.Groups.FirstOrDefault(g => g.Name.StartsWith("GeyserGeneric_", StringComparison.Ordinal) && g.Objects.Count > 0);
        if (donorGroup != null && cleanType != "GeyserGeneric")
        {
            GameObjectRecord copy = save.CopyObject(donorGroup.Objects[0], newId: true);
            copy.X = x + 0.5f;
            copy.Y = y;

            PrefabGroup? targetGroup = save.Body.Groups.FirstOrDefault(g => g.Name == prefabName);
            if (targetGroup == null)
            {
                targetGroup = new PrefabGroup { Name = prefabName };
                save.Body.Groups.Add(targetGroup);
            }

            targetGroup.Objects.Add(copy);
            var rec = new GeyserRecord
            {
                LiveObject = copy,
                LiveGroup = targetGroup,
                X = x,
                Y = y,
                TypeId = cleanType,
                DisplayName = catalog.DisplayOf(cleanType),
                Uncovered = true,
                RateRoll = 1f,
                IterationLengthRoll = 0.5f,
                IterationPercentRoll = 1f,
                YearLengthRoll = 0.5f,
                YearPercentRoll = 1f,
            };
            ApplyEdit(save, rec, catalog, cleanType, uncovered: true, rateRoll: 1f, iterPctRoll: 1f, yearPctRoll: 1f);
            return true;
        }

        KObj? spawner = SaveContext.GetSaveGameComponent(save, "WorldGenSpawner");
        if (spawner?.Find("spawnInfos") is KSequence spawnInfos)
        {
            var typeNode = new TypeNode { Info = (byte)SerializationKind.UserDefined, Name = "TemplateClasses.Prefab" };
            if (ValueBlank.TryCreate(typeNode, save.Templates, out KValue made) && made is KObj info)
            {
                if (info.Find("id") is KText idText) idText.Value = prefabName;
                if (info.Find("location_x") is KNumber lx) lx.Bits = unchecked((uint)x);
                if (info.Find("location_y") is KNumber ly) ly.Bits = unchecked((uint)y);
                if (info.Find("element") is KEnum elem) elem.Value = ElementNames.Sdbm("Katairite");
                if (info.Find("temperature") is KReal temp) temp.Value = 293.15f;
                if (info.Find("units") is KReal units) units.Value = 1f;
                if (info.Find("type") is KEnum ptype) ptype.Value = 3;
                spawnInfos.Items.Add(info);
                return true;
            }
        }

        return false;
    }
}
