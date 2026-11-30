using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OniStudio.Controls;

/// <summary>
/// Safe, validated numeric editor with optional label and unit suffix.
/// Updates live as you type (<see cref="ValueChanged"/>), selects all on focus for fast entry,
/// and clamps/formats cleanly on commit (<see cref="ValueCommitted"/>).
/// </summary>
public sealed class NumericField : StackPanel
{
    private readonly TextBox _box;
    private readonly TextBlock? _labelBlock;
    private readonly TextBlock? _unitBlock;
    private readonly double _min;
    private readonly double _max;
    private readonly bool _allowDecimals;
    private double _lastValid;
    private bool _suppress;

    public NumericField(
        double initialValue,
        double min = double.NegativeInfinity,
        double max = double.PositiveInfinity,
        bool allowDecimals = true,
        string? label = null,
        string? unit = null,
        double boxWidth = 76)
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        if (min > max) (min, max) = (max, min);
        _min = min;
        _max = max;
        _allowDecimals = allowDecimals;
        _lastValid = double.IsFinite(initialValue) ? Math.Clamp(initialValue, min, max) : Math.Clamp(0, min, max);

        if (!string.IsNullOrEmpty(label))
        {
            _labelBlock = new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            };
            _labelBlock.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            Children.Add(_labelBlock);
        }

        _box = new TextBox
        {
            Width = boxWidth,
            Text = Format(_lastValid),
            HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _box.GotKeyboardFocus += (_, _) => _box.SelectAll();
        _box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!_box.IsKeyboardFocusWithin)
            {
                _box.Focus();
                _box.SelectAll();
                e.Handled = true;
            }
        };
        _box.TextChanged += (_, _) =>
        {
            if (_suppress) return;
            if (TryParse(_box.Text, out double parsed) && double.IsFinite(parsed))
            {
                double clamped = Math.Clamp(parsed, _min, _max);
                _lastValid = clamped;
                _box.ClearValue(Control.BorderBrushProperty);
                ValueChanged?.Invoke(clamped);
            }
            else if (!string.IsNullOrWhiteSpace(_box.Text) && _box.Text.Trim() is not ("-" or "." or "-."))
            {
                _box.SetResourceReference(Control.BorderBrushProperty, "App.Danger");
            }
        };
        _box.LostFocus += (_, _) => Commit();
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                e.Handled = true;
            }
        };
        Children.Add(_box);

        if (!string.IsNullOrEmpty(unit))
        {
            _unitBlock = new TextBlock
            {
                Text = unit,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
            };
            _unitBlock.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            Children.Add(_unitBlock);
        }
    }

    /// <summary>Fires live on every valid keystroke.</summary>
    public event Action<double>? ValueChanged;

    /// <summary>Fires on Enter or LostFocus after clamping and formatting.</summary>
    public event Action<double>? ValueCommitted;

    public string LabelText
    {
        get => _labelBlock?.Text ?? "";
        set
        {
            if (_labelBlock != null) _labelBlock.Text = value;
        }
    }

    public string UnitText
    {
        get => _unitBlock?.Text ?? "";
        set
        {
            if (_unitBlock != null) _unitBlock.Text = value;
        }
    }

    public double Value
    {
        get
        {
            if (TryParse(_box.Text, out double parsed) && double.IsFinite(parsed))
            {
                return Math.Clamp(parsed, _min, _max);
            }

            return _lastValid;
        }
        set
        {
            _suppress = true;
            _lastValid = double.IsFinite(value) ? Math.Clamp(value, _min, _max) : Math.Clamp(0, _min, _max);
            _box.Text = Format(_lastValid);
            _box.ClearValue(Control.BorderBrushProperty);
            _suppress = false;
        }
    }

    public int IntValue => (int)Math.Round(Value);

    public float FloatValue => (float)Value;

    private void Commit()
    {
        if (!TryParse(_box.Text, out double parsed) || !double.IsFinite(parsed))
        {
            _box.SetResourceReference(Control.BorderBrushProperty, "App.Danger");
            return;
        }

        double clamped = Math.Clamp(parsed, _min, _max);
        _suppress = true;
        _lastValid = clamped;
        _box.Text = Format(clamped);
        _box.ClearValue(Control.BorderBrushProperty);
        _suppress = false;
        ValueCommitted?.Invoke(clamped);
    }

    private bool TryParse(string text, out double value)
    {
        NumberStyles style = _allowDecimals ? NumberStyles.Float : NumberStyles.Integer;
        return double.TryParse(text.Trim(), style, CultureInfo.InvariantCulture, out value);
    }

    private string Format(double value) =>
        _allowDecimals
            ? value.ToString("0.###", CultureInfo.InvariantCulture)
            : ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
}
