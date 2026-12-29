namespace OniStudio.Mcp;

// Register before checking the file, so a rename between check and wait is
// remembered. Multiple signals coalesce. The caller always verifies the file.
internal sealed class FileSignal : IDisposable
{
    private readonly SemaphoreSlim ready = new(0, 1);
    private readonly FileSystemWatcher watcher;
    private volatile bool disposed;

    internal FileSignal(string directory, string filename)
    {
        watcher = new FileSystemWatcher(directory, filename)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
        };
        watcher.Created += OnChange;
        watcher.Changed += OnChange;
        watcher.Deleted += OnChange;
        watcher.Renamed += OnChange;
        watcher.Error += (_, error) =>
        {
            if (disposed) return;
            Console.Error.WriteLine("ONI file notifications interrupted. " + error.GetException().Message);
            Signal();
        };
        watcher.EnableRaisingEvents = true;
    }

    private void OnChange(object sender, FileSystemEventArgs args) => Signal();
    private void Signal()
    {
        try { ready.Release(); }
        catch (SemaphoreFullException) { }
        catch (ObjectDisposedException) { }
    }

    internal Task<bool> Wait(int recoveryMs, CancellationToken token = default) => ready.WaitAsync(recoveryMs, token);

    public void Dispose()
    {
        disposed = true;
        watcher.Dispose();
        ready.Dispose();
    }
}
