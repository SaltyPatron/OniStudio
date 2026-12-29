using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace OniStudio.Live;

internal sealed class FeedingObserver
{
    // Hot-loaded handlers must publish through the running host's event queue.
    private static readonly Action<string, object> Publish = (Action<string, object>)typeof(Capture).Assembly
        .GetType("OniStudio.Live.LiveEvents", true).GetMethod("Add", BindingFlags.NonPublic | BindingFlags.Static)
        .CreateDelegate(typeof(Action<string, object>));
    private static readonly Dictionary<int, FeedingObserver> Active = new();
    private readonly SortedDictionary<string, (int Count, double Kcal)> totals = new(StringComparer.Ordinal);
    private readonly KMonoBehaviour brain;
    private readonly bool resident;
    private readonly int startSubscription;
    private Edible currentChunk;
    private int? currentSource;
    private readonly int id, subscription;
    private readonly string session;
    private readonly double since;
    private string error;

    private FeedingObserver(KMonoBehaviour brain, int id, string folder)
    {
        this.brain = brain;
        this.id = id;
        session = Path.GetFileName(folder);
        since = GameClock.Instance.GetTimeAsDouble();
        resident = brain is MinionIdentity;
        subscription = brain.Subscribe((int)(resident ? GameHashes.EatCompleteEater : GameHashes.CaloriesConsumed), Meal);
        if (resident) startSubscription = brain.Subscribe((int)GameHashes.EatStartEater, BeginEating);
    }

    private bool Current => Active.TryGetValue(id, out var value) && value == this;
    private object Status() => new
    {
        critter = resident ? (int?)null : id, dupe = resident ? id : (int?)null,
        since, seconds = GameClock.Instance.GetTimeAsDouble(), enabled = Current, error,
        foods = totals.Select(p => new { food = p.Key, events = p.Value.Count, kcal = p.Value.Kcal }).ToArray()
    };

    internal static bool IsTracking(KMonoBehaviour brain) =>
        Active.TryGetValue(brain.GetComponent<KPrefabID>().InstanceID, out var observer) &&
        observer.brain == brain && CuePlayer.OwnsSession(observer.session);

    internal static object Read(KMonoBehaviour brain) =>
        IsTracking(brain) ? Active[brain.GetComponent<KPrefabID>().InstanceID].Status() : null;

    internal static object Set(Game game, string folder, int id, bool enabled, bool resident = false)
    {
        if (Active.TryGetValue(id, out var old))
        {
            if (old.brain != null && CuePlayer.OwnsSession(old.session))
            {
                if (resident != old.resident) throw new ArgumentException("Wrong feeding observer type.");
                if (!enabled) old.Stop();
                return old.Status();
            }
            old.Stop();
        }
        if (!enabled) throw new ArgumentException("No feeding observer for this ID.");
        KMonoBehaviour brain = resident ? EquipmentOrders.Find(id) : CritterNutrition.Find(id);
        if (resident && brain.GetSMI<RationMonitor.Instance>() == null)
            throw new ArgumentException("This duplicant has no ration monitor.");
        if (!resident && brain.gameObject.GetSMI<CreatureCalorieMonitor.Instance>() == null)
            throw new ArgumentException("This creature has no calorie monitor.");
        var observer = new FeedingObserver(brain, id, folder);
        Active.Add(id, observer);
        game.StartCoroutine(observer.Lifetime());
        return observer.Status();
    }

    private void BeginEating(object data)
    {
        // The driver can release the chore before the completion callback.
        // Bind only the actual chunk carried by this chore to its source.
        currentChunk = null;
        currentSource = null;
        try
        {
            if (!Current || brain == null || !CuePlayer.OwnsSession(session)) return;
            var smi = (brain.GetComponent<ChoreDriver>().GetCurrentChore() as EatChore)?.smi;
            if (smi == null || !(data is Edible chunk) || smi.sm.ediblechunk.Get(smi) != chunk.gameObject) return;
            var source = smi.sm.ediblesource.Get(smi);
            currentSource = source == null ? null : source.GetComponent<KPrefabID>()?.InstanceID;
            currentChunk = chunk;
        }
        catch (Exception ex) { ReportError(ex); }
    }

    private void Meal(object data)
    {
        try
        {
            if (!Current || brain == null || !CuePlayer.OwnsSession(session)) return;
            Grid.CellToXY(Grid.PosToCell(brain), out int x, out int y);
            string food;
            double kcal;
            if (resident)
            {
                // Edible.StopConsuming clears the counters immediately after this callback.
                var chunk = (Edible)data;
                food = chunk.FoodInfo.Id;
                kcal = chunk.caloriesConsumed / 1000d;
                int? sourceId = currentChunk == chunk ? currentSource : null;
                currentChunk = null;
                currentSource = null;
                int chunkId = chunk.GetComponent<KPrefabID>().InstanceID;
                Publish("dupe_meal", new { dupe = id, sourceId, chunkId, x, y, food, kcal });
            }
            else
            {
                var value = ((Boxed<CreatureCalorieMonitor.CaloriesConsumedEvent>)data).value;
                food = value.tag.Name;
                kcal = value.calories / 1000d;
                Publish("critter_meal", new { critter = id, prefab = brain.PrefabID().Name, x, y, food, kcal });
            }
            totals.TryGetValue(food, out var prior);
            totals[food] = (prior.Count + 1, prior.Kcal + kcal);
        }
        catch (Exception ex) { ReportError(ex); }
    }

    private void ReportError(Exception ex)
    {
        // A telemetry failure must never interrupt the game's eating event.
        error = ex.GetBaseException().Message;
        Debug.LogWarning("Oni Studio Live feeding observation failed. " + error);
    }

    private IEnumerator Lifetime()
    {
        try
        {
            while (Current && brain != null && CuePlayer.OwnsSession(session)) yield return null;
        }
        finally { Stop(); }
    }

    private void Stop()
    {
        if (!Current) return;
        Active.Remove(id);
        if (brain == null) return;
        brain.Unsubscribe(subscription);
        if (resident) brain.Unsubscribe(startSubscription);
    }
}
