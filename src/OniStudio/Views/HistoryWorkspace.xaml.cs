using System.IO;
using System.Windows;
using System.Windows.Controls;
using OniSave.Save;

namespace OniStudio.Views;

public partial class HistoryWorkspace : UserControl
{
    private readonly StudioSession _session;
    private List<ColonyLineage> _lineages = [];
    private IReadOnlyList<string> _currentLines = [];
    private string? _selectedPath;
    private int _ticket;

    public HistoryWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        _session.SaveChanged += Refresh;
        _session.FileSaved += Refresh;
    }

    public void Refresh()
    {
        LineageTree.Items.Clear();
        PreviewEditsBtn.IsEnabled = _session.Save != null && !string.IsNullOrEmpty(_session.FilePath) && File.Exists(_session.FilePath);
        _lineages = ColonyLineage.Group(_session.HistoryFiles).ToList();
        foreach (ColonyLineage lineage in _lineages)
        {
            var root = new TreeViewItem
            {
                Header = lineage.Heading,
                Tag = lineage,
                IsExpanded = true,
            };
            foreach (ColonyFile step in lineage.Steps)
            {
                root.Items.Add(new TreeViewItem { Header = ColonyLineage.StepLabel(step), Tag = step });
            }

            LineageTree.Items.Add(root);
        }
    }

    private void SetDiffLines(IReadOnlyList<string> lines)
    {
        _currentLines = lines;
        ApplyDiffFilter();
    }

    private void DiffFilterChanged(object sender, TextChangedEventArgs e) => ApplyDiffFilter();

    private void ApplyDiffFilter()
    {
        string q = DiffFilterBox?.Text.Trim() ?? "";
        DiffList.ItemsSource = string.IsNullOrEmpty(q)
            ? _currentLines
            : _currentLines.Where(l => l.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public void Review() => PreviewUnsavedClick(this, new RoutedEventArgs());

    private async void PreviewUnsavedClick(object sender, RoutedEventArgs e)
    {
        if (_session.Save == null || string.IsNullOrEmpty(_session.FilePath) || !File.Exists(_session.FilePath))
        {
            SetDiffLines(["No active save on disk to compare against."]);
            return;
        }

        string diskPath = _session.FilePath;
        var current = _session.Save;
        int ticket = ++_ticket;
        DiffTitle.Text = $"Unsaved Edits vs. {Path.GetFileName(diskPath)}";
        SetDiffLines(["Comparing in-memory edits against disk…"]);
        try
        {
            byte[] snapshot = current.Write();
            IReadOnlyList<string> lines = await Task.Run(() =>
            {
                var inMemory = ColonySave.Load(snapshot);
                ColonySave baseline = ColonySave.Load(diskPath);
                if (baseline.HeaderJson.AsSpan().SequenceEqual(inMemory.HeaderJson) &&
                    baseline.OriginalBody.AsSpan().SequenceEqual(inMemory.OriginalBody))
                    return (IReadOnlyList<string>)["Header and decompressed save body match the file on disk."];
                return ColonyDiff.Compare(baseline, inMemory).Prepend("Save data changed. This summary covers recognized fields.").ToList();
            });
            if (ticket == _ticket) SetDiffLines(lines);
        }
        catch (Exception ex)
        {
            if (ticket == _ticket) SetDiffLines([$"Diff error: {ex.Message}"]);
        }
    }

    private async void CompareCurrentClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_selectedPath) || _session.Save == null) return;
        string path = _selectedPath;
        ColonySave current = _session.Save;
        int ticket = ++_ticket;
        DiffTitle.Text = $"{Path.GetFileName(path)}  →  Current Open Save";
        SetDiffLines(["Comparing snapshot against current open save…"]);
        try
        {
            byte[] snapshot = current.Write();
            IReadOnlyList<string> lines = await Task.Run(() => ColonyDiff.Compare(ColonySave.Load(path), ColonySave.Load(snapshot)));
            if (ticket == _ticket) SetDiffLines(lines);
        }
        catch (Exception ex)
        {
            if (ticket == _ticket) SetDiffLines([$"Diff error: {ex.Message}"]);
        }
    }

    private async void SelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (LineageTree.SelectedItem is not TreeViewItem item) return;
        if (item.Tag is ColonyLineage lineage)
        {
            _selectedPath = null;
            OpenBtn.IsEnabled = false;
            CompareCurrentBtn.IsEnabled = false;
            DiffTitle.Text = lineage.Heading;
            SetDiffLines([lineage.Summary]);
            return;
        }

        if (item.Tag is not ColonyFile file) return;
        _selectedPath = file.Path;
        OpenBtn.IsEnabled = true;
        CompareCurrentBtn.IsEnabled = _session.Save != null;
        DiffTitle.Text = ColonyLineage.StepHeading(file);

        ColonyLineage? owner = _lineages.FirstOrDefault(l => l.Steps.Any(s => string.Equals(s.Path, file.Path, StringComparison.OrdinalIgnoreCase)));
        int idx = owner?.Steps.ToList().FindIndex(s => string.Equals(s.Path, file.Path, StringComparison.OrdinalIgnoreCase)) ?? -1;
        if (owner == null || idx <= 0)
        {
            SetDiffLines(["Earliest snapshot in this colony lineage."]);
            return;
        }

        ColonyFile prev = owner.Steps[idx - 1];
        int ticket = ++_ticket;
        SetDiffLines(["Comparing snapshots…"]);
        try
        {
            IReadOnlyList<string> lines = await Task.Run(() => ColonyDiff.Compare(ColonySave.Load(prev.Path), ColonySave.Load(file.Path)));
            if (ticket == _ticket) SetDiffLines(lines);
        }
        catch (Exception ex)
        {
            if (ticket == _ticket) SetDiffLines([$"Diff error: {ex.Message}"]);
        }
    }

    private void OpenClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_selectedPath)) _session.RequestOpenFile(_selectedPath);
    }
}
