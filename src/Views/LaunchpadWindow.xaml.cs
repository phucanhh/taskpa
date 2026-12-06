using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    public string Icon { get; set; } = "📁";
    public string Command { get; set; } = string.Empty;
    public string Args { get; set; } = string.Empty;
    public ImageSource? IconSource { get; set; }
}

public partial class LaunchpadWindow : Window
{
    private readonly List<LaunchpadApp> _allApps = new();

    public LaunchpadWindow()
    {
        InitializeComponent();
        InitializeAppsList();
        Loaded += LaunchpadWindow_Loaded;
        KeyDown += LaunchpadWindow_KeyDown;
    }

    private void InitializeAppsList()
    {
        _allApps.AddRange(new List<LaunchpadApp>
        {
            new() { Name = "File Explorer", Command = "explorer.exe", IconSource = IconExtractorService.GetThemeIcon("explorer") },
            new() { Name = "PowerShell", Command = "powershell.exe", IconSource = IconExtractorService.GetThemeIcon("terminal") },
            new() { Name = "Command Prompt", Command = "cmd.exe", IconSource = IconExtractorService.GetIconForFile("cmd.exe") },
            new() { Name = "Web Browser", Command = "https://google.com", IconSource = IconExtractorService.GetThemeIcon("browser") },
            new() { Name = "Notepad", Command = "notepad.exe", IconSource = IconExtractorService.GetThemeIcon("notepad") },
            new() { Name = "Calculator", Command = "calc.exe", IconSource = IconExtractorService.GetIconForFile("calc.exe") },
            new() { Name = "Task Manager", Command = "taskmgr.exe", IconSource = IconExtractorService.GetThemeIcon("taskmgr") },
            new() { Name = "Control Panel", Command = "control.exe", IconSource = IconExtractorService.GetThemeIcon("ControlPlanel") },
            new() { Name = "Settings", Command = "ms-settings:", IconSource = IconExtractorService.GetThemeIcon("ControlPlanel") },
            new() { Name = "Paint", Command = "mspaint.exe", IconSource = IconExtractorService.GetIconForFile("mspaint.exe") },
            new() { Name = "Snipping Tool", Command = "snippingtool.exe", IconSource = IconExtractorService.GetIconForFile("snippingtool.exe") },
            new() { Name = "Recycle Bin", Command = "explorer.exe", Args = "shell:RecycleBinFolder", IconSource = IconExtractorService.GetThemeIcon("Trash_Empty") }
        });
    }

    private void LaunchpadWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var helper = new WindowInteropHelper(this);
        Win32.MakeToolWindow(helper.Handle, noActivate: false);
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
            SearchBox.Text = string.Empty;
            PopulateApps(_allApps);
            Show();
            Activate();
            SearchBox.Focus();
        }
    }

    private void PopulateApps(IEnumerable<LaunchpadApp> apps)
    {
        AppsPanel.Children.Clear();

        foreach (var app in apps)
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
                    Text = app.Icon,
                    FontSize = 32,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 8)
                };
            }

            var txtName = new TextBlock
            {
                Text = app.Name,
                Foreground = Brushes.White,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 100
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
                Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true });
                Hide();
            }
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = SearchBox.Text.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(query))
        {
            PopulateApps(_allApps);
        }
        else
        {
            var filtered = _allApps.Where(a => a.Name.ToLowerInvariant().Contains(query)).ToList();
            PopulateApps(filtered);
        }
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            string query = SearchBox.Text.Trim().ToLowerInvariant();
            var target = string.IsNullOrEmpty(query)
                ? _allApps.FirstOrDefault()
                : _allApps.FirstOrDefault(a => a.Name.ToLowerInvariant().Contains(query));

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

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == this)
        {
            Hide();
        }
    }
}
