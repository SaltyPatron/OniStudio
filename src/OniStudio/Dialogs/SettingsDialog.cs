using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using OniSave.Host;
using OniStudio.Controls;
using OniStudio.Settings;

namespace OniStudio.Dialogs;

public sealed class SettingsDialog : Window
{
    private readonly TextBox _installBox;
    private readonly TextBlock _installStatus;
    private readonly CheckBox _autoBackupCb;
    private readonly NumericField _maxBackupsField;

    public bool RescanRequested { get; private set; }

    public SettingsDialog(Window? owner, string? headline = null)
    {
        Owner = owner;
        Title = "Oni Studio Settings";
        Width = 620;
        Height = 420;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "App.Background");
        SetResourceReference(ForegroundProperty, "App.Text");

        StudioSettings settings = StudioSettings.Current;
        string detected = StudioSettings.ResolveInstall() ?? "";

        var root = new DockPanel { Margin = new Thickness(20) };

        // Bottom buttons
        var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var cancelBtn = new Button { Content = "Cancel", Width = 90, Margin = new Thickness(8, 0, 0, 0) };
        cancelBtn.Click += (_, _) => DialogResult = false;
        DockPanel.SetDock(cancelBtn, Dock.Right);
        footer.Children.Add(cancelBtn);

        var saveBtn = new Button { Content = "Save Settings", Style = (Style)FindResource("AccentButton"), Width = 120 };
        saveBtn.Click += (_, _) => SaveAndClose(rescan: false);
        DockPanel.SetDock(saveBtn, Dock.Right);
        footer.Children.Add(saveBtn);

        var rescanBtn = new Button { Content = "Save & Re-Scan Install", Margin = new Thickness(0, 0, 8, 0) };
        rescanBtn.Click += (_, _) => SaveAndClose(rescan: true);
        DockPanel.SetDock(rescanBtn, Dock.Left);
        footer.Children.Add(rescanBtn);

        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        // Main content
        var content = new StackPanel();
        if (!string.IsNullOrWhiteSpace(headline))
        {
            var banner = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 12),
                Background = new SolidColorBrush(Color.FromArgb(44, 210, 153, 34)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(210, 153, 34)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = headline, TextWrapping = TextWrapping.Wrap },
            };
            content.Children.Add(banner);
        }

        // Install location section
        var installStack = new StackPanel();
        var pathRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var browseBtn = new Button { Content = "Browse…", Margin = new Thickness(8, 0, 0, 0), Width = 86 };
        browseBtn.Click += (_, _) => BrowseInstallFolder();
        DockPanel.SetDock(browseBtn, Dock.Right);
        pathRow.Children.Add(browseBtn);

        _installBox = new TextBox { Text = string.IsNullOrWhiteSpace(settings.CustomInstallPath) ? detected : settings.CustomInstallPath };
        _installBox.TextChanged += (_, _) => UpdateInstallStatus();

        var autoBtn = new Button { Content = "Auto", Margin = new Thickness(6, 0, 0, 0), Width = 60, ToolTip = "Reset to automatic Steam/Epic detection" };
        autoBtn.Click += (_, _) =>
        {
            _installBox.Text = GameAssemblies.FindInstall() ?? "";
            UpdateInstallStatus();
        };
        DockPanel.SetDock(autoBtn, Dock.Right);
        pathRow.Children.Add(autoBtn);

        pathRow.Children.Add(_installBox);
        installStack.Children.Add(pathRow);

        _installStatus = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        installStack.Children.Add(_installStatus);

        content.Children.Add(new SectionCard(
            "Oxygen Not Included Install Folder",
            "Oni Studio reads assemblies, element YAML, and HD terrain textures directly from your local game install (zero copied assets).",
            installStack));

        // Backup safety section
        var backupStack = new StackPanel();
        _autoBackupCb = new CheckBox
        {
            Content = "Automatically create timestamped backup before saving over an existing .sav file",
            IsChecked = settings.AutoBackupOnSave,
            Margin = new Thickness(0, 0, 0, 10),
        };
        backupStack.Children.Add(_autoBackupCb);

        var backupRow = new WrapPanel();
        _maxBackupsField = new NumericField(settings.MaxBackups, 1, 200, false, "Keep last:", "backups", 64) { Margin = new Thickness(0, 0, 16, 0) };
        var openDirBtn = new Button { Content = "Open Backups Folder" };
        openDirBtn.Click += (_, _) =>
        {
            Directory.CreateDirectory(StudioSettings.BackupsDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", StudioSettings.BackupsDirectory) { UseShellExecute = true });
        };
        backupRow.Children.Add(_maxBackupsField);
        backupRow.Children.Add(openDirBtn);
        backupStack.Children.Add(backupRow);

        content.Children.Add(new SectionCard(
            "Save Safety & Automatic Backups",
            $"Backups are stored locally in {StudioSettings.BackupsDirectory}.",
            backupStack));

        root.Children.Add(content);
        Content = root;
        UpdateInstallStatus();
    }

    private void BrowseInstallFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Oxygen Not Included Install Folder (containing OxygenNotIncluded_Data)",
            InitialDirectory = Directory.Exists(_installBox.Text) ? _installBox.Text : @"C:\Program Files (x86)\Steam\steamapps\common",
        };
        if (dialog.ShowDialog(this) == true)
        {
            _installBox.Text = dialog.FolderName;
            UpdateInstallStatus();
        }
    }

    private void UpdateInstallStatus()
    {
        string path = _installBox.Text.Trim();
        if (StudioSettings.IsValidInstallDirectory(path))
        {
            _installStatus.Text = "✓ Valid ONI install detected (Assembly-CSharp.dll found).";
            _installStatus.Foreground = new SolidColorBrush(Color.FromRgb(64, 186, 98));
        }
        else if (string.IsNullOrEmpty(path))
        {
            _installStatus.Text = "⚠ No Oxygen Not Included install found automatically. Click Browse… and select your game folder.";
            _installStatus.Foreground = new SolidColorBrush(Color.FromRgb(220, 168, 48));
        }
        else
        {
            _installStatus.Text = "✕ Folder does not contain OxygenNotIncluded_Data\\Managed\\Assembly-CSharp.dll.";
            _installStatus.Foreground = new SolidColorBrush(Color.FromRgb(226, 86, 82));
        }
    }

    private void SaveAndClose(bool rescan)
    {
        string entered = _installBox.Text.Trim();
        bool installChanged = !string.Equals(entered, StudioSettings.Current.CustomInstallPath, StringComparison.OrdinalIgnoreCase);

        StudioSettings.Current.CustomInstallPath = entered;
        StudioSettings.Current.AutoBackupOnSave = _autoBackupCb.IsChecked == true;
        StudioSettings.Current.MaxBackups = _maxBackupsField.IntValue;
        StudioSettings.Current.Save();

        RescanRequested = rescan || installChanged;
        DialogResult = true;
    }
}
