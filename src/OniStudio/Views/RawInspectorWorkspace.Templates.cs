using System.Windows;
using System.Windows.Controls;
using OniSave.Format;
using OniSave.Host;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class RawInspectorWorkspace
{
    private void AddBlank(Action<KValue[]> add, params TypeNode[] types)
    {
        if (_session.Save == null) return;
        try
        {
            var directory = _session.Save.Templates;
            int before = directory.Templates.Count;
            add(TemplateLibrary.CreateValues(directory, types));
            _session.MarkDirty();
            _session.ReportStatus($"Added blank entry. Imported {directory.Templates.Count - before} missing templates from ONI.");
            RenderTop();
        }
        catch (Exception ex) { _session.ReportStatus(ex.GetBaseException().Message, true); }
    }

    private void RenderTemplates(TemplateDirectory directory)
    {
        TitleBlock.Text = "Serialization templates";
        var inventory = TemplateLibrary.Inspect(directory);
        var body = new StackPanel();
        var search = new TextBox { ToolTip = "Find a type, saved member or referring field" };
        var missing = new CheckBox { Content = "Only referenced types missing from this save", Margin = new Thickness(0, 8, 0, 8) };
        var list = new ListBox { Height = 165, DisplayMemberPath = "Name" };
        var details = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        void Filter()
        {
            bool Match(string s) => s.Contains(search.Text, StringComparison.OrdinalIgnoreCase);
            list.ItemsSource = inventory.Where(t => (missing.IsChecked != true || t.Saved == null) &&
                (Match(t.Name) || t.UsedBy.Any(Match) || t.Saved?.Members.Any(m => Match(m.Name)) == true)).ToList();
            list.SelectedIndex = list.Items.Count == 0 ? -1 : 0;
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not TemplateLibrary.Reference entry) { details.Text = "No matching templates."; return; }
            var lines = new List<string> { entry.Name, entry.Saved == null ? "Absent from this save" : $"{entry.Saved.Members.Count} saved members" };
            if (entry.UsedBy.Count != 0) lines.Add("Referenced by " + string.Join(", ", entry.UsedBy));
            ObjectTemplate? installed = null;
            try { installed = TemplateLibrary.ReadInstalled(entry.Name); }
            catch (Exception ex) { lines.Add(ex.GetBaseException().Message); }
            static string Describe(TemplateMember m) => $"{m.Name} · {m.Type.Describe()}";
            var saved = entry.Saved?.Members.Select(Describe).ToHashSet() ?? [];
            var local = installed?.Members.Select(Describe).ToHashSet() ?? [];
            lines.Add("");
            foreach (string m in saved.Union(local))
                lines.Add(!saved.Contains(m) ? $"Installed only   {m}" : installed == null ? $"Saved   {m}" :
                    local.Contains(m) ? $"Both   {m}" : $"Save only   {m}");
            details.Text = string.Join("\n", lines);
        };
        search.TextChanged += (_, _) => Filter();
        missing.Click += (_, _) => Filter();
        body.Children.Add(search);
        body.Children.Add(missing);
        body.Children.Add(list);
        body.Children.Add(details);
        Filter();
        FieldsPanel.Children.Add(new SectionCard($"{directory.Templates.Count} saved · {inventory.Count(row => row.Saved == null)} referenced but absent",
            "Read-only comparison with the installed serializer. Adding a list or dictionary entry imports missing types on demand. A template alone cannot activate a component.", body));
    }
}
