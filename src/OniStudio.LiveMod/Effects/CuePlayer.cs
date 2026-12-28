using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal sealed class CuePlayer
{
    // The handler can live in a hot-loaded assembly. An old coroutine must stop
    // after another handler takes over, even if the game scene hasn't changed.
    private static readonly Type Host = typeof(Capture).Assembly.GetType("OniStudio.Live.Bridge", true);
    private static readonly FieldInfo Session = Host.GetField("session", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo Handler = Host.GetField("execute", BindingFlags.Static | BindingFlags.NonPublic);
    internal static bool OwnsSession(string session) => (string)Session.GetValue(null) == session &&
        ((Delegate)Handler.GetValue(null))?.Method.DeclaringType == typeof(Actions);
    private static CuePlayer current;
    private readonly string folder;
    private readonly Game game;
    private readonly int world;
    private readonly Cue[] cues;
    private readonly System.Random random;
    private readonly object before;
    private readonly List<object> bursts = new();
    private readonly CameraPan pan = new();
    private string state = "running", error;

    // These are the gates in ColonyAchievementTracker.UnlockPlatformAchievement.
    // Never alter the flags, achievement tracker, or platform service.
    internal static object Achievements(Game game)
    {
        bool instantBuild = DebugHandler.InstantBuildMode, sandboxEnabled = SaveGame.Instance.sandboxEnabled,
            debugWasUsed = game.debugWasUsed;
        return new
        {
            instantBuild, sandboxEnabled, debugWasUsed,
            gatesClear = !instantBuild && !sandboxEnabled && !debugWasUsed,
            platformServicePresent = (bool)SteamAchievementService.Instance
        };
    }

    private CuePlayer(Game game, string folder, Cue[] cues, int seed)
    {
        this.game = game;
        this.folder = folder;
        this.cues = cues;
        world = ClusterManager.Instance.activeWorldId;
        before = Achievements(game);
        random = new System.Random(seed);
    }

    internal static object Execute(Game game, string name, JObject args, string folder)
    {
        if (current != null && (current.folder != folder || current.game != game)) current = null;
        if (name == "stop_cues" || name == "cue_status")
        {
            if (current == null) return new { state = "idle" };
            if (name == "stop_cues" && current.state == "running") current.state = "cancelled";
            return current.Status();
        }
        if (!game.GameStarted()) throw new InvalidOperationException("Wait for the colony to start.");
        if (!(args["cues"] is JArray rows) || rows.Count == 0) throw new ArgumentException("Provide at least one cue.");
        var plan = rows.Select((row, i) => new Cue((JObject)row, i)).ToArray();
        int seed = Actions.Int(args, "seed", int.MinValue, int.MaxValue);
        if (name == "preview_cues") return new { seed, cues = plan.Select(c => c.Preview()).ToArray(), achievements = Achievements(game) };
        if (current?.state == "running") throw new InvalidOperationException("A sequence is running. Wait or call stop_cues.");
        ScreenState.RequireClear();
        current = new CuePlayer(game, folder, plan, seed);
        game.StartCoroutine(current.Play());
        return current.Status();
    }

    private object Status() => new { state, error, world, before, after = Achievements(game),
        camera = new { active = state == "running" && pan.Active, frames = pan.Frames, elapsedMs = pan.ElapsedMs,
            x = CameraController.Instance.transform.position.x, y = CameraController.Instance.transform.position.y,
            size = CameraController.Instance.OrthographicSize },
        bursts = bursts.ToArray() };

    private IEnumerator Play()
    {
        double start = Time.realtimeSinceStartupAsDouble;
        var session = Path.GetFileName(folder);
        while (state == "running")
        {
            try
            {
                if (current != this || !OwnsSession(session) ||
                    ClusterManager.Instance.activeWorldId != world)
                    state = "cancelled";
                else
                {
                    double elapsed = (Time.realtimeSinceStartupAsDouble - start) * 1000;
                    if (pan.Active)
                    {
                        ScreenState.RequireClear();
                        pan.Advance();
                    }
                    // Fire one timestamp per rendered frame. A slow frame must
                    // neither reorder a repeat nor collapse later visual beats.
                    long next = long.MaxValue;
                    foreach (var cue in cues)
                        if (cue.Done < cue.Repeat && cue.Due < next) next = cue.Due;
                    if (next <= elapsed)
                    {
                        ScreenState.RequireClear();
                        foreach (var cue in cues)
                        {
                            if (cue.Done >= cue.Repeat || cue.Due != next) continue;
                            double actualMs = (Time.realtimeSinceStartupAsDouble - start) * 1000;
                            var result = cue.Fire(random, pan);
                            bursts.Add(new { index = cue.Index, action = cue.Action, dueMs = cue.Due, actualMs,
                                unityFrame = Time.frameCount, seconds = GameClock.Instance.GetTimeAsDouble(), result });
                            cue.Done++;
                        }
                    }
                    if (!pan.Active && (next == long.MaxValue || (next <= elapsed && cues.All(c => c.Done == c.Repeat))))
                        state = "complete";
                }
            }
            catch (Exception ex)
            {
                state = "failed";
                error = ex.GetBaseException().Message;
                Debug.LogWarning("Oni Studio Live cue failed. " + ex);
            }
            if (state == "running") yield return null;
        }
    }
}
