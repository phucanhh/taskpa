using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Taskpa.Services;

namespace Taskpa.Views;

public sealed record PickedAppResult(string Name, string Target, string Args = "");

public partial class AppPickerWindow : Window
{
    private readonly List<PickedAppResult> _catalog = new();
    private static readonly SolidColorBrush RowHoverBrush;
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public PickedAppResult? SelectedApp { get; private set; }

    static AppPickerWindow()
    {
        RowHoverBrush = new SolidColorBrush(Color.FromArgb(30, 110, 231, 183));
        RowHoverBrush.Freeze();
    }

    public AppPickerWindow()
    {
        InitializeComponent();
        LoadInstalledCatalog();
        RenderList(_catalog);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void LoadInstalledCatalog()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, string target, string args = "")
        {
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) return;
            _catalog.Add(new PickedAppResult(name, target, args));
        }

        Add("File Explorer", "explorer.exe");
        Add("Windows Settings", "ms-settings:");
        Add("Terminal", "wt.exe");
        Add("PowerShell", "powershell.exe");
        Add("Task Manager", "taskmgr.exe");
        Add("Calculator", "calc.exe");
        Add("Notepad", "notepad.exe");
        Add("Paint", "mspaint.exe");
        Add("Snipping Tool", "snippingtool.exe");
        Add("Control Panel", "control.exe");
        Add("Microsoft Store", "ms-windows-store:");
        Add("Clock & Alarms", "ms-clock:");

        string[] dirs =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        };

        var discovered = new List<(string Name, string Path)>();
        foreach (string dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (string lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(lnk);
                    if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Readme", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Help", StringComparison.OrdinalIgnoreCase))
                        continue;
                    discovered.Add((name, lnk));
                }
            }
            catch { }
        }

        foreach (var item in discovered.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            Add(item.Name, item.Path);
        }
    }

    private void RenderList(IEnumerable<PickedAppResult> items)
    {
        AppsListPanel.Children.Clear();
        foreach (var app in items.Take(80))
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 7, 10, 7),
                Margin = new Thickness(0, 1.5, 0, 1.5),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            row.MouseEnter += (_, _) => row.Background = RowHoverBrush;
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = IconExtractorService.GetIconForFile(app.Target);
            UIElement iconEl = icon != null
                ? new Image { Source = icon, Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }
                : new TextBlock { Text = "\uE71D", FontFamily = IconFont, Foreground = new SolidColorBrush(Color.FromRgb(110, 231, 183)), FontSize = 16, Width = 24, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            if (iconEl is Image img) RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Grid.SetColumn(iconEl, 0);

            var nameTb = new TextBlock
            {
                Text = app.Name,
                Foreground = Brushes.White,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(nameTb, 1);

            var addTb = new TextBlock
            {
                Text = "+ Add",
                Foreground = new SolidColorBrush(Color.FromRgb(110, 231, 183)),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(addTb, 2);

            grid.Children.Add(iconEl);
            grid.Children.Add(nameTb);
            grid.Children.Add(addTb);
            row.Child = grid;

            var captured = app;
            row.MouseLeftButtonUp += (_, _) =>
            {
                SelectedApp = captured;
                DialogResult = true;
                Close();
            };

            AppsListPanel.Children.Add(row);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string q = SearchBox.Text.Trim();
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;
        RenderList(string.IsNullOrEmpty(q)
            ? _catalog
            : _catalog.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)));
    }

    private void BrowseExeBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Application (.exe / .lnk)",
            Filter = "Applications (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|All files (*.*)|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FileName))
        {
            SelectedApp = new PickedAppResult(Path.GetFileNameWithoutExtension(dlg.FileName), dlg.FileName);
            DialogResult = true;
            Close();
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}
