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
    private bool _writing;
    private string _baseTitle = "Oni Studio";
    private RadioButton? _returnNavAfterPick;

    public MainWindow()
    {
        InitializeComponent();
        StudioSettings settings = StudioSettings.Load();
        ThemeManager.Apply(dark: settings.DarkTheme);
        SetThemeAction();

        _mapView = new MapWorkspace(_session);
        _duplicantsView = new DuplicantsWorkspace(_session);
        _spawnerView = new SpawnerWorkspace(_session);
        _resourcesView = new ResourcesWorkspace(_session);
        _spawnerView.InspectStacks += id =>
        {
            NavResources.IsChecked = true;
            _resourcesView.ShowStacks(id);
        };
        _resourcesView.SpawnMore += id =>
        {
            NavSpawner.IsChecked = true;
            _spawnerView.Browse("All", id);
        };
        _schedulesView = new SchedulesWorkspace(_session);
        _schedulesView.PrioritiesRequested += () =>
        {
            NavDuplicants.IsChecked = true;
            if (_duplicantsView.RosterList.Items.Count == 0) _duplicantsView.RosterSearch.Clear();
            _duplicantsView.TabPriorities.IsSelected = true;
        };
        _schedulesView.PrioritiesChanged += _duplicantsView.Refresh;
        _duplicantsView.ShiftBuilderRequested += shifts =>
        {
            NavSchedules.IsChecked = true;
            _schedulesView.OpenBuilder(shifts);
        };
        _worldView = new WorldWorkspace(_session);
        _geysersView = new GeysersWorkspace(_session);
        _historyView = new HistoryWorkspace(_session);
        _rawView = new RawInspectorWorkspace(_session);
        _catalogView = new CatalogWorkspace(_session);

        InitializeNavigation();
        ShowOverview();

        _session.StatusMessage += (msg, isError) =>
        {
            StatusText.Text = msg;
            StatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "App.Danger" : "App.Text");
        };
        _session.MapJumpRequested += (wx, wy) =>
        {
            if (WorldPicker.ItemsSource is List<WorldChoice> choices)
            {
                var destination = choices.FirstOrDefault(c =>
                    (uint)(wx - ColonyWorlds.WorldOriginX(c.World)) < c.World.Width &&
                    (uint)(wy - ColonyWorlds.WorldOriginY(c.World)) < c.World.Height);
                if (destination == null) { _session.ReportStatus("Location is outside the mapped asteroids.", true); return; }
                WorldPicker.SelectedItem = destination;
            }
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
        _session.FileSaved += () =>
        {
            UpdateDirtyIndicator();
            if (NavOverview.IsChecked == true) ShowOverview();
        };

        Loaded += OnLoaded;
    }

    private RadioButton GetActiveNavButton() => _activeNav ?? NavOverview;

    private void UpdateDirtyIndicator()
    {
        bool dirty = _session.IsDirty;
        UnsavedBadge.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = _save != null && _path != null;
        var target = _path == null ? null : ResolveQuickSavePath(_path);
        SaveButton.Content = _path != null && !PathsEqual(_path, target!) ? "Save copy" : "Save";
        SaveButton.ToolTip = target == null ? "Open a save first" : $"Ctrl+S   {target}";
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
        NavGeysers.Content = $"Geysers & vents ({geysers})";
        ColonySummary.Text = $"{baseName}   ·   Cycle {cycles}   ·   {dupes} duplicants   ·   {objects:N0} objects   ·   Build {save.BuildVersion}";
        if (NavOverview.IsChecked == true) ShowOverview();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (StudioSettings.ResolveInstall() == null)
        {
            var dlg = new SettingsDialog(this, "Could not auto-detect Oxygen Not Included. Please select your ONI install folder so Oni Studio can load your game's catalog and HD textures.");
            dlg.ShowDialog();
        }

        Activated += RefreshWorkshop;
        RefreshWorkshop(this, EventArgs.Empty);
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
        // Discovery can complete after the user has opened a save manually.
        if (_opening || _save != null) return;
        BindColonies(files, null);
        ColonyFile? newest = files.FirstOrDefault();
        if (newest == null)
        {
            _session.Bind(null, null, null);
            _session.ReportStatus("Open a .sav file or browse the game catalog.");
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
                _session.Bind(_save, _session.World, _path);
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
            try
            {
                string target = ResolveQuickSavePath(_path);
                Publish(_save, target, !PathsEqual(target, _path));
                Saved(target);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.GetBaseException().Message, "Could not save", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        return true;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_writing || _opening || !ConfirmDiscardOrSave("closing Oni Studio"))
        {
            e.Cancel = true;
        }
    }

    private string ResolveQuickSavePath(string currentPath)
    {
        if (_protect != null && PathsEqual(currentPath, _protect) && !currentPath.EndsWith(".edited.sav", StringComparison.OrdinalIgnoreCase))
        {
            string folder = Path.GetDirectoryName(currentPath) ?? "";
            string stem = Path.GetFileNameWithoutExtension(currentPath);
            string path = Path.Combine(folder, stem + ".edited.sav");
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{stem} {i}.edited.sav");
            return path;
        }

        return currentPath;
    }

    private void NavChanged(object sender, RoutedEventArgs e)
    {
        if (WorkspaceHost == null || _mapView == null || sender is not RadioButton nav) return;
        TrackNavigation(nav);
        if (!ReferenceEquals(sender, NavMap))
        {
            _mapView.EndTilePick();
            _returnNavAfterPick = null;
            _session.FlushPositions();
        }
        if (ReferenceEquals(sender, NavOverview)) ShowOverview();
        else if (ReferenceEquals(sender, NavMap)) WorkspaceHost.Content = _mapView;
        else if (ReferenceEquals(sender, NavDuplicants)) WorkspaceHost.Content = _duplicantsView;
        else if (ReferenceEquals(sender, NavSpawner)) WorkspaceHost.Content = _spawnerView;
        else if (ReferenceEquals(sender, NavResources)) WorkspaceHost.Content = _resourcesView;
        else if (ReferenceEquals(sender, NavSchedules)) WorkspaceHost.Content = _schedulesView;
        else if (ReferenceEquals(sender, NavWorld)) { WorkspaceHost.Content = _worldView; _worldView.Refresh(); }
        else if (ReferenceEquals(sender, NavGeysers)) WorkspaceHost.Content = _geysersView;
        else if (ReferenceEquals(sender, NavHistory)) WorkspaceHost.Content = _historyView;
        else if (ReferenceEquals(sender, NavRaw)) WorkspaceHost.Content = _rawView;
        else if (ReferenceEquals(sender, NavCatalog)) { WorkspaceHost.Content = _catalogView; _catalogView.Refresh(); }
    }

    private void ToggleThemeClick(object sender, RoutedEventArgs e)
    {
        bool nextDark = !ThemeManager.IsDark;
        ThemeManager.Apply(nextDark);
        SetThemeAction();
        StudioSettings.Current.DarkTheme = nextDark;
        StudioSettings.Current.Save();
    }

    private async void ColonyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingColonies || _opening || ColonyPicker.SelectedItem is not ColonyFile file) return;
        if (_path != null && PathsEqual(file.Path, _path)) return;
        if (_writing)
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

    private static string? Publish(ColonySave save, string path, bool createOnly)
    {
        var settings = StudioSettings.Current;
        return SavePublication.Publish(save, path, settings.AutoBackupOnSave ? StudioSettings.BackupsDirectory : null,
            settings.MaxBackups, createOnly);
    }

    private void Saved(string path)
    {
        _path = path;
        Remember(path);
        _session.Saved(path);
    }

    private async Task WriteAsync(string path, bool createOnly = false)
    {
        if (_save == null || _writing || _opening) return;
        _writing = true;
        IsEnabled = false;
        _session.ReportStatus("Validating and saving…");
        try
        {
            ColonySave current = _save;
            string? note = await Task.Run(() => Publish(current, path, createOnly));
            Saved(path);
            _session.ReportStatus($"Saved {path}. {note}");
        }
        catch (Exception ex)
        {
            _session.ReportStatus($"Save failed. {ex.GetBaseException().Message}", isError: true);
        }
        finally
        {
            _writing = false;
            IsEnabled = true;
        }
    }

    private async void QuickSaveClick(object sender, RoutedEventArgs e)
    {
        if (_path == null) return;
        string target = ResolveQuickSavePath(_path);
        await WriteAsync(target, createOnly: !PathsEqual(_path, target));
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

        await WriteAsync(chosen);
    }

    private async void NewClick(object sender, RoutedEventArgs e)
    {
        if (_save == null || _path == null) return;
        string folder = Path.GetDirectoryName(_path) ?? "";
        string stem = Path.GetFileNameWithoutExtension(_path);
        string chosen = Path.Combine(folder, $"{stem} Copy.sav");
        int n = 2;
        while (File.Exists(chosen)) chosen = Path.Combine(folder, $"{stem} Copy {n++}.sav");

        await WriteAsync(chosen, createOnly: true);
    }

    private async Task OpenPath(string path)
    {
        if (_opening || _writing) return;
        if (!ConfirmDiscardOrSave("opening another save"))
        {
            BindColonies(_colonies, _path);
            return;
        }
        _opening = true;
        IsEnabled = false;
        _session.ReportStatus("Loading " + Path.GetFileName(path) + "…");
        try
        {
            ColonySave loaded = await Task.Run(() => ColonySave.Load(path));
            ResetNavigation();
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
            DlcBadge.Text = _session.ActiveDlcs.Count == 0 ? "Base game" : $"{_session.ActiveDlcs.Count} active DLC";
            DlcBadge.ToolTip = string.Join("\n", _session.ActiveDlcs.Order());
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
            IsEnabled = true;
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
        if (_opening || _writing) return;
        if (Finder.IsVisible)
        {
            if (e.Key == Key.Escape) CloseFinder();
            else if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) FindClick(this, e);
            else if (e.Key == Key.Enter && e.OriginalSource is not Button) RunResult();
            else if (e.Key is Key.Up or Key.Down && FindResults.Items.Count != 0)
            {
                FindResults.SelectedIndex = Math.Clamp(FindResults.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, FindResults.Items.Count - 1);
                FindResults.ScrollIntoView(FindResults.SelectedItem);
            }
            else return;
            e.Handled = true;
            return;
        }
        if (HandleNavigationKey(e)) { e.Handled = true; return; }
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (e.Key == Key.K) { FindClick(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (e.Key == Key.D && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { ReviewClick(this, new RoutedEventArgs()); e.Handled = true; return; }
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
