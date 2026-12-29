using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OniStudio.Controls;

/// <summary>
/// Reusable titled surface card for organizing studio controls without visual clutter.
/// </summary>
public sealed class SectionCard : Border
{
    private readonly TextBlock _titleBlock;
    private readonly TextBlock _subtitleBlock;
    private readonly ContentPresenter _actionHost;
    private readonly ContentPresenter _bodyHost;

    public SectionCard(string title, string? subtitle = null, UIElement? body = null, UIElement? headerAction = null, bool collapsed = false)
    {
        SetResourceReference(BackgroundProperty, "App.Panel");
        SetResourceReference(BorderBrushProperty, "App.Line");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(14, 12, 14, 14);
        Margin = new Thickness(0, 0, 0, 12);

        _titleBlock = new TextBlock
        {
            Text = title,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
        };
        _titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "App.Text");

        _subtitleBlock = new TextBlock
        {
            Text = subtitle ?? "",
            FontSize = 12,
            Margin = new Thickness(0, 2, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Visibility = string.IsNullOrWhiteSpace(subtitle) ? Visibility.Collapsed : Visibility.Visible,
        };
        _subtitleBlock.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");

        _actionHost = new ContentPresenter
        {
            Content = headerAction,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        var headerGrid = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_actionHost, Dock.Right);
        headerGrid.Children.Add(_actionHost);

        var titleStack = new StackPanel();
        titleStack.Children.Add(_titleBlock);
        titleStack.Children.Add(_subtitleBlock);
        headerGrid.Children.Add(titleStack);

        var divider = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 10) };
        divider.SetResourceReference(BackgroundProperty, "App.Line");

        _bodyHost = new ContentPresenter { Content = body };

        var root = new StackPanel();
        root.Children.Add(headerGrid);
        root.Children.Add(divider);
        root.Children.Add(_bodyHost);
        if (collapsed)
        {
            titleStack.Children.Remove(_titleBlock);
            root.Children.Remove(divider);
            Child = new Expander { Header = _titleBlock, Content = root };
        }
        else Child = root;
    }

    public UIElement? Body
    {
        get => _bodyHost.Content as UIElement;
        set => _bodyHost.Content = value;
    }

    public string Title
    {
        get => _titleBlock.Text;
        set => _titleBlock.Text = value;
    }

    public string Subtitle
    {
        get => _subtitleBlock.Text;
        set
        {
            _subtitleBlock.Text = value;
            _subtitleBlock.Visibility = string.IsNullOrWhiteSpace(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
