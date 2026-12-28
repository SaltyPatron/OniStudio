using System;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace OniStudio.Live;

// No game access on the filesystem callback thread. The main thread consumes
// complete, atomically renamed requests, one per frame, including bursts.
internal sealed class RequestInbox : IDisposable
{
    private readonly string folder;
    private FileSystemWatcher watcher;
    private RequestPulse pulse;
    private int signalled = 1;
    private int failed;
    private float recovery;
    internal string Transport => pulse != null ? "windows_event" : watcher != null ? "file_notifications" : "scan";

    internal RequestInbox(string folder)
    {
        this.folder = folder;
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            try { pulse = new RequestPulse(Path.GetFileName(folder)); }
            catch (Exception ex) { Debug.LogWarning("Oni Studio Live using file notifications only. " + ex.Message); }
        }
        try
        {
            watcher = new FileSystemWatcher(folder, "*.request") { NotifyFilter = NotifyFilters.FileName };
            watcher.Created += Wake;
            watcher.Renamed += Wake;
            watcher.Error += (_, _) => Interlocked.Exchange(ref failed, 1);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("Oni Studio Live using request scans. " + ex.Message);
            StopWatcher();
        }
    }

    private void Wake(object sender, FileSystemEventArgs args) => Interlocked.Exchange(ref signalled, 1);

    internal string Take()
    {
        if (Interlocked.Exchange(ref failed, 0) != 0)
        {
            Debug.LogWarning("Oni Studio Live lost request notifications. Switching to scans.");
            StopWatcher();
            recovery = 0;
        }
        if (pulse != null)
        {
            try { if (pulse.Take()) Interlocked.Exchange(ref signalled, 1); }
            catch (Exception ex)
            {
                Debug.LogWarning("Oni Studio Live lost the request signal. " + ex.Message);
                pulse.Dispose();
                pulse = null;
            }
        }
        float now = Time.realtimeSinceStartup;
        if (Interlocked.Exchange(ref signalled, 0) == 0 && now < recovery) return null;
        recovery = now + (watcher == null ? .05f : 1f);
        string file = Directory.EnumerateFiles(folder, "*.request").FirstOrDefault();
        if (file != null) Interlocked.Exchange(ref signalled, 1);
        return file;
    }

    private void StopWatcher()
    {
        watcher?.Dispose();
        watcher = null;
    }

    public void Dispose()
    {
        StopWatcher();
        pulse?.Dispose();
        pulse = null;
    }
}
