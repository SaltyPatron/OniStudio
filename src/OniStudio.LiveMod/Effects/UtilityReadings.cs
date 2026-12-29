using System;
using System.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal static class UtilityReadings
{
    private static object Device(object value)
    {
        if (!(value is Component component) || component == null) return null;
        int cell = Grid.PosToCell(component.gameObject);
        Grid.CellToXY(cell, out int x, out int y);
        var prefab = component.GetComponent<KPrefabID>();
        return new { id = prefab?.InstanceID, prefab = prefab?.PrefabTag.Name, x, y,
            operational = component.GetComponent<Operational>()?.IsOperational };
    }

    private static int? Network(ushort id) => id == ushort.MaxValue ? (int?)null : id;

    private static object Material(Element element, float kg, float kelvin) => new
    {
        element = element.id.ToString(), kg, kelvin, element.specificHeatCapacity, element.thermalConductivity,
        lowKelvin = element.lowTempTransition == null ? (float?)null : element.lowTemp,
        lowProduct = element.lowTempTransition?.id.ToString(),
        highKelvin = element.highTempTransition == null ? (float?)null : element.highTemp,
        highProduct = element.highTempTransition?.id.ToString()
    };

    internal static object Thermal(int cell)
    {
        var buildings = new System.Collections.Generic.List<object>();
        var seen = new System.Collections.Generic.HashSet<int>();
        for (int i = 0; i < (int)ObjectLayer.NumLayers; i++)
        {
            var obj = Grid.Objects[cell, i];
            if (obj == null || !seen.Add(obj.GetInstanceID())) continue;
            var building = obj.GetComponent<BuildingComplete>();
            var material = obj.GetComponent<PrimaryElement>();
            if (building == null || material == null) continue;
            var def = building.Def;
            buildings.Add(new
            {
                device = Device(building), layer = ((ObjectLayer)i).ToString(),
                material = Material(material.Element, material.Mass, material.Temperature),
                def.SelfHeatKilowattsWhenActive, def.ExhaustKilowattsWhenActive,
                baseOverheatKelvin = def.Overheatable ? def.OverheatTemperature : (float?)null
            });
        }
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), world = ClusterManager.Instance.activeWorldId, cell,
            ambient = Material(Grid.Element[cell], Grid.Mass[cell], Grid.Temperature[cell]), buildings
        };
    }

    private static object Storage(Battery b)
    {
        var smart = b as BatterySmart;
        return new
        {
            device = Device(b), joules = b.JoulesAvailable, capacityJ = b.Capacity,
            lossJPerSecond = b.joulesLostPerSecond, b.IsConnected,
            lowPercent = smart?.DeactivateValue, highPercent = smart?.ActivateValue
        };
    }

    internal static object Circuit(Game game, int cell)
    {
        var manager = game.circuitManager;
        ushort id = manager.GetCircuitID(cell);
        if (id == ushort.MaxValue) throw new ArgumentException("No electrical circuit at this cell. Choose a completed wire.");
        var batteries = manager.GetBatteriesOnCircuit(id);
        // Disabled transformers leave the manager's active lists. Resolve both
        // physical ports so their stored energy remains observable on red.
        var transformers = Components.Batteries.Items
            .Where(b => b != null && b.powerTransformer != null && Actions.Visible(Grid.PosToCell(b)))
            .Select(b => new { battery = b, input = Network(manager.GetCircuitID(b.PowerCell)),
                output = Network(manager.GetCircuitID(b.powerTransformer.PowerCell)) })
            .Where(t => t.input == id || t.output == id)
            .Select(t => new { t.input, t.output, buffer = Storage(t.battery),
                ratingW = t.battery.powerTransformer.WattageRating,
                offeredJ = t.battery.powerTransformer.JoulesAvailable }).ToArray();
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), world = ClusterManager.Instance.activeWorldId, circuit = id,
            usedW = manager.GetWattsUsedByCircuit(id), potentialLoadW = manager.GetWattsNeededWhenActive(id),
            safeW = manager.GetMaxSafeWattageForCircuit(id), generatedW = manager.GetWattsGeneratedByCircuit(id),
            potentialGenerationW = manager.GetPotentialWattsGeneratedByCircuit(id),
            availableJ = manager.GetJoulesAvailableOnCircuit(id),
            storedJ = batteries.Sum(b => (double)b.JoulesAvailable),
            capacityJ = batteries.Sum(b => (double)b.Capacity),
            generators = manager.GetGeneratorsOnCircuit(id).Select(g => new
            {
                device = Device(g), ratingW = g.WattageRating, generating = g.IsProducingPower()
            }).ToArray(),
            consumers = manager.GetConsumersOnCircuit(id).Select(c => new
            {
                device = Device(c), c.Name, c.WattsUsed, c.WattsNeededWhenActive, c.IsPowered, c.IsConnected
            }).ToArray(),
            batteries = batteries.Select(Storage).ToArray(), transformers
        };
    }

    private static object Packet(ConduitFlow.ConduitContents contents) => contents.mass <= 0 ? null :
        new { element = contents.element.ToString(), kg = contents.mass, kelvin = contents.temperature,
            germs = contents.diseaseCount, disease = contents.diseaseCount > 0 ? Db.Get().Diseases[contents.diseaseIdx].Id : null };

    private static object Pipe(ConduitFlow flow, int cell)
    {
        if (!flow.HasConduit(cell)) return null;
        var conduit = flow.GetConduit(cell);
        var last = conduit.GetLastFlowInfo(flow);
        return new
        {
            network = flow.GetNetwork(conduit)?.id, permitted = flow.GetPermittedFlow(cell).ToString(),
            contents = Packet(flow.GetContents(cell)), lastDirection = last.direction.ToString(), lastPacket = Packet(last.contents)
        };
    }

    private static object PipeLayout(ConduitFlow flow, int cell)
    {
        if (!flow.HasConduit(cell)) return null;
        var contents = flow.GetContents(cell);
        return new { network = flow.GetNetwork(flow.GetConduit(cell))?.id,
            element = contents.mass > 0 ? contents.element.ToString() : null };
    }

    internal static object FluidLayout(Game game, int cell)
    {
        var liquidPipe = PipeLayout(game.liquidConduitFlow, cell);
        var gasPipe = PipeLayout(game.gasConduitFlow, cell);
        var e = Grid.Element[cell];
        bool fluid = (e.IsLiquid || e.IsGas) && Grid.Mass[cell] > 0;
        if (!fluid && liquidPipe == null && gasPipe == null) return null;
        return new { element = fluid ? e.id.ToString() : null,
            phase = !fluid ? null : e.IsLiquid ? "liquid" : "gas", liquidPipe, gasPipe };
    }

    internal static object Fluids(Game game, int cell, int x, int y)
    {
        var liquidPipe = Pipe(game.liquidConduitFlow, cell);
        var gasPipe = Pipe(game.gasConduitFlow, cell);
        var e = Grid.Element[cell];
        bool fluid = (e.IsLiquid || e.IsGas) && Grid.Mass[cell] > 0;
        if (!fluid && liquidPipe == null && gasPipe == null) return null;
        return new
        {
            x, y, ambient = !fluid ? null : new
            {
                element = e.id.ToString(), phase = e.IsLiquid ? "liquid" : "gas", kg = Grid.Mass[cell],
                kelvin = Grid.Temperature[cell], germs = Grid.DiseaseCount[cell],
                disease = Grid.DiseaseCount[cell] > 0 ? Db.Get().Diseases[Grid.DiseaseIdx[cell]].Id : null
            },
            liquidPipe, gasPipe
        };
    }
}
