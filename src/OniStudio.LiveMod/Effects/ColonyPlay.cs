using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal static class ColonyPlay
{
    internal static object Execute(string name, JObject args)
    {
        var world = ClusterManager.Instance.activeWorld;
        var inventory = world.worldInventory;
        var db = Db.Get();
        var research = Research.Instance;
        var speed = SpeedControlScreen.Instance;
        if (name == "recipes" || name == "queue_recipe" || name == "plot" || name == "plant")
        {
            int cell = Grid.XYToCell(Actions.Int(args, "x", 0, Grid.WidthInCells - 1), Actions.Int(args, "y", 0, Grid.HeightInCells - 1));
            if (!Actions.Visible(cell)) throw new ArgumentException("Choose a visible building on the active asteroid.");
            var building = Grid.Objects[cell, (int)ObjectLayer.Building]?.GetComponent<BuildingComplete>()
                ?? throw new ArgumentException("No completed building here.");
            if (name == "recipes" || name == "queue_recipe")
            {
                var station = building.GetComponent<ComplexFabricator>() ?? throw new ArgumentException("No fabricator here.");
                var recipes = station.GetRecipes();
                if (name == "queue_recipe")
                {
                    ScreenState.RequireClear();
                    var recipe = recipes.SingleOrDefault(r => r.id == args.Value<string>("id"))
                        ?? throw new ArgumentException("Choose a recipe ID from this fabricator.");
                    station.SetRecipeQueueCount(recipe, Actions.Int(args, "count", -1, int.MaxValue));
                    return new { recipe.id, queued = station.GetRecipeQueueCount(recipe) };
                }
                return recipes.Select(r => new { r.id, queued = station.GetRecipeQueueCount(r),
                    ingredients = r.ingredients.Select(i => new { id = i.material.Name, i.amount }).ToArray(),
                    products = r.results.Select(i => new { id = i.material.Name, i.amount }).ToArray() }).ToArray();
            }
            var plot = building.GetComponent<PlantablePlot>() ?? throw new ArgumentException("No planting plot here.");
            if (name == "plant")
            {
                ScreenState.RequireClear();
                if (plot.Occupant != null) throw new InvalidOperationException("Planting plot is occupied.");
                var tag = new Tag(args.Value<string>("seed"));
                var seed = Assets.TryGetPrefab(tag);
                if (seed == null || seed.PrefabID() != tag || !plot.possibleDepositObjectTags.Any(t => seed.HasTag(t)) ||
                    !plot.IsValidEntity(seed)) throw new ArgumentException("Choose an installed seed supported by the plot.");
                plot.CreateOrder(tag, Tag.Invalid);
                if (plot.requestedEntityTag != tag) throw new InvalidOperationException("Game rejected planting order.");
            }
            return new { requested = plot.requestedEntityTag.Name, occupant = plot.Occupant?.PrefabID().Name,
                categories = plot.possibleDepositObjectTags.Select(t => t.Name).ToArray() };
        }
        if (name == "research")
        {
            ScreenState.RequireClear();
            var tech = db.Techs.resources.SingleOrDefault(t => t.Id == args.Value<string>("id") && t.FoundNode)
                ?? throw new ArgumentException("Choose a technology in the active tech tree.");
            if (research.Get(tech)?.IsComplete() == true) throw new InvalidOperationException("Already researched.");
            research.SetActiveResearch(tech, clearQueue: true);
            return new { active = research.GetActiveResearch()?.tech.Id, queue = research.GetResearchQueue().Select(t => t.tech.Id).ToArray() };
        }
        if (name == "tech_tree")
            return db.Techs.resources.Where(t => t.FoundNode && (!args.Value<bool>("availableOnly") ||
                (research.Get(t)?.IsComplete() == false && t.requiredTech.All(p => research.Get(p)?.IsComplete() == true))))
                .Select(t => new
            {
                id = t.Id, t.tier, t.costsByResearchTypeID, t.unlockedItemIDs,
                requires = t.requiredTech.Select(p => p.Id).ToArray(), complete = research.Get(t)?.IsComplete() == true
            }).ToArray();
        if (name == "ultra_speed")
        {
            ScreenState.RequireClear();
            if (speed.ultraSpeed != 3f && speed.ultraSpeed != 10f)
                throw new InvalidOperationException("The installed game has a custom fast speed.");
            bool fast = args.Value<bool?>("enabled") ?? throw new ArgumentException("Missing enabled flag.");
            if (fast != (speed.ultraSpeed == 10f)) speed.ToggleRidiculousSpeed();
            speed.SetSpeed(2);
            return new { speed.ultraSpeed, paused = speed.IsPaused, scale = Time.timeScale };
        }
        if (name == "day_reports")
        {
            var reports = ReportManager.Instance.reports.AsEnumerable();
            if (args["day"] != null && args["lastDays"] != null) throw new ArgumentException("Choose day or lastDays.");
            if (args["day"] != null)
            {
                int target = Actions.Int(args, "day", 0, int.MaxValue);
                reports = reports.Where(d => d.day == target);
            }
            if (args["lastDays"] != null)
            {
                int count = Actions.Int(args, "lastDays", 1, int.MaxValue);
                reports = reports.OrderByDescending(d => d.day).Take(count).Reverse();
            }
            return reports.Select(day => new
            {
                day.day, entries = day.reportEntries.Where(r => r.Positive != 0 || r.Negative != 0)
                    .Select(r => new { type = r.reportType.ToString(), r.Positive, r.Negative, r.Net }).ToArray()
            }).ToArray();
        }
        if (name == "supplies")
        {
            string tag = args.Value<string>("tag");
            bool itemsOnly = args.Value<bool>("itemsOnly");
            return inventory.GetAccessibleAmounts().Where(p => p.Value > 0 &&
                (tag == null || p.Key.Name == tag) && (!itemsOnly || Assets.TryGetPrefab(p.Key) != null))
                .Select(p => new { id = p.Key.Name, available = p.Value }).ToArray();
        }
        var food = new Dictionary<string, float>();
        var calories = RationTracker.Get().CountAmount(food, inventory);
        var active = research.GetActiveResearch();
        var amounts = db.Amounts;
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), cycle = GameClock.Instance.GetCycle() + 1,
            realSeconds = Time.realtimeSinceStartupAsDouble, frame = Time.frameCount,
            paused = speed.IsPaused, scale = Time.timeScale, dialog = ScreenState.Read(),
            world = world.id, alerts = ColonyAlerts.ActiveDiagnostics(world.id),
            foodKcal = calories / 1000, food, research = active?.tech.Id, progress = active?.GetTotalPercentageComplete(),
            crew = Components.LiveMinionIdentities.Items.Where(d => d != null && d.GetMyWorldId() == world.id)
                .Select(d => new
                {
                    id = d.GetComponent<KPrefabID>().InstanceID, name = d.GetProperName(),
                    x = Mathf.FloorToInt(d.transform.position.x), y = Mathf.FloorToInt(d.transform.position.y),
                    chore = d.GetComponent<ChoreDriver>().GetCurrentChore()?.choreType?.Id,
                    hp = amounts.HitPoints.Lookup(d)?.value, breath = amounts.Breath.Lookup(d)?.value,
                    stress = amounts.Stress.Lookup(d)?.value, calories = amounts.Calories.Lookup(d)?.value,
                    gas = Grid.Element[Grid.PosToCell(d)].id.ToString(), kg = Grid.Mass[Grid.PosToCell(d)]
                }).ToArray()
        };
    }
}
