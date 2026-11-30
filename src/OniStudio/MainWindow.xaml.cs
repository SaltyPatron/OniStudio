using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using OniSave.Save;
using OniStudio.Dialogs;
using OniStudio.Settings;
using OniStudio.Themes;
using OniStudio.Views;

namespace OniStudio;

public partial class MainWindow : Window
{
    private readonly StudioSession _session = new();
    private readonly MapWorkspace _mapView;
    private readonly DuplicantsWorkspace _duplicantsView;
    private readonly SpawnerWorkspace _spawnerView;
    private readonly ResourcesWorkspace _resourcesView;
    private readonly SchedulesWorkspace _schedulesView;
    private readonly WorldWorkspace _worldView;
    private readonly GeysersWorkspace _geysersView;
    private readonly HistoryWorkspace _historyView;
    private readonly RawInspectorWorkspace _rawView;
    private readonly CatalogWorkspace _catalogView;

    private ColonySave? _save;
    private string? _path;
    private string? _protect;
    private List<ColonyFile> _colonies = [];
    private bool _fillingColonies;
    private bool _fillingWorlds;
    private bool _opening;
    private string _baseTitle = "Oni Studio";
    private RadioButton? _returnNavAfterPick;

    public MainWindow()
    {
        InitializeComponent();
        StudioSettings settings = StudioSettings.Load();
        ThemeManager.Apply(dark: settings.DarkTheme);
        ThemeButton.Content = settings.DarkTheme ? "Light Theme" : "Dark Theme";

        _mapView = new MapWorkspace(_session);
        _duplicantsView = new DuplicantsWorkspace(_session);
        _spawnerView = new SpawnerWorkspace(_session);
        _resourcesView = new ResourcesWorkspace(_session);
        _schedulesView = new SchedulesWorkspace(_session);
        _worldView = new WorldWorkspace(_session);
        _geysersView = new GeysersWorkspace(_session);
        _historyView = new HistoryWorkspace(_session);
        _rawView = new RawInspectorWorkspace(_session);
        _catalogView = new CatalogWorkspace(_session);

        WorkspaceHost.Content = _mapView;

        _session.StatusMessage += (msg, isError) =>
        {
            StatusText.Text = msg;
            StatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "App.Danger" : "App.Text");
        };
        _session.MapJumpRequested += (wx, wy) =>
        {
            NavMap.IsChecked = true;
            _mapView.JumpToWorldCoord(wx, wy);
        };
        _session.WorldSwitchRequested += worldId =>
        {
            if (WorldPicker.ItemsSource is List<WorldChoice> choices)
            {
                WorldChoice? target = choices.FirstOrDefault(c => c.World.Id == worldId);
                if (target != null)
                {
                    WorldPicker.SelectedItem = target;
                }
            }

            NavMap.IsChecked = true;
        };
        _session.MapTilePickRequested += (prompt, onPicked) =>
        {
            _returnNavAfterPick = GetActiveNavButton();
            NavMap.IsChecked = true;
            _mapView.BeginTilePick(prompt, (wx, wy) =>
            {
                onPicked(wx, wy);
                if (_returnNavAfterPick != null)
                {
                    _returnNavAfterPick.IsChecked = true;
                    _returnNavAfterPick = null;
                }
            }, () =>
            {
                if (_returnNavAfterPick != null)
                {
                    _returnNavAfterPick.IsChecked = true;
                    _returnNavAfterPick = null;
                }
            });
        };
        _session.RawInspectRequested += target =>
        {
            NavRaw.IsChecked = true;
            _rawView.InspectTarget(target);
        };
        _session.OpenFileRequested += path => { _ = OpenPath(path); };
        _session.SaveChanged += UpdateLiveCounters;
        _session.DataMutated += UpdateLiveCounters;
        _session.DirtyChanged += UpdateDirtyIndicator;

        Loaded += OnLoaded;
    }

    private RadioButton GetActiveNavButton()
    {
        if (NavDuplicants.IsChecked == true) return NavDuplicants;
        if (NavSpawner.IsChecked == true) return NavSpawner;
        if (NavResources.IsChecked == true) return NavResources;
        if (NavSchedules.IsChecked == true) return NavSchedules;
        if (NavWorld.IsChecked == true) return NavWorld;
        if (NavGeysers.IsChecked == true) return NavGeysers;
        if (NavHistory.IsChecked == true) return NavHistory;
        if (NavRaw.IsChecked == true) return NavRaw;
        if (NavCatalog.IsChecked == true) return NavCatalog;
        return NavMap;
    }

    private void UpdateDirtyIndicator()
    {
        bool dirty = _session.IsDirty;
        UnsavedBadge.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        Title = dirty ? $"* {_baseTitle}" : _baseTitle;
    }

    private void UpdateLiveCounters()
    {
        ColonySave? save = _session.Save;
        if (save == null)
        {
            NavDuplicants.Content = "Duplicants";
            NavSchedules.Content = "Schedules";
            NavGeysers.Content = "Geysers & Vents";
            ColonySummary.Text = "";
            return;
        }

        int dupes = OniSave.Studio.DuplicantService.GetDuplicants(save).Count;
        int schedules = OniSave.Studio.ScheduleService.GetSchedules(save).Count;
        int geysers = OniSave.Studio.GeyserService.GetGeysers(save, _session.Catalog).Count;
        int objects = save.Body.Groups.Sum(g => g.Objects.Count);
        string baseName = save.HeaderString("baseName") ?? Path.GetFileNameWithoutExtension(_session.FilePath ?? "");
        string cycles = save.HeaderFields().FirstOrDefault(f => f.Name == "numberOfCycles").Text ?? "0";

        NavDuplicants.Content = $"Duplicants ({dupes})";
        NavSchedules.Content = $"Schedules ({schedules})";
        NavGeysers.Content = $"Geysers & Vents ({geysers})";
        ColonySummary.Text = $"{baseName}  •  Cycle {cycles}  •  {dupes} Duplicants  •  {geysers} Geysers  •  {objects:N0} objects  •  Build {save.BuildVersion}";
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (StudioSettings.ResolveInstall() == null)
        {
            var dlg = new SettingsDialog(this, "Could not auto-detect Oxygen Not Included. Please select your ONI install folder so Oni Studio can load your game's catalog and HD textures.");
            dlg.ShowDialog();
        }

        var progress = new Progress<string>(text => _session.ReportStatus(text));
        try
        {
            await Task.Run(() => FirstRun.Ensure(progress));
        }
        catch (Exception ex)
        {
            _session.ReportStatus(ex.InnerException?.Message ?? ex.Message, isError: true);
        }

        IReadOnlyList<ColonyFile> files = await Task.Run(ColonyFiles.Discover);
        BindColonies(files, null);
        ColonyFile? newest = files.FirstOrDefault();
        if (newest == null)
        {
            _session.ReportStatus("Click Open to load any .sav file.");
            return;
        }

        await OpenPath(newest.Path);
    }

    private async void SettingsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsDialog(this);
        if (dlg.ShowDialog() == true && dlg.RescanRequested)
        {
            var progress = new Progress<string>(text => _session.ReportStatus(text));
            try
            {
                await Task.Run(() => FirstRun.ResetAndRescan(progress));
                if (_save != null)
                {
                    _session.Bind(_save, _session.World, _path);
                }
            }
            catch (Exception ex)
            {
                _session.ReportStatus(ex.InnerException?.Message ?? ex.Message, isError: true);
            }
        }
    }

    private bool ConfirmDiscardOrSave(string actionDescription)
    {
        if (!_session.IsDirty || _save == null || _path == null) return true;
        MessageBoxResult res = MessageBox.Show(
            this,
            $"You have unsaved edits to '{Path.GetFileName(_path)}'.\n\nSave before {actionDescription}?",
            "Unsaved Changes",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning);

        if (res == MessageBoxResult.Cancel) return false;
        if (res == MessageBoxResult.Yes)
        {
            string target = ResolveQuickSavePath(_path);
            StudioSettings.CreateAutoBackup(target);
            File.WriteAllBytes(target, _save.Write());
            _path = target;
            _session.ClearDirty();
        }

        return true;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscardOrSave("closing Oni Studio"))
        {
            e.Cancel = true;
        }
    }

    private string ResolveQuickSavePath(string currentPath)
    {
        if (_protect != null && PathsEqual(currentPath, _protect) && !currentPath.EndsWith(".edited.sav", StringComparison.OrdinalIgnoreCase))
        {
            string folder = Path.GetDirectoryName(currentPath) ?? "";
            return Path.Combine(folder, Path.GetFileNameWithoutExtension(currentPath) + ".edited.sav");
        }

        return currentPath;
    }

    private void NavChanged(object sender, RoutedEventArgs e)
    {
        if (WorkspaceHost == null || _mapView == null) return;
        if (ReferenceEquals(sender, NavMap)) WorkspaceHost.Content = _mapView;
        else if (ReferenceEquals(sender, NavDuplicants)) WorkspaceHost.Content = _duplicantsView;
        else if (ReferenceEquals(sender, NavSpawner)) WorkspaceHost.Content = _spawnerView;
        else if (ReferenceEquals(sender, NavResources)) WorkspaceHost.Content = _resourcesView;
        else if (ReferenceEquals(sender, NavSchedules)) WorkspaceHost.Content = _schedulesView;
        else if (ReferenceEquals(sender, NavWorld)) WorkspaceHost.Content = _worldView;
        else if (ReferenceEquals(sender, NavGeysers)) WorkspaceHost.Content = _geysersView;
        else if (ReferenceEquals(sender, NavHistory)) WorkspaceHost.Content = _historyView;
        else if (ReferenceEquals(sender, NavRaw)) WorkspaceHost.Content = _rawView;
        else if (ReferenceEquals(sender, NavCatalog)) { WorkspaceHost.Content = _catalogView; _catalogView.Refresh(); }
    }

    private void ToggleThemeClick(object sender, RoutedEventArgs e)
    {
        bool nextDark = !ThemeManager.IsDark;
        ThemeManager.Apply(nextDark);
        ThemeButton.Content = nextDark ? "Light Theme" : "Dark Theme";
        StudioSettings.Current.DarkTheme = nextDark;
        StudioSettings.Current.Save();
    }

    private async void ColonyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingColonies || _opening || ColonyPicker.SelectedItem is not ColonyFile file) return;
        if (_path != null && PathsEqual(file.Path, _path)) return;
        if (!ConfirmDiscardOrSave("switching colonies"))
        {
            BindColonies(_colonies, _path);
            return;
        }

        await OpenPath(file.Path);
    }

    private void WorldChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingWorlds || _save == null || WorldPicker.SelectedItem is not WorldChoice choice) return;
        _session.Bind(_save, choice.World, _path);
    }

    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Oxygen Not Included save|*.sav", Title = "Open colony" };
        if (_path != null) dialog.InitialDirectory = Path.GetDirectoryName(_path);
        if (dialog.ShowDialog(this) == true) await OpenPath(dialog.FileName);
    }

    private async void QuickSaveClick(object sender, RoutedEventArgs e)
    {
        if (_save == null || _path == null) return;
        string chosen = ResolveQuickSavePath(_path);

        ColonySave save = _save;
        _session.ReportStatus("Creating backup & saving…");
        try
        {
            string? backup = await Task.Run(() =>
            {
                string? b = StudioSettings.CreateAutoBackup(chosen);
                File.WriteAllBytes(chosen, save.Write());
                return b;
            });
            _path = chosen;
            _session.ClearDirty();
            Remember(chosen);
            _session.ReportStatus(backup != null
                ? $"Saved to {Path.GetFileName(chosen)} (backup created)."
                : "Saved cleanly to " + chosen);
        }
        catch (Exception ex)
        {
            _session.ReportStatus(ex.InnerException?.Message ?? ex.Message, isError: true);
        }
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (_save == null || _path == null) return;
        var dialog = new SaveFileDialog
        {
            Filter = "Oxygen Not Included save|*.sav",
            Title = "Save colony as",
            InitialDirectory = Path.GetDirectoryName(_protect ?? _path) ?? "",
            FileName = Path.GetFileNameWithoutExtension(_path) + ".edited.sav",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;

        string chosen = Path.GetFullPath(dialog.FileName);
        if (_protect != null && PathsEqual(chosen, _protect))
        {
            if (MessageBox.Show(this, "Overwrite the original save file you opened?", "Confirm Overwrite", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }
        }

        ColonySave save = _save;
        _session.ReportStatus("Saving…");
        try
        {
            await Task.Run(() =>
            {
                StudioSettings.CreateAutoBackup(chosen);
                File.WriteAllBytes(chosen, save.Write());
            });
            _path = chosen;
            _session.ClearDirty();
            Remember(chosen);
            _session.ReportStatus("Saved " + chosen);
        }
        catch (Exception ex)
        {
            _session.ReportStatus(ex.InnerException?.Message ?? ex.Message, isError: true);
        }
    }

    private async void NewClick(object sender, RoutedEventArgs e)
    {
        if (_save == null || _path == null) return;
        string folder = Path.GetDirectoryName(_path) ?? "";
        string stem = Path.GetFileNameWithoutExtension(_path);
        string chosen = Path.Combine(folder, $"{stem} Copy.sav");
        int n = 2;
        while (File.Exists(chosen)) chosen = Path.Combine(folder, $"{stem} Copy {n++}.sav");

        ColonySave save = _save;
        _session.ReportStatus("Creating copy…");
        try
        {
            await Task.Run(() => File.WriteAllBytes(chosen, save.Write()));
            _path = chosen;
            _protect = null;
            Remember(chosen);
            _session.ReportStatus("Created " + chosen);
        }
        catch (Exception ex)
        {
            _session.ReportStatus(ex.InnerException?.Message ?? ex.Message, isError: true);
        }
    }

    private async Task OpenPath(string path)
    {
        if (_opening) return;
        _opening = true;
        _session.ReportStatus("Loading " + Path.GetFileName(path) + "…");
        try
        {
            ColonySave loaded = await Task.Run(() => ColonySave.Load(path));
            _save = loaded;
            _path = Path.GetFullPath(path);
            _protect = _path;
            Remember(_path);

            List<ColonyWorld> worlds = ColonyWorlds.Read(loaded);
            _fillingWorlds = true;
            WorldPicker.ItemsSource = worlds.Select(w => new WorldChoice(w, $"{w.Name} ({w.Width}×{w.Height})")).ToList();
            WorldChoice? startWorld = (WorldPicker.ItemsSource as List<WorldChoice>)?.FirstOrDefault(w => w.World.Start)
                ?? (WorldPicker.ItemsSource as List<WorldChoice>)?.FirstOrDefault();
            WorldPicker.SelectedItem = startWorld;
            _fillingWorlds = false;

            _session.Bind(loaded, startWorld?.World, _path);

            string baseName = loaded.HeaderString("baseName") ?? Path.GetFileNameWithoutExtension(path);
            ColonySummary.Text = $"{baseName}  •  Build {loaded.BuildVersion}  •  {loaded.Body.Groups.Sum(g => g.Objects.Count):N0} objects";
            DlcBadge.Text = _session.ActiveDlcs.Count == 0
                ? "Base Game"
                : "DLCs: " + string.Join(", ", _session.ActiveDlcs.OrderBy(d => d));
            _baseTitle = $"{baseName} — Oni Studio";
            Title = _baseTitle;
            UpdateDirtyIndicator();
            _session.ReportStatus("Loaded " + Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            _session.ReportStatus(ex.InnerException?.Message ?? ex.Message, isError: true);
        }
        finally
        {
            _opening = false;
        }
    }

    private void BindColonies(IReadOnlyList<ColonyFile> files, string? current)
    {
        _fillingColonies = true;
        _colonies = files.ToList();
        _session.SetHistory(_colonies);
        ColonyPicker.ItemsSource = _colonies;
        if (current != null)
        {
            ColonyPicker.SelectedItem = _colonies.FirstOrDefault(f => PathsEqual(f.Path, current));
        }

        _fillingColonies = false;
    }

    private void Remember(string path)
    {
        string full = Path.GetFullPath(path);
        var next = _colonies.Where(f => !PathsEqual(f.Path, full)).ToList();
        next.Insert(0, ColonyFiles.Describe(full));
        BindColonies(next, full);
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (e.Key == Key.S)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) SaveClick(this, new RoutedEventArgs());
            else QuickSaveClick(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.O) { OpenClick(this, new RoutedEventArgs()); e.Handled = true; }
        else if (e.Key == Key.N) { NewClick(this, new RoutedEventArgs()); e.Handled = true; }
    }

    private sealed record WorldChoice(ColonyWorld World, string Label)
    {
        public override string ToString() => Label;
    }
}
