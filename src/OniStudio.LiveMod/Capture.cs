using System;
using System.Collections;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace OniStudio.Live;

public static class Capture
{
    private static string path;
    private static string lastError;
    private static bool active;
    private static int frames;
    private static long bytes;
    public static object Status() => new { active, path, frames, bytes, lastError };
    public static object Stop() { active = false; return Status(); }

    public static object Begin(Game game, string folder, int seconds, int fps)
    {
        if (active) throw new InvalidOperationException("A recording is already running.");
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            throw new InvalidOperationException("Recording requires a graphics device.");
        path = Path.Combine(folder, "capture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        frames = 0;
        bytes = 0;
        lastError = null;
        active = true;
        game.StartCoroutine(Record(path, seconds, fps));
        return Status();
    }

    private static IEnumerator Record(string destination, int seconds, int fps)
    {
        var endOfFrame = new WaitForEndOfFrame();
        double start = Time.realtimeSinceStartupAsDouble;
        double next = start;
        while (active && destination == path)
        {
            yield return endOfFrame;
            if (!active || destination != path) yield break;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - start >= seconds) break;
            if (now < next) continue;
            // Anchor sampling to the start. Skip missed slots on slow frames
            // without accumulating one partial frame of drift per capture.
            next = start + (Math.Floor((now - start) * fps) + 1) / fps;
            try
            {
                if (bytes >= 512L * 1024 * 1024) throw new IOException("Recording reached 512 MiB.");
                string name = frames.ToString("D6") + ".jpg";
                byte[] data = Frame();
                File.WriteAllBytes(Path.Combine(destination, name), data);
                var row = new
                {
                    name, elapsed = now - start, utc = System.DateTime.UtcNow,
                    world = ClusterManager.Instance.activeWorldId, frame = GameClock.Instance.GetFrame(),
                    seconds = GameClock.Instance.GetTimeAsDouble()
                };
                File.AppendAllText(Path.Combine(destination, "frames.jsonl"), JsonConvert.SerializeObject(row) + "\n");
                frames++;
                bytes += data.Length;
            }
            catch (Exception ex) { lastError = ex.Message; Debug.LogWarning(ex); break; }
        }
        if (destination == path) active = false;
    }

    private static byte[] Frame()
    {
        Texture2D texture = null;
        try
        {
            texture = ScreenCapture.CaptureScreenshotAsTexture();
            if (texture == null) throw new InvalidOperationException("No rendered frame.");
            return ImageConversion.EncodeToJPG(texture, 80);
        }
        finally { if (texture != null) UnityEngine.Object.Destroy(texture); }
    }
}
