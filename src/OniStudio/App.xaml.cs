using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace OniStudio;

public partial class App : Application
{
    private bool _showingError;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        string logPath = WriteCrashLog("UI", e.Exception);
        e.Handled = true;

        if (_showingError) return;
        _showingError = true;
        try
        {
            MessageBox.Show(
                $"Oni Studio caught an unexpected error and prevented a crash so your unsaved edits remain intact:\n\n"
                + $"{e.Exception.GetType().Name}: {e.Exception.Message}\n\n"
                + $"Full details were saved to:\n{logPath}",
                "Oni Studio — Recovered Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _showingError = false;
        }
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            WriteCrashLog("Domain", ex);
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog("Task", e.Exception);
        e.SetObserved();
    }

    private static string WriteCrashLog(string source, Exception ex)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OniStudio");
        string path = Path.Combine(dir, "crash.log");
        try
        {
            Directory.CreateDirectory(dir);
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex}\n\n");
        }
        catch
        {
        }

        return path;
    }
}
