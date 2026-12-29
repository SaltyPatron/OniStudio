using System;
using HarmonyLib;
using Klei.AI;
using OniSave.Studio;
using UnityEngine;

namespace OniStudio.Live;

// These switches are carried by each minion's serialized tags. They never start
// an automation session, modify a prefab, or change a shared game definition.
internal static class Powers
{
    internal static readonly Tag Invincible = new Tag(LivePowerTags.Invincible);
    internal static readonly Tag LifeSupport = new Tag(LivePowerTags.LifeSupport);
    internal static readonly Tag Thermal = new Tag(LivePowerTags.Thermal);
    internal static readonly Tag Breath = new Tag(LivePowerTags.Breath);

    internal static bool SuppliesAir(Component target) => Has(target, Breath) || Has(target, LifeSupport);

    internal static bool Has(Component target, Tag tag)
    {
        var id = target.GetComponent<KPrefabID>();
        return id != null && id.HasTag(tag) && target.GetComponent<MinionIdentity>() != null;
    }
}

[HarmonyPatch(typeof(Health), "OnSpawn")]
internal static class InvincibleSpawn
{
    private static readonly Action<Health, Health.HealthState> SetState =
        (Action<Health, Health.HealthState>)Delegate.CreateDelegate(typeof(Action<Health, Health.HealthState>),
            AccessTools.PropertySetter(typeof(Health), nameof(Health.State)));

    private static void Prefix(Health __instance)
    {
        if (!Powers.Has(__instance, Powers.Invincible) || __instance.State == Health.HealthState.Dead) return;
        __instance.hitPoints = __instance.maxHitPoints;
        SetState(__instance, Health.HealthState.Invincible);
    }
}

[HarmonyPatch(typeof(ScaldingMonitor.Instance), nameof(ScaldingMonitor.Instance.IsScalding))]
internal static class HeatShield
{
    private static void Postfix(ScaldingMonitor.Instance __instance, ref bool __result)
    {
        if (__result && Powers.Has(__instance.gameObject.transform, Powers.Thermal)) __result = false;
    }
}

[HarmonyPatch(typeof(ScaldingMonitor.Instance), nameof(ScaldingMonitor.Instance.IsScolding))]
internal static class ColdShield
{
    private static void Postfix(ScaldingMonitor.Instance __instance, ref bool __result)
    {
        if (__result && Powers.Has(__instance.gameObject.transform, Powers.Thermal)) __result = false;
    }
}

[HarmonyPatch(typeof(OxygenBreather), nameof(OxygenBreather.Sim200ms))]
internal static class ClosedBreathing
{
    private static bool Prefix(OxygenBreather __instance, ref bool ___hasAir)
    {
        if (!Powers.SuppliesAir(__instance)) return true;
        ___hasAir = true;
        return false;
    }
}

[HarmonyPatch(typeof(OxygenBreather), nameof(OxygenBreather.IsLowOxygen))]
internal static class OxygenStatus
{
    private static void Postfix(OxygenBreather __instance, ref bool __result)
    {
        if (__result && Powers.SuppliesAir(__instance)) __result = false;
    }
}

[HarmonyPatch(typeof(Game), "UnsafeSim200ms")]
internal static class MaintainVitals
{
    private static void Postfix(float dt)
    {
        if (dt <= 0) return;
        foreach (var d in Components.LiveMinionIdentities.Items)
        {
            if (d == null) continue;
            bool full = d.HasTag(Powers.LifeSupport);
            if (!full && !d.HasTag(Powers.Breath)) continue;
            var amounts = Db.Get().Amounts;
            Restore(amounts.Breath?.Lookup(d));
            if (!full) continue;
            Restore(amounts.HitPoints?.Lookup(d));
            Restore(amounts.Stamina?.Lookup(d));
            Restore(amounts.Calories?.Lookup(d));
            Restore(amounts.ImmuneLevel?.Lookup(d));
            Restore(amounts.BionicOil?.Lookup(d));
            Restore(amounts.BionicGunk?.Lookup(d), false);
            Restore(amounts.Stress?.Lookup(d), false);
            Restore(amounts.Bladder?.Lookup(d), false);
            Restore(amounts.Toxicity?.Lookup(d), false);
            Restore(amounts.RadiationBalance?.Lookup(d), false);
        }
    }

    private static void Restore(AmountInstance amount, bool full = true)
    {
        if (amount == null) return;
        float target = full ? amount.GetMax() : amount.GetMin();
        if (target != amount.value) amount.ApplyDelta(target - amount.value);
    }
}
