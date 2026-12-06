using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Taskpa.Native;
using Taskpa.Services;

namespace Taskpa.Views;

public class LaunchpadApp
{
    public string Name { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public string Args { get; set; } = string.Empty;
    public ImageSource? IconSource { get; set; }
}

public partial class LaunchpadWindow : Window
{
    private readonly List<LaunchpadApp> _allApps = new();
    private bool _appsLoaded;

    public LaunchpadWindow()
    {
        InitializeComponent();
        Loaded += LaunchpadWindow_Loaded;
        KeyDown += LaunchpadWindow_KeyDown;
        Deactivated += (_, _) => { if (IsVisible) Hide(); };
    }

    private void EnsureAppsLoaded()
    {
        if (_appsLoaded) return;
        _appsLoaded = true;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void TryAdd(string name, string cmd, string args = "", ImageSource? customIcon = null)
        {
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) return;
            var icon = customIcon ?? IconExtractorService.GetIconForFile(cmd);
            _allApps.Add(new LaunchpadApp { Name = name, Command = cmd, Args = args, IconSource = icon });
        }

        TryAdd("File Explorer", "explorer.exe");
        TryAdd("Terminal", "wt.exe");
        TryAdd("PowerShell", "powershell.exe");
        TryAdd("Task Manager", "taskmgr.exe");
        TryAdd("Notepad", "notepad.exe");
        TryAdd("Calculator", "calc.exe");
        TryAdd("Paint", "mspaint.exe");
        TryAdd("Snipping Tool", "snippingtool.exe");
        TryAdd("Settings", "ms-settings:", customIcon: IconExtractorService.GetIconForFile("control.exe"));
        TryAdd("Control Panel", "control.exe");
        TryAdd("Recycle Bin", "explorer.exe", "shell:RecycleBinFolder", IconExtractorService.GetRecycleBinNativeIcon(true));

        string[] startDirs =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        };

        var discovered = new List<(string Name, string Path)>();
        foreach (string dir in startDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (string lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(lnk);
                    if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Readme", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Help", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Documentation", StringComparison.OrdinalIgnoreCase))
                        continue;

                    discovered.Add((name, lnk));
                }
            }
            catch { }
        }

        foreach (var item in discovered.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Take(48))
        {
            TryAdd(item.Name, item.Path);
        }
    }

    private void LaunchpadWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var helper = new WindowInteropHelper(this);
        Win32.MakeToolWindow(helper.Handle, noActivate: false);
        EnsureAppsLoaded();
        PopulateApps(_allApps);
    }

    public void ToggleVisibility()
    {
        if (Visibility == Visibility.Visible)
        {
            Hide();
        }
        else
        {
            EnsureAppsLoaded();
            SearchBox.Text = string.Empty;
            SearchPlaceholder.Visibility = Visibility.Visible;
            PopulateApps(_allApps);
            Show();
            Activate();
            SearchBox.Focus();
        }
    }

    private void PopulateApps(IEnumerable<LaunchpadApp> apps)
    {
        AppsPanel.Children.Clear();
        var list = apps.ToList();
        AppCountText.Text = list.Count.ToString();

        var iconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        foreach (var app in list)
        {
            var btn = new Button
            {
                Style = (Style)FindResource("AppTileStyle"),
                Tag = app
            };

            var stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            UIElement iconElement;
            if (app.IconSource != null)
            {
                var img = new Image
                {
                    Source = app.IconSource,
                    Width = 38,
                    Height = 38,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                iconElement = img;
            }
            else
            {
                iconElement = new TextBlock
                {
                    Text = "\uE71D",
                    FontFamily = iconFont,
                    Foreground = new SolidColorBrush(Color.FromRgb(110, 231, 183)),
                    FontSize = 26,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 10)
                };
            }

            var txtName = new TextBlock
            {
                Text = app.Name,
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 96
            };

            stack.Children.Add(iconElement);
            stack.Children.Add(txtName);
            btn.Content = stack;

            btn.Click += (s, ev) =>
            {
                if (s is Button b && b.Tag is LaunchpadApp targetApp)
                {
                    LaunchApp(targetApp);
                }
            };

            AppsPanel.Children.Add(btn);
        }
    }

    private void LaunchApp(LaunchpadApp app)
    {
        try
        {
            var psi = new ProcessStartInfo(app.Command, app.Args) { UseShellExecute = true };
            Process.Start(psi);
            Hide();
        }
        catch
        {
            if (app.Command == "wt.exe")
            {
                try { Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true }); } catch { }
                Hide();
            }
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = SearchBox.Text.Trim();
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;

        if (string.IsNullOrEmpty(query))
        {
            PopulateApps(_allApps);
        }
        else
        {
            var filtered = _allApps.Where(a => a.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            PopulateApps(filtered);
        }
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            string query = SearchBox.Text.Trim();
            var target = string.IsNullOrEmpty(query)
                ? _allApps.FirstOrDefault()
                : _allApps.FirstOrDefault(a => a.Name.Contains(query, StringComparison.OrdinalIgnoreCase));

            if (target != null)
            {
                LaunchApp(target);
            }
        }
    }

    private void LaunchpadWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Hide();

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == this) Hide();
    }
}
