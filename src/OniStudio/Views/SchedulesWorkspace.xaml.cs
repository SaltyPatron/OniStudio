using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class SchedulesWorkspace : UserControl
{
    private readonly StudioSession _session;
    private string _activeBlockBrush = "Worktime";
    private ShiftPattern _pattern = ShiftPattern.Standard;
    private int _shiftCount = 8;
    private Expander? _tools;
    public event Action? PrioritiesRequested;
    public event Action? PrioritiesChanged;

    public SchedulesWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        _session.SaveChanged += Refresh;
        _session.DataMutated += Refresh;
    }

    private readonly List<(ScheduleSummary Shift, ScheduleTimelineControl Row)> _rows = [];

    private void FindShifts(object sender, TextChangedEventArgs e) => FilterShifts();

    public void OpenBuilder(int suggestedShifts)
    {
        if (_tools == null) return;
        _shiftCount = suggestedShifts;
        Refresh();
        if (_tools != null) _tools.IsExpanded = true;
        TimelineScroll.ScrollToTop();
    }

    private void UpdateAlarms()
    {
        int supported = 0, on = 0;
        foreach (var (shift, row) in _rows)
        {
            row.AlarmToggle.IsChecked = shift.AlarmEnabled;
            if (!shift.AlarmEnabled.HasValue) continue;
            supported++;
            if (shift.AlarmEnabled.Value) on++;
        }
        AlarmCount.Text = $"Shift alarms · {on} of {supported} on" +
            (supported < _rows.Count ? $" · {_rows.Count - supported} unavailable" : "");
        MuteAlarms.IsEnabled = on > 0;
        EnableAlarms.IsEnabled = on < supported;
    }

    private void MuteAll(object sender, RoutedEventArgs e) => SetAllAlarms(false);
    private void EnableAll(object sender, RoutedEventArgs e) => SetAllAlarms(true);

    private void SetAllAlarms(bool enabled)
    {
        if (_session.Save is not { } save) return;
        int changed = ScheduleService.SetAllScheduleAlarms(save, enabled);
        if (changed > 0) _session.MarkDirty();
        UpdateAlarms();
        _session.ReportStatus($"{(enabled ? "Enabled" : "Muted")} {changed} shift alarm{(changed == 1 ? "" : "s")}.");
    }

    private void FilterShifts()
    {
        string query = ShiftQuery.Text.Trim();
        int count = 0;
        foreach (var (shift, row) in _rows)
        {
            bool match = shift.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || shift.AssignedDuplicantNames.Any(name => name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
            row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match) count++;
        }
        ShiftCount.Text = count == 0 ? "No matching shifts" : $"{count} of {_rows.Count} shifts";
    }

    public void Refresh()
    {
        RootPanel.Children.Clear();
        Palette.Children.Clear();
        ShiftCount.Text = "";
        _rows.Clear();
        _tools = null;
        AlarmBar.Visibility = _session.Save == null ? Visibility.Collapsed : Visibility.Visible;
        if (_session.Save == null)
        {
            var empty = new TextBlock { Text = "Open a save file to manage schedules and priorities." };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            RootPanel.Children.Add(empty);
            return;
        }

        ColonySave save = _session.Save;
        List<ScheduleSummary> schedules = ScheduleService.GetSchedules(save);
        List<(int InstanceId, string Name)> allDupes = DuplicantService.GetDuplicants(save)
            .Select(d => (SaveContext.GetInstanceId(d), DuplicantService.GetName(d)))
            .Where(x => x.Item1 > 0)
            .OrderBy(x => x.Item2, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var tools = new StackPanel();
        var build = new WrapPanel();
        var pattern = new ComboBox { Width = 342, Margin = new Thickness(0, 0, 10, 6) };
        void Choice(ShiftPattern value, string label)
        {
            var option = new ComboBoxItem { Content = label, Tag = value };
            pattern.Items.Add(option);
            if (value == _pattern) pattern.SelectedItem = option;
        }
        Choice(ShiftPattern.Standard, "Standard · 18 work → 2 break → 3 sleep → 1 bath");
        Choice(ShiftPattern.Marathon, "Marathon · 20 work → 1 break → 2 sleep → 1 bath");
        Choice(ShiftPattern.SleepThenBreak, "Sleep first · 20 work → 2 sleep → 2 break");
        build.Children.Add(pattern);
        var count = new ComboBox { Width = 70, ItemsSource = Enumerable.Range(1, 24),
            SelectedItem = _shiftCount, Margin = new Thickness(0, 0, 12, 6), ToolTip = "Number of staggered shifts" };
        build.Children.Add(new TextBlock { Text = "Shifts", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) });
        build.Children.Add(count);
        var apply = new Button { Content = "Rebuild shifts", Style = (Style)FindResource("AccentButton"),
            Margin = new Thickness(0, 0, 0, 6), IsEnabled = allDupes.Count > 0 && schedules.Count > 0 };
        build.Children.Add(apply);
        tools.Children.Add(build);

        var preview = new System.Windows.Controls.Primitives.UniformGrid { Columns = 24, Margin = new Thickness(0, 3, 0, 6) };
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        void Preview()
        {
            preview.Children.Clear();
            for (int hour = 0; hour < 24; hour++)
            {
                string group = ScheduleService.ShiftBlock(_pattern, hour);
                preview.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 2, 0),
                    Background = ScheduleTimelineControl.BrushFor(group), Height = 20,
                    Child = new TextBlock { Text = hour.ToString("00"), FontSize = 10, Foreground = Brushes.Black,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    ToolTip = $"First shift · {hour:D2}:00 · {ScheduleTimelineControl.FriendlyName(group)}"
                });
            }
            hint.Text = "First shift shown. Replaces daily shifts and reassigns crew. New alarms are off. " +
                "Downtime still permits work. Bedtime can interrupt a job, but sleep may continue into the break.";
        }
        pattern.SelectionChanged += (_, _) =>
        {
            if (pattern.SelectedItem is ComboBoxItem { Tag: ShiftPattern value }) { _pattern = value; Preview(); }
        };
        count.SelectionChanged += (_, _) => { if (count.SelectedItem is int value) _shiftCount = value; };
        Preview();
        tools.Children.Add(preview);
        tools.Children.Add(hint);
        apply.Click += (_, _) =>
        {
            int created = ScheduleService.StaggerSchedules(save, _shiftCount, _pattern);
            if (created == 0) { _session.ReportStatus("Unable to build shifts from this save.", true); return; }
            ShiftQuery.Clear();
            _session.NotifyMutated($"Created {created} staggered shifts with alarms off.");
        };

        var actionWrap = new WrapPanel();
        var personal = new Button { Content = "Individual priorities", Margin = new Thickness(0, 0, 8, 8), IsEnabled = allDupes.Count > 0 };
        personal.Click += (_, _) => PrioritiesRequested?.Invoke();
        actionWrap.Children.Add(personal);
        var optBtn = new Button { Content = "Apply automatic work priorities", ToolTip = "Uses interests and trained attributes across the colony. Skips disabled work, trait restrictions and Recreation.", Margin = new Thickness(0, 0, 8, 8) };
        optBtn.Click += (_, _) =>
        {
            int n = ScheduleService.AutoOptimizePriorities(save, _session.Catalog);
            PrioritiesChanged?.Invoke();
            _session.NotifyMutated($"Optimized chore priorities for {n} Duplicants.");
        };
        actionWrap.Children.Add(optBtn);

        var maxBtn = new Button { Content = "All work → Very High", ToolTip = "Includes disabled work. Leaves Recreation unchanged.", Margin = new Thickness(0, 0, 8, 8) };
        maxBtn.Click += (_, _) =>
        {
            ScheduleService.SetAllPriorities(save, _session.Catalog, 5);
            PrioritiesChanged?.Invoke();
            _session.NotifyMutated("Set all work priorities to Very High.");
        };
        actionWrap.Children.Add(maxBtn);

        tools.Children.Add(actionWrap);
        var builder = new SectionCard("Shift and priority tools", null, tools, collapsed: true);
        _tools = (Expander)builder.Child;
        RootPanel.Children.Add(builder);

        // 2. Interactive Paintable Timelines
        var paletteHeader = Palette;
        var brushLbl = new TextBlock { Text = "Paint", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        brushLbl.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        paletteHeader.Children.Add(brushLbl);

        (string GroupId, string Label)[] brushes =
        [
            ("Worktime", "Work"),
            ("Hygene", "Bathtime"),
            ("Recreation", "Downtime"),
            ("Sleep", "Bedtime"),
        ];
        foreach ((string gid, string lbl) in brushes)
        {
            string captured = gid;
            var swatch = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(2),
                Background = ScheduleTimelineControl.BrushFor(gid),
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(swatch);
            content.Children.Add(new TextBlock { Text = lbl, VerticalAlignment = VerticalAlignment.Center });
            var rb = new RadioButton
            {
                Content = content,
                GroupName = "ScheduleBlockBrush",
                IsChecked = _activeBlockBrush == gid,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            rb.Checked += (_, _) => _activeBlockBrush = captured;
            paletteHeader.Children.Add(rb);
        }

        var addShiftBtn = new Button { Content = "+ New Shift", Style = (Style)FindResource("AccentButton"), Padding = new Thickness(10, 3, 10, 3) };
        addShiftBtn.Click += (_, _) =>
        {
            if (ScheduleService.CreateSchedule(save, $"Shift {schedules.Count + 1}"))
            {
                _session.NotifyMutated($"Created Shift {schedules.Count + 1}.");
            }
        };
        paletteHeader.Children.Add(addShiftBtn);

        var list = new StackPanel();
        foreach (ScheduleSummary s in schedules)
        {
            ScheduleSummary captured = s;
            var timeline = new ScheduleTimelineControl(
                captured,
                () => _activeBlockBrush,
                (hour, group) =>
                {
                    ScheduleService.SetScheduleBlock(captured.RawSchedule, hour, group);
                    _session.MarkDirty();
                },
                newName =>
                {
                    ScheduleService.RenameSchedule(captured.RawSchedule, newName);
                    _session.NotifyMutated($"Renamed shift to '{newName}'.");
                },
                allDupes,
                dupeId =>
                {
                    ScheduleService.AssignDuplicantToSchedule(save, captured.RawSchedule, dupeId);
                    _session.NotifyMutated($"Assigned Duplicant to '{captured.Name}'.");
                },
                schedules.Count > 1
                    ? () =>
                    {
                        if (ScheduleService.DeleteSchedule(save, captured.RawSchedule))
                        {
                            _session.NotifyMutated($"Deleted shift '{captured.Name}'.");
                        }
                    }
                    : null,
                enabled =>
                {
                    if (ScheduleService.SetScheduleAlarm(captured.RawSchedule, enabled)) _session.MarkDirty();
                    UpdateAlarms();
                });
            _rows.Add((s, timeline));
            list.Children.Add(timeline);
        }

        RootPanel.Children.Add(new SectionCard(
            $"Daily schedules · {allDupes.Count} duplicants",
            "Drag to paint. Each row represents one cycle. Alarm only changes the shift sound.",
            list));
        FilterShifts();
        UpdateAlarms();
    }
}
