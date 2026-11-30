using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OniStudio.Controls;

/// <summary>
/// True filter-as-you-type autocomplete dropdown over <see cref="PickOption"/> items.
/// Supports multi-token case-insensitive substring matching across Display, Value, and Category,
/// smart relevance ranking, cursor preservation, keyboard navigation, and Escape-to-revert.
/// </summary>
public sealed class SearchablePicker : ComboBox
{
    private readonly ObservableCollection<PickOption> _filtered = [];
    private IReadOnlyList<PickOption> _options = [];
    private TextBox? _editBox;
    private PickOption? _committedOption;
    private bool _suppress;
    private bool _isUserTyping;
    private bool _isKeyboardNavigating;

    public SearchablePicker(double width = 220)
    {
        Width = width;
        IsEditable = true;
        IsTextSearchEnabled = false; // Disable WPF's prefix-only auto-fill so live substring filtering owns the textbox
        StaysOpenOnEdit = true;
        MaxDropDownHeight = 360;
        VerticalAlignment = VerticalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;

        ItemsSource = _filtered;

        SelectionChanged += OnSelectionChanged;
        DropDownOpened += OnDropDownOpened;
        DropDownClosed += (_, _) => _isKeyboardNavigating = false;
        PreviewMouseDown += (_, _) => _isKeyboardNavigating = false;
        PreviewKeyDown += OnPickerPreviewKeyDown;
        LostKeyboardFocus += OnPickerLostKeyboardFocus;
    }

    public event Action<PickOption>? OptionCommitted;

    public string SelectedValueId
    {
        get
        {
            if (SelectedItem is PickOption opt) return opt.Value;
            if (_committedOption != null && string.Equals(Text, _committedOption.ToString(), StringComparison.Ordinal))
            {
                return _committedOption.Value;
            }

            PickOption? matched = MatchBest(Text);
            return matched?.Value ?? Text.Trim();
        }
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_editBox != null)
        {
            _editBox.TextChanged -= OnEditTextChanged;
            _editBox.GotKeyboardFocus -= OnEditGotFocus;
        }

        _editBox = GetTemplateChild("PART_EditableTextBox") as TextBox;
        if (_editBox != null)
        {
            _editBox.TextChanged += OnEditTextChanged;
            _editBox.GotKeyboardFocus += OnEditGotFocus;
        }
    }

    public void SetOptions(IReadOnlyList<PickOption> options, string? currentValue = null)
    {
        _suppress = true;
        _options = options;
        RefillFiltered(options);
        if (currentValue != null)
        {
            SelectValue(currentValue);
        }
        else
        {
            _committedOption = null;
            SelectedItem = null;
            Text = "";
        }

        _suppress = false;
    }

    public void SelectValue(string value)
    {
        bool prev = _suppress;
        _suppress = true;
        RefillFiltered(_options);
        PickOption? found = _options.FirstOrDefault(o =>
            o.Value.Equals(value, StringComparison.OrdinalIgnoreCase)
            || o.Display.Equals(value, StringComparison.OrdinalIgnoreCase));
        if (found != null)
        {
            _committedOption = found;
            SelectedItem = found;
            Text = found.ToString();
        }
        else
        {
            _committedOption = null;
            SelectedItem = null;
            Text = value;
        }

        _suppress = prev;
    }

    private void OnEditGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Select all text on initial click/tab focus so typing immediately filters from scratch
        if (_editBox != null && !_isUserTyping)
        {
            _editBox.Dispatcher.BeginInvoke(() => _editBox?.SelectAll());
        }
    }

    private void OnDropDownOpened(object? sender, EventArgs e)
    {
        if (_suppress || _isUserTyping) return;

        // When user clicks the dropdown arrow while showing the committed item, show all options so they can browse
        if (_committedOption != null && string.Equals(Text, _committedOption.ToString(), StringComparison.Ordinal))
        {
            _suppress = true;
            RefillFiltered(_options);
            SelectedItem = _committedOption;
            _suppress = false;
        }
    }

    private void OnEditTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppress || _editBox == null) return;

        string query = _editBox.Text;
        int caret = _editBox.CaretIndex;

        // Ignore programmatic sync matching the already-committed item when user hasn't typed
        if (_committedOption != null && string.Equals(query, _committedOption.ToString(), StringComparison.Ordinal))
        {
            return;
        }

        _suppress = true;
        _isUserTyping = true;
        try
        {
            SelectedItem = null;
            List<PickOption> matches = FilterOptions(query);
            RefillFiltered(matches);

            if (!IsDropDownOpen && _editBox.IsKeyboardFocusWithin)
            {
                IsDropDownOpen = true;
            }

            // Re-assert user's typed text & caret (opening a WPF ComboBox popup can overwrite or select-all text)
            if (_editBox.Text != query)
            {
                _editBox.Text = query;
            }

            _editBox.CaretIndex = Math.Clamp(caret, 0, _editBox.Text.Length);
            _editBox.SelectionLength = 0;
        }
        finally
        {
            _isUserTyping = false;
            _suppress = false;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || _isKeyboardNavigating) return;
        if (SelectedItem is PickOption opt)
        {
            CommitOption(opt, closeDropDown: true);
        }
    }

    private void OnPickerPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown)
        {
            _isKeyboardNavigating = true;
            if (!IsDropDownOpen)
            {
                IsDropDownOpen = true;
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.Enter)
        {
            _isKeyboardNavigating = false;
            PickOption? target = SelectedItem as PickOption ?? _filtered.FirstOrDefault() ?? MatchBest(Text);
            if (target != null)
            {
                CommitOption(target, closeDropDown: true);
            }
            else
            {
                IsDropDownOpen = false;
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _isKeyboardNavigating = false;
            _suppress = true;
            RefillFiltered(_options);
            if (_committedOption != null)
            {
                SelectedItem = _committedOption;
                Text = _committedOption.ToString();
            }
            else
            {
                SelectedItem = null;
                Text = "";
            }

            IsDropDownOpen = false;
            _suppress = false;
            e.Handled = true;
        }
        else
        {
            _isKeyboardNavigating = false;
        }
    }

    private void OnPickerLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_suppress || IsKeyboardFocusWithin) return;

        // If user typed a query and tabbed/clicked away without clicking an item, commit best match (or revert)
        if (_committedOption != null && string.Equals(Text, _committedOption.ToString(), StringComparison.Ordinal))
        {
            return;
        }

        PickOption? target = SelectedItem as PickOption ?? MatchBest(Text);
        if (target != null)
        {
            CommitOption(target, closeDropDown: true);
        }
        else if (_committedOption != null)
        {
            _suppress = true;
            RefillFiltered(_options);
            SelectedItem = _committedOption;
            Text = _committedOption.ToString();
            _suppress = false;
        }
    }

    private void CommitOption(PickOption opt, bool closeDropDown)
    {
        bool changed = !Equals(_committedOption, opt);
        _suppress = true;
        _committedOption = opt;
        RefillFiltered(_options);
        SelectedItem = opt;
        Text = opt.ToString();
        if (closeDropDown)
        {
            IsDropDownOpen = false;
        }

        if (_editBox != null)
        {
            _editBox.CaretIndex = _editBox.Text.Length;
            _editBox.SelectionLength = 0;
        }

        _suppress = false;

        if (changed)
        {
            OptionCommitted?.Invoke(opt);
        }
    }

    private List<PickOption> FilterOptions(string query)
    {
        string trimmed = query.Trim();
        if (trimmed.Length == 0)
        {
            return _options.ToList();
        }

        string[] tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var scored = new List<(int Rank, PickOption Option)>();

        foreach (PickOption opt in _options)
        {
            string combined = $"{opt.Display} {opt.Value} {opt.Category}";
            bool allMatch = true;
            foreach (string tok in tokens)
            {
                if (!combined.Contains(tok, StringComparison.OrdinalIgnoreCase))
                {
                    allMatch = false;
                    break;
                }
            }

            if (!allMatch) continue;

            int rank =
                opt.Display.Equals(trimmed, StringComparison.OrdinalIgnoreCase) || opt.Value.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ? 0
                : opt.Display.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) || opt.Value.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) ? 1
                : opt.Display.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ? 2
                : 3;
            scored.Add((rank, opt));
        }

        return scored.OrderBy(s => s.Rank).Select(s => s.Option).ToList();
    }

    private PickOption? MatchBest(string text)
    {
        string clean = text.Trim();
        if (clean.Length == 0) return null;
        return FilterOptions(clean).FirstOrDefault();
    }

    private void RefillFiltered(IEnumerable<PickOption> items)
    {
        _filtered.Clear();
        foreach (PickOption item in items)
        {
            _filtered.Add(item);
        }
    }
}
