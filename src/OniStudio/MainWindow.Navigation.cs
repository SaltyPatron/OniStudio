using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using OniStudio.Themes;

namespace OniStudio;

public partial class MainWindow
{
    private readonly Stack<RadioButton> _back = new(), _forward = new();
    private RadioButton? _activeNav;
    private bool _travelling;
    private bool? _compactOverride;

    private void InitializeNavigation()
    {
        _activeNav = NavOverview;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SizeChanged += (_, _) => ApplyRailWidth();
        ApplyRailWidth();
        UpdateDirtyIndicator();
    }

    private void SetThemeAction()
    {
        ThemeButton.Content = ThemeManager.IsDark ? "\uE706" : "\uE708";
        string title = ThemeManager.IsDark ? "Use light theme" : "Use dark theme";
        ThemeButton.ToolTip = title;
        AutomationProperties.SetName(ThemeButton, title);
    }

    private void ApplyRailWidth()
    {
        bool narrow = (ActualWidth > 0 ? ActualWidth : Width) < 1260;
        bool compact = _compactOverride ?? narrow;
        Navigation.Width = compact ? 62 : 202;
        NavStack.Tag = compact ? "compact" : "";
        Wordmark.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Utilities.Orientation = compact ? Orientation.Vertical : Orientation.Horizontal;
        DlcBadge.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        WorkshopLabel.Visibility = WorkshopCount.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ThemeButton.Margin = compact ? new Thickness(0, 4, 0, 4) : new Thickness(6, 0, 6, 0);
        RailButton.ToolTip = (compact ? "Expand" : "Collapse") + " navigation (Ctrl+B)";
    }

    private void CollapseClick(object sender, RoutedEventArgs e)
    {
        _compactOverride = NavStack.Tag as string != "compact";
        ApplyRailWidth();
    }

    private void TrackNavigation(RadioButton next)
    {
        if (!_travelling && _activeNav != null && _activeNav != next)
        {
            _back.Push(_activeNav);
            _forward.Clear();
        }
        _activeNav = next;
        UpdateArrows();
    }

    private void ResetNavigation()
    {
        _back.Clear();
        _forward.Clear();
        _returnNavAfterPick = null;
        _mapView.EndTilePick();
        UpdateArrows();
    }

    private void UpdateArrows()
    {
        Back.IsEnabled = _back.Count > 0;
        Forward.IsEnabled = _forward.Count > 0;
        Back.ToolTip = _back.TryPeek(out var prev) ? $"Back to {prev.Content} (Alt+Left)" : "Previous workspace";
        Forward.ToolTip = _forward.TryPeek(out var next) ? $"Forward to {next.Content} (Alt+Right)" : "Next workspace";
    }

    private void Travel(Stack<RadioButton> source, Stack<RadioButton> other)
    {
        if (!source.TryPop(out var next)) return;
        other.Push(GetActiveNavButton());
        _travelling = true;
        try { next.IsChecked = true; }
        finally { _travelling = false; }
    }

    private void BackClick(object sender, RoutedEventArgs e) => Travel(_back, _forward);
    private void ForwardClick(object sender, RoutedEventArgs e) => Travel(_forward, _back);

    private bool HandleNavigationKey(KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.F4 && _activeNav == NavMap && Keyboard.Modifiers == ModifierKeys.None)
        {
            _mapView.TogglePanel(this, e);
            return true;
        }
        if (key == Key.F1) { ShortcutsClick(this, e); return true; }
        if (key == Key.B && Keyboard.Modifiers == ModifierKeys.Control) { CollapseClick(this, e); return true; }
        if (Keyboard.Modifiers == ModifierKeys.Alt)
        {
            if (key == Key.Left) BackClick(this, e);
            else if (key == Key.Right) ForwardClick(this, e);
            else if (key == Key.Home) NavOverview.IsChecked = true;
            else return false;
            return true;
        }
        if (key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (_activeNav == NavSpawner) _spawnerView.SearchBox.Focus();
            else if (_activeNav == NavDuplicants) _duplicantsView.RosterSearch.Focus();
            else if (_activeNav == NavResources) { _resourcesView.TabItems.IsSelected = true; _resourcesView.ItemQuery.Focus(); }
            else if (_activeNav == NavCatalog) _catalogView.QueryBox.Focus();
            else if (_activeNav == NavRaw) _rawView.FilterBox.Focus();
            else if (_activeNav == NavGeysers) _geysersView.Query.Focus();
            else if (_activeNav == NavSchedules) _schedulesView.ShiftQuery.Focus();
            else if (_activeNav == NavWorld) { _worldView.Sections.Focus(); _worldView.Sections.IsDropDownOpen = true; }
            else if (_activeNav == NavMap && _mapView.BlueprintSearchBox.IsVisible) _mapView.BlueprintSearchBox.Focus();
            else if (_activeNav == NavHistory) _historyView.DiffFilterBox.Focus();
            else FindClick(this, e);
            if (Keyboard.FocusedElement is TextBox query) query.SelectAll();
            return true;
        }
        return false;
    }
}
