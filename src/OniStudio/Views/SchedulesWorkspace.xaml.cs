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

    public SchedulesWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        _session.SaveChanged += Refresh;
        _session.DataMutated += Refresh;
    }

    public void Refresh()
    {
        RootPanel.Children.Clear();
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

        // 1. Shift Staggerer & Priority Optimizer
        var actionWrap = new WrapPanel();
        void AddStagger(string label, int shifts, bool marathon, string tip, bool accent = false)
        {
            var btn = new Button { Content = label, Margin = new Thickness(0, 0, 8, 8), ToolTip = tip };
            if (accent) btn.Style = (Style)FindResource("AccentButton");
            btn.Click += (_, _) =>
            {
                int created = ScheduleService.StaggerSchedules(save, shifts, marathon);
                _session.NotifyMutated($"Rebuilt {created} staggered shifts for {allDupes.Count} Duplicants.");
            };
            actionWrap.Children.Add(btn);
        }

        AddStagger("Stagger 8 Shifts (3h Offset)", 8, false, "Evenly spreads work & bathroom breaks across 8 shifts (respects Early Bird & Night Owl).", accent: true);
        AddStagger("Stagger 12 Shifts (2h Offset)", 12, false, "12 evenly offset shifts.");
        AddStagger("Stagger 24 Shifts (1h Offset)", 24, false, "1 shift per hour around the clock.");
        AddStagger("Marathon 8 Shifts (20h Work)", 8, true, "High-output 20h work + 1h bath + 1h downtime + 2h sleep.");

        var optBtn = new Button { Content = "Auto-Optimize All Chore Priorities", Margin = new Thickness(0, 0, 8, 8) };
        optBtn.Click += (_, _) =>
        {
            int n = ScheduleService.AutoOptimizePriorities(save, _session.Catalog);
            _session.NotifyMutated($"Optimized chore priorities for {n} Duplicants.");
        };
        actionWrap.Children.Add(optBtn);

        var maxBtn = new Button { Content = "Set All Priorities = Very High", Margin = new Thickness(0, 0, 8, 8) };
        maxBtn.Click += (_, _) =>
        {
            ScheduleService.SetAllPriorities(save, _session.Catalog, 5);
            _session.NotifyMutated("Set all chore priorities to Very High.");
        };
        actionWrap.Children.Add(maxBtn);

        RootPanel.Children.Add(new SectionCard("Shift Staggerer & Priority Optimizer", "Respects Early Bird, Night Owl, and keeps Bionic schedules cleanly separated.", actionWrap));

        // 2. Interactive Paintable Timelines
        var paletteHeader = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var brushLbl = new TextBlock { Text = "Block Brush:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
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
            list.Children.Add(new ScheduleTimelineControl(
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
                    : null));
        }

        RootPanel.Children.Add(new SectionCard(
            $"Interactive Colony Schedules ({schedules.Count} shifts, {allDupes.Count} Duplicants)",
            "Pick a block brush above and click or drag across any 24-hour shift bar to paint blocks. Edit shift names or move Duplicants inline.",
            list,
            paletteHeader));
    }
}
