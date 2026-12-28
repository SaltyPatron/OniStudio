using System;
using UnityEngine;

namespace OniStudio.Live;

// Owned by the cue player so stopping a show also releases the camera.
internal sealed class CameraPan
{
    private Vector3 from, to;
    private float fromSize, toSize;
    private double started;
    private int duration;
    public bool Active { get; private set; }
    public int Frames { get; private set; }
    public double ElapsedMs { get; private set; }

    internal object Begin(int cell, int size, int durationMs)
    {
        if (!Actions.Visible(cell)) throw new InvalidOperationException("Camera target is outside the visible world.");
        Active = false;
        if (durationMs == 0) return Actions.Frame(cell, size);
        var camera = CameraController.Instance;
        from = camera.transform.position;
        fromSize = camera.OrthographicSize;
        to = Grid.CellToPos(cell);
        toSize = size;
        duration = durationMs;
        Frames = 0;
        ElapsedMs = 0;
        Active = true;
        started = Time.realtimeSinceStartupAsDouble;
        return new { cell, size, durationMs, fromX = from.x, fromY = from.y, fromSize, toX = to.x, toY = to.y };
    }

    internal void Advance()
    {
        ElapsedMs = (Time.realtimeSinceStartupAsDouble - started) * 1000;
        double t = Math.Min(1, ElapsedMs / duration);
        // Quintic easing starts and ends at zero velocity and acceleration.
        float u = (float)(t * t * t * (10 + t * (6 * t - 15)));
        float size = t >= 1 ? toSize : (float)(fromSize * Math.Pow(toSize / fromSize, u));
        CameraController.Instance.SnapTo(Vector3.Lerp(from, to, u), size);
        Frames++;
        if (t >= 1) Active = false;
    }
}
