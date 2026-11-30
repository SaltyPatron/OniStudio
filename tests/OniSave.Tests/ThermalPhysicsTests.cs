using OniSave.Host;
using OniSave.Sim;
using Xunit;

namespace OniSave.Tests;

public sealed class ThermalPhysicsTests
{
    [Fact]
    public void RoomTempElementStaysAt21C()
    {
        var water = new ElementMember("Water", 1, "Liquid", "Liquid", 293.15f, 1000f, 1000f, 272.5f, 372.5f, "Ice", "Steam", 4.179f, 0.609f);
        float safeK = ElementThermalPhysics.ComputeStableTemperatureK(water);
        Assert.Equal(294.15f, safeK, precision: 2);

        PhaseStabilityReport report = ElementThermalPhysics.Evaluate(water, safeK);
        Assert.Equal(PhaseStability.Stable, report.Status);
    }

    [Fact]
    public void CryoAndHotElementsClampInsideSafePhaseWindow()
    {
        var ice = new ElementMember("Ice", 1, "Solid", "Liquifiable", 232.15f, 1000f, 1100f, 0f, 272.5f, "", "Water");
        float iceK = ElementThermalPhysics.ComputeStableTemperatureK(ice);
        Assert.True(iceK < 272.5f - 5f);
        Assert.Equal(PhaseStability.Stable, ElementThermalPhysics.Evaluate(ice, iceK).Status);

        var steam = new ElementMember("Steam", 2, "Gas", "Unbreathable", 400f, 2f, 1000f, 372.5f, 10000f, "Water", "");
        float steamK = ElementThermalPhysics.ComputeStableTemperatureK(steam);
        Assert.True(steamK > 372.5f + 5f);
        Assert.Equal(PhaseStability.Stable, ElementThermalPhysics.Evaluate(steam, steamK).Status);

        var liquidO2 = new ElementMember("LiquidOxygen", 3, "Liquid", "Liquid", 70f, 1000f, 1000f, 54.36f, 90.19f, "SolidOxygen", "Oxygen");
        float lo2K = ElementThermalPhysics.ComputeStableTemperatureK(liquidO2);
        Assert.InRange(lo2K, 55f, 89f);
        Assert.Equal(PhaseStability.Stable, ElementThermalPhysics.Evaluate(liquidO2, lo2K).Status);
    }

    [Fact]
    public void DetectsPhaseConversionBelowLowOrAboveHigh()
    {
        var water = new ElementMember("Water", 1, "Liquid", "Liquid", 293.15f, 1000f, 1000f, 272.5f, 372.5f, "Ice", "Steam");
        Assert.Equal(PhaseStability.WillConvertLow, ElementThermalPhysics.Evaluate(water, 260f).Status);
        Assert.Equal(PhaseStability.WillConvertHigh, ElementThermalPhysics.Evaluate(water, 400f).Status);
    }

    [Fact]
    public void AllInstalledElementsComputeToStablePhase()
    {
        string? install = GameAssemblies.FindInstall();
        if (install == null) return;

        ElementCatalog elements = ElementCatalog.LoadFresh(install);
        List<ElementMember> physical = elements.Members
            .Where(m => m.Kind is "Solid" or "Liquid" or "Gas" && m.Name is not ("Vacuum" or "Void" or "COMPOSITION"))
            .ToList();

        Assert.True(physical.Count >= 180, $"Expected 180+ physical elements, got {physical.Count}");
        foreach (ElementMember em in physical)
        {
            float safeK = ElementThermalPhysics.ComputeStableTemperatureK(em);
            PhaseStabilityReport report = ElementThermalPhysics.Evaluate(em, safeK);
            Assert.True(report.Status == PhaseStability.Stable, $"{em.Name} ({em.Kind}) was {report.Status}: {report.Summary}");
        }
    }
}
