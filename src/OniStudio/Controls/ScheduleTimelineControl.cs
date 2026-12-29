using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OniSave.Studio;

namespace OniStudio.Controls;

/// <summary>
/// Interactive 24-hour shift timeline bar supporting click-and-drag block painting (Work, Bath, Downtime, Sleep),
/// inline shift renaming, Duplicant assignment, and shift deletion.
/// </summary>
public sealed class ScheduleTimelineControl : Border
{
    public CheckBox AlarmToggle { get; } = new() { Content = "Alarm", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0) };

    public ScheduleTimelineControl(
        ScheduleSummary schedule,
        Func<string> activeBrushGroup,
        Action<int, string> onBlockPainted,
        Action<string>? onRenamed = null,
        IReadOnlyList<(int InstanceId, string Name)>? allDuplicants = null,
        Action<int>? onAssignDuplicant = null,
        Action? onDelete = null,
        Action<bool>? onAlarmChanged = null)
    {
        SetResourceReference(BackgroundProperty, "App.Inset");
        SetResourceReference(BorderBrushProperty, "App.Line");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(12, 8, 12, 8);
        Margin = new Thickness(0, 0, 0, 6);

        var outer = new StackPanel();

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(225) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left: Editable name + Bionic badge
        var nameStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (onRenamed != null)
        {
            var nameBox = new TextBox
            {
                Text = schedule.Name,
                Width = schedule.IsBionic ? 145 : 200,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(6, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
            };
            nameBox.LostFocus += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(nameBox.Text) && nameBox.Text.Trim() != schedule.Name)
                {
                    onRenamed(nameBox.Text.Trim());
                }
            };
            nameStack.Children.Add(nameBox);
        }
        else
        {
            nameStack.Children.Add(new TextBlock
            {
                Text = schedule.Name,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        if (schedule.IsBionic)
        {
            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(42, 92, 130)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "BIONIC", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
            };
            nameStack.Children.Add(badge);
        }

        Grid.SetColumn(nameStack, 0);
        topRow.Children.Add(nameStack);

        // Middle: Interactive 24-hour paintable block strip
        var bar = new System.Windows.Controls.Primitives.UniformGrid
        {
            Columns = 24,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 14, 0),
        };
        for (int h = 0; h < schedule.Blocks.Count; h++)
        {
            int hour = h;
            string group = schedule.Blocks[h];
            string tip = (schedule.Blocks.Count > 24 ? $"Cycle {hour / 24 + 1} · " : "") + $"{hour % 24:D2}:00";
            var cell = new Border
            {
                Height = 22,
                Margin = new Thickness(0, 1, 2, 1),
                CornerRadius = new CornerRadius(3),
                Background = BrushFor(group),
                Child = new TextBlock { Text = hour % 6 == 0 ? (hour % 24).ToString("00") : "", FontSize = 10, FontWeight = FontWeights.Bold,
                    Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                Cursor = Cursors.Hand,
                ToolTip = $"{tip} · {FriendlyName(group)} (click or drag to paint)",
            };

            void PaintCell()
            {
                string next = activeBrushGroup();
                if (schedule.Blocks[hour] == next) return;
                onBlockPainted(hour, next);
                schedule.Blocks[hour] = next;
                cell.Background = BrushFor(next);
                cell.ToolTip = $"{tip} · {FriendlyName(next)} (click or drag to paint)";
            }

            cell.MouseLeftButtonDown += (_, e) =>
            {
                PaintCell();
                e.Handled = true;
            };
            cell.MouseEnter += (_, _) =>
            {
                if (Mouse.LeftButton == MouseButtonState.Pressed)
                {
                    PaintCell();
                }
            };

            bar.Children.Add(cell);
        }

        Grid.SetColumn(bar, 1);
        topRow.Children.Add(bar);

        // Right: Assign Duplicant picker + Delete button
        var rightDock = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) };
        if (onDelete != null)
        {
            var delBtn = new Button { Content = "Delete", Style = (Style)Application.Current.FindResource("DangerButton"), Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(6, 0, 0, 0) };
            delBtn.Click += (_, _) => onDelete();
            DockPanel.SetDock(delBtn, Dock.Right);
            rightDock.Children.Add(delBtn);
        }

        if (allDuplicants != null && allDuplicants.Count > 0 && onAssignDuplicant != null)
        {
            List<PickOption> assignOpts = allDuplicants
                .Where(d => !schedule.AssignedDuplicantNames.Contains(d.Name, StringComparer.Ordinal))
                .Select(d => new PickOption(d.Name, "Move to shift", d.InstanceId.ToString()))
                .ToList();
            if (assignOpts.Count > 0)
            {
                var assignPicker = new SearchablePicker(165)
                {
                    FontSize = 11,
                    Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = "Type to search & move a Duplicant onto this shift",
                };
                assignPicker.SetOptions(assignOpts);
                assignPicker.Text = "+ Move Duplicant…";
                assignPicker.OptionCommitted += opt =>
                {
                    if (int.TryParse(opt.Value, out int id) && id > 0)
                    {
                        onAssignDuplicant(id);
                    }
                };
                DockPanel.SetDock(assignPicker, Dock.Right);
                rightDock.Children.Add(assignPicker);
            }
        }

        AlarmToggle.IsChecked = schedule.AlarmEnabled;
        AlarmToggle.IsEnabled = schedule.AlarmEnabled.HasValue && onAlarmChanged != null;
        AlarmToggle.ToolTip = schedule.AlarmEnabled.HasValue
            ? "Play this shift's sound when entering or leaving a Work block. The timetable stays the same."
            : "This save has no alarm flag for this shift.";
        ToolTipService.SetShowOnDisabled(AlarmToggle, true);
        System.Windows.Automation.AutomationProperties.SetName(AlarmToggle, $"Alarm for {schedule.Name}");
        // UI Automation toggles the value without raising Click. Ignore model refreshes.
        void AlarmChanged(object sender, RoutedEventArgs e)
        {
            if (AlarmToggle.IsChecked is bool value && schedule.AlarmEnabled is bool saved && value != saved)
                onAlarmChanged?.Invoke(value);
        }
        AlarmToggle.Checked += AlarmChanged;
        AlarmToggle.Unchecked += AlarmChanged;
        DockPanel.SetDock(AlarmToggle, Dock.Right);
        rightDock.Children.Add(AlarmToggle);

        string assigned = schedule.AssignedDuplicantNames.Count == 0
            ? "No Duplicants assigned"
            : $"{schedule.AssignedDuplicantNames.Count} assigned: {string.Join(", ", schedule.AssignedDuplicantNames)}";
        var dupesText = new TextBlock
        {
            Text = assigned,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
        };
        dupesText.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        rightDock.Children.Add(dupesText);

        outer.Children.Add(topRow);
        outer.Children.Add(rightDock);
        Child = outer;
    }

    public static SolidColorBrush BrushFor(string group) => group switch
    {
        "Hygene" => new SolidColorBrush(Color.FromRgb(68, 178, 224)),
        "Recreation" => new SolidColorBrush(Color.FromRgb(84, 194, 114)),
        "Sleep" => new SolidColorBrush(Color.FromRgb(98, 108, 192)),
        "Worktime" => new SolidColorBrush(Color.FromRgb(224, 152, 68)),
        _ => Brushes.Gray,
    };

    public static string FriendlyName(string group) => group switch
    {
        "Hygene" => "Bathtime",
        "Recreation" => "Downtime",
        "Sleep" => "Bedtime",
        "Worktime" => "Work",
        _ => group,
    };
}
