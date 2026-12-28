using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class GeysersWorkspace
{
    private void AddLayoutControls(ColonySave save)
    {
        if (_session.World is not { } world) return;
        var solids = _session.Elements.Members.Where(m => m.Kind == "Solid").OrderBy(m => _session.Catalog.LabelOf(m.Name))
            .Select(m => new PickOption(_session.Catalog.DisplayOf(m.Name), "Solid", m.Name)).ToList();
        ComboBox Material(string keep)
        {
            var options = solids.Prepend(new PickOption(keep, "", "")).ToList();
            return new ComboBox { Width = 185, ItemsSource = options, DisplayMemberPath = "Display", SelectedIndex = 0, Margin = new Thickness(4) };
        }
        var floor = Material("Keep terrain");
        floor.ToolTip = "Choose a floor to excavate a 7 × 5 vacuum chamber above it for each geyser.";
        var wall = Material("Keep backwalls");
        wall.IsEnabled = _session.Grid?.HasBackwall == true;
        var spacing = new NumericField(7, 7, world.Width, false, "Minimum spacing", "tiles", 45);
        var row = new TextBox { Width = 65, ToolTip = "Absolute world Y. Leave blank to find a clear row.", Margin = new Thickness(4) };
        var create = new Button { Content = "Preview row…", Margin = new Thickness(4) };
        var controls = new WrapPanel();
        controls.Children.Add(spacing);
        controls.Children.Add(new TextBlock { Text = "Row Y", VerticalAlignment = VerticalAlignment.Center });
        controls.Children.Add(row);
        controls.Children.Add(floor);
        controls.Children.Add(wall);
        controls.Children.Add(create);
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "Optional floor excavates 7 × 5 vacuum bays. Original terrain at old locations and queued events stay in place. Saves a separate copy.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(controls);
        TopBar.Children.Add(new Expander { Header = $"Experimental · Align geysers on {world.Name} in a new copy", Content = panel, Margin = new Thickness(4) });

        create.Click += (_, _) =>
        {
            try
            {
                string? MaterialOf(ComboBox input) => input.SelectedIndex > 0 ? ((PickOption)input.SelectedItem).Value : null;
                int? y = string.IsNullOrWhiteSpace(row.Text) ? null : int.Parse(row.Text);
                var (copy, moves) = GeyserLayout.CreateCopy(save, world.Id, spacing.IntValue, MaterialOf(floor), MaterialOf(wall), y);
                string preview = string.Join("\n", moves.Select(m => $"{m.Type}   ({m.FromX}, {m.FromY}) → ({m.X}, {m.Y})"));
                if (MessageBox.Show($"{moves.Count} geysers on {world.Name}\n{preview}\n\nCheck clearances and containment in game. Save this copy?",
                    "Preview geyser row", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                var dialog = new SaveFileDialog { Filter = "ONI colony|*.sav", FileName = Path.GetFileNameWithoutExtension(_session.FilePath) + " Row.sav",
                    InitialDirectory = Path.GetDirectoryName(_session.FilePath), Title = "Create a new organized copy" };
                if (dialog.ShowDialog() != true) return;
                copy.SetHeaderString("originalSaveName", Path.GetFileName(dialog.FileName));
                SavePublication.Publish(copy, dialog.FileName, null, createOnly: true);
                _session.ReportStatus($"Saved a separate colony with {moves.Count} geysers at Y={moves[0].Y} in {dialog.FileName}.");
            }
            catch (Exception ex) { _session.ReportStatus($"Could not create the row. {ex.GetBaseException().Message}", true); }
        };
    }
}
