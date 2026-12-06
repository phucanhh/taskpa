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

public partial class TaskListPopup : Window
{
    private readonly WindowTrackerService _windowTracker;
    private readonly Action _toggleIslandAction;
    private readonly Action _openWidgetsAction;
    private readonly Action _toggleSettingsAction;
    private readonly Action _onClosedOrHidden;

    private static readonly HashSet<string> ProtectedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "smss", "csrss", "wininit", "services", "lsass",
        "svchost", "fontdrvhost", "dwm", "winlogon", "Memory Compression", "sihost",
        "taskhostw", "explorer", "ctfmon", "RuntimeBroker", "SearchHost", "StartMenuExperienceHost",
        "ShellExperienceHost", "TextInputHost", "ApplicationFrameHost", "SystemSettings",
        "SecurityHealthSystray", "SecurityHealthService", "audiodg", "conhost", "dllhost",
        "WmiPrvSE", "spoolsv", "MsMpEng", "NisSrv", "Taskpa", "Taskpa.vshost"
    };

    private static readonly SolidColorBrush RowHoverBrush;
    private static readonly SolidColorBrush EndBtnNormalBrush;
    private static readonly SolidColorBrush EndBtnHoverBrush;
    private static readonly SolidColorBrush IconCircleBrush;
    private static readonly SolidColorBrush TitleBrush;
    private static readonly SolidColorBrush SubtextBrush;

    static TaskListPopup()
    {
        RowHoverBrush = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)); RowHoverBrush.Freeze();
        EndBtnNormalBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)); EndBtnNormalBrush.Freeze();
        EndBtnHoverBrush = new SolidColorBrush(Color.FromArgb(220, 225, 29, 72)); EndBtnHoverBrush.Freeze();
        IconCircleBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)); IconCircleBrush.Freeze();
        TitleBrush = new SolidColorBrush(Color.FromRgb(243, 244, 246)); TitleBrush.Freeze();
        SubtextBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184)); SubtextBrush.Freeze();
    }

    public TaskListPopup(
        WindowTrackerService windowTracker,
        Action toggleIslandAction,
        Action openWidgetsAction,
        Action toggleSettingsAction,
        Action onClosedOrHidden)
    {
        InitializeComponent();
        _windowTracker = windowTracker;
        _toggleIslandAction = toggleIslandAction;
        _openWidgetsAction = openWidgetsAction;
        _toggleSettingsAction = toggleSettingsAction;
        _onClosedOrHidden = onClosedOrHidden;

        Loaded += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32.MakeToolWindow(hwnd, noActivate: false);
        };

        Deactivated += (_, _) =>
        {
            if (IsVisible)
            {
                Hide();
                _onClosedOrHidden();
            }
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Hide();
                _onClosedOrHidden();
            }
        };
    }

    public void ToggleAt(Point anchorScreenPx, DisplayMonitorInfo mon, bool openDown)
    {
        if (IsVisible)
        {
            Hide();
            _onClosedOrHidden();
            return;
        }

        RefreshTaskList();
        BtnWinTaskbar.Content = TaskbarManager.IsTaskbarHidden ? "Show Bar" : "Hide Bar";

        Opacity = 0;
        Show();
        UpdateLayout();

        double wDip = ActualWidth > 0 ? ActualWidth : Width;
        double hDip = ActualHeight > 0 ? ActualHeight : 360;
        int pxW = (int)Math.Round(wDip * mon.DpiScaleX);
        int pxH = (int)Math.Round(hDip * mon.DpiScaleY);
        int gapPx = (int)Math.Round(10 * mon.DpiScaleY);

        int minLeft = mon.MonitorPx.Left + 10;
        int maxLeft = Math.Max(minLeft, mon.MonitorPx.Right - pxW - 10);
        int pxLeft = Math.Clamp((int)Math.Round(anchorScreenPx.X) - pxW / 2, minLeft, maxLeft);

        int minTop = mon.MonitorPx.Top + 10;
        int maxTop = Math.Max(minTop, mon.MonitorPx.Bottom - pxH - 10);
        int pxTop = openDown
            ? Math.Clamp((int)Math.Round(anchorScreenPx.Y) + gapPx, minTop, maxTop)
            : Math.Clamp((int)Math.Round(anchorScreenPx.Y) - pxH - gapPx, minTop, maxTop);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, pxLeft, pxTop, pxW, pxH, 0);
        }
        Opacity = 1;
        Activate();
    }

    private sealed class TaskEntry
    {
        public string ProcessName { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public string ExePath { get; init; } = "";
        public long TotalMemoryBytes { get; set; }
        public List<int> ProcessIds { get; } = new();
        public List<IntPtr> WindowHandles { get; } = new();
        public bool HasVisibleWindow => WindowHandles.Count > 0;
    }

    public void RefreshTaskList()
    {
        TasksStackPanel.Children.Clear();

        var entries = new Dictionary<string, TaskEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in _windowTracker.Groups)
        {
            string procName = !string.IsNullOrWhiteSpace(group.ProcessPath)
                ? Path.GetFileNameWithoutExtension(group.ProcessPath)
                : group.DisplayName;

            if (string.IsNullOrWhiteSpace(procName) || ProtectedProcesses.Contains(procName))
                continue;

            var entry = new TaskEntry
            {
                ProcessName = procName,
                DisplayName = !string.IsNullOrWhiteSpace(group.DisplayName) ? group.DisplayName : procName,
                ExePath = group.ProcessPath
            };
            foreach (var w in group.Windows)
            {
                entry.WindowHandles.Add(w.Hwnd);
                Win32.GetWindowThreadProcessId(w.Hwnd, out uint pid);
                if (pid > 0 && !entry.ProcessIds.Contains((int)pid))
                    entry.ProcessIds.Add((int)pid);
            }
            entries[procName] = entry;
        }

        int currentSessionId = Process.GetCurrentProcess().SessionId;
        Process[] allProcs;
        try { allProcs = Process.GetProcesses(); }
        catch { allProcs = Array.Empty<Process>(); }

        foreach (var p in allProcs)
        {
            try
            {
                if (p.SessionId != currentSessionId) continue;
                string pName = p.ProcessName;
                if (string.IsNullOrWhiteSpace(pName) || ProtectedProcesses.Contains(pName)) continue;

                long mem = 0;
                try { mem = p.WorkingSet64; } catch { }

                if (entries.TryGetValue(pName, out var existing))
                {
                    existing.TotalMemoryBytes += mem;
                    if (!existing.ProcessIds.Contains(p.Id))
                        existing.ProcessIds.Add(p.Id);
                    continue;
                }

                string? exePath = null;
                try { exePath = p.MainModule?.FileName; } catch { }
                if (string.IsNullOrWhiteSpace(exePath)) continue;

                bool isWindowsDir = exePath.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);
                if (isWindowsDir && p.MainWindowHandle == IntPtr.Zero) continue;

                if (p.MainWindowHandle == IntPtr.Zero && mem < 8 * 1024 * 1024) continue;

                string friendly = pName;
                try
                {
                    var fvi = FileVersionInfo.GetVersionInfo(exePath);
                    if (!string.IsNullOrWhiteSpace(fvi.FileDescription))
                        friendly = fvi.FileDescription.Trim();
                    else if (!string.IsNullOrWhiteSpace(fvi.ProductName))
                        friendly = fvi.ProductName.Trim();
                }
                catch { }

                if (!string.IsNullOrWhiteSpace(p.MainWindowTitle))
                    friendly = p.MainWindowTitle.Trim();

                var entry = new TaskEntry
                {
                    ProcessName = pName,
                    DisplayName = friendly,
                    ExePath = exePath,
                    TotalMemoryBytes = mem
                };
                entry.ProcessIds.Add(p.Id);
                if (p.MainWindowHandle != IntPtr.Zero)
                    entry.WindowHandles.Add(p.MainWindowHandle);

                entries[pName] = entry;
            }
            catch { }
            finally
            {
                try { p.Dispose(); } catch { }
            }
        }

        var sorted = entries.Values
            .OrderByDescending(e => e.HasVisibleWindow)
            .ThenByDescending(e => e.TotalMemoryBytes)
            .Take(28)
            .ToList();

        TaskCountText.Text = sorted.Count.ToString();

        if (sorted.Count == 0)
        {
            TasksStackPanel.Children.Add(new TextBlock
            {
                Text = "No active user tasks",
                Foreground = SubtextBrush,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 18, 0, 18)
            });
            return;
        }

        foreach (var entry in sorted)
        {
            TasksStackPanel.Children.Add(BuildTaskRow(entry));
        }
    }

    private UIElement BuildTaskRow(TaskEntry entry)
    {
        var row = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 1, 0, 1),
            Background = Brushes.Transparent,
            Cursor = entry.HasVisibleWindow ? Cursors.Hand : Cursors.Arrow
        };

        row.MouseEnter += (_, _) => row.Background = RowHoverBrush;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconCircle = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Background = IconCircleBrush,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        var img = new Image
        {
            Width = 18,
            Height = 18,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        ImageSource? icon = !string.IsNullOrWhiteSpace(entry.ExePath)
            ? IconExtractorService.GetIconForFile(entry.ExePath)
            : null;
        if (icon == null && entry.WindowHandles.Count > 0)
            icon = IconExtractorService.GetIconForWindow(entry.WindowHandles[0]);
        img.Source = icon;
        iconCircle.Child = img;
        Grid.SetColumn(iconCircle, 0);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var titleBlock = new TextBlock
        {
            Text = entry.DisplayName,
            Foreground = TitleBrush,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        double ramMb = entry.TotalMemoryBytes / (1024.0 * 1024.0);
        string statusText = entry.HasVisibleWindow
            ? (entry.WindowHandles.Count > 1 ? $"{entry.WindowHandles.Count} windows · {ramMb:0} MB" : $"Active · {ramMb:0} MB")
            : $"Background · {ramMb:0} MB";

        var subBlock = new TextBlock
        {
            Text = statusText,
            Foreground = SubtextBrush,
            FontSize = 10.5,
            Margin = new Thickness(0, 1, 0, 0)
        };
        textStack.Children.Add(titleBlock);
        textStack.Children.Add(subBlock);
        Grid.SetColumn(textStack, 1);

        var endBtn = new Border
        {
            Width = 26,
            Height = 24,
            CornerRadius = new CornerRadius(7),
            Background = EndBtnNormalBrush,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = $"End {entry.DisplayName}"
        };
        var endLabel = new TextBlock
        {
            Text = "\uE8BB",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            Foreground = TitleBrush,
            FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        endBtn.Child = endLabel;
        endBtn.MouseEnter += (_, _) => endBtn.Background = EndBtnHoverBrush;
        endBtn.MouseLeave += (_, _) => endBtn.Background = EndBtnNormalBrush;
        endBtn.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            EndTask(entry, row);
        };
        Grid.SetColumn(endBtn, 2);

        row.MouseLeftButtonUp += (_, _) =>
        {
            if (entry.WindowHandles.Count > 0)
            {
                IntPtr hwnd = entry.WindowHandles[0];
                if (Win32.IsIconic(hwnd)) Win32.ShowWindow(hwnd, Win32.SW_RESTORE);
                Win32.SetForegroundWindow(hwnd);
                Hide();
                _onClosedOrHidden();
            }
        };

        grid.Children.Add(iconCircle);
        grid.Children.Add(textStack);
        grid.Children.Add(endBtn);
        row.Child = grid;
        return row;
    }

    private void EndTask(TaskEntry entry, Border rowElement)
    {

        foreach (var hwnd in entry.WindowHandles)
        {
            try { Win32.PostMessage(hwnd, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        foreach (int pid in entry.ProcessIds)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: false);
                }
            }
            catch { }
        }

        TasksStackPanel.Children.Remove(rowElement);
        TaskCountText.Text = TasksStackPanel.Children.Count.ToString();
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e) => RefreshTaskList();

    private void BtnTaskMgr_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _onClosedOrHidden();
        try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); } catch { }
    }

    private void BtnIsland_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _onClosedOrHidden();
        _toggleIslandAction();
    }

    private void BtnWidgets_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _onClosedOrHidden();
        _openWidgetsAction();
    }

    private void BtnStudio_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _onClosedOrHidden();
        _toggleSettingsAction();
    }

    private void BtnWinTaskbar_Click(object sender, RoutedEventArgs e)
    {
        TaskbarManager.SetNativeTaskbarVisibility(TaskbarManager.IsTaskbarHidden);
        BtnWinTaskbar.Content = TaskbarManager.IsTaskbarHidden ? "Show Bar" : "Hide Bar";
    }
}
