using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Taskpa.Models;
using Taskpa.Native;
using Taskpa.Services;
using Taskpa.UI;

namespace Taskpa.Views;

public partial class SmartDockWindow : Window
{
    private readonly DispatcherTimer _calendarTimer;
    private readonly DispatcherTimer _recycleBinTimer;
    private readonly DispatcherTimer _previewHideTimer;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _widgetTickTimer;
    private readonly Action _toggleIslandAction;
    private readonly Action _toggleClipboardAction;
    private readonly Action _toggleSettingsAction;
    private readonly Action _toggleLaunchpadAction;
    private readonly AppSettings _settings;
    private readonly WeatherService _weatherService;
    private readonly WindowTrackerService _windowTracker;
    private readonly AudioControlService _audioService;
    private readonly SystemMonitorService _monitorService;
    private readonly MediaService _mediaService;
    private readonly int? _fixedMonitorIndex;

    private readonly SpringPhysicsEngine _spring = new();
    private readonly List<Button> _allDockButtons = new();
    private readonly Dictionary<string, Button> _runningGroupButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Button, (PinnedAppItem Item, string ExeName, Border LedPill)> _pinnedButtons = new();
    private readonly Dictionary<Button, RunningAppGroup?> _pinnedActiveGroups = new();
    private readonly Dictionary<Button, string> _buttonSpringKey = new();
    private WindowPreviewPopup? _previewPopup;
    private TaskListPopup? _taskListPopup;
    private ControlFlyoutPopup? _controlFlyout;
    private WidgetGalleryWindow? _widgetGalleryWindow;
    private Button? _lastHoveredButton;
    private bool _hiddenByFullscreen;
    private bool _isAutoHidden;
    private bool _isContextMenuOpen;
    private DateTime? _cursorLeftHaloUtc;
    private int _springIdCounter;
    private Point _dragStartPoint;
    private Button? _draggedButton;
    private PinnedAppItem? _draggedPinnedItem;
    private bool _didDragReorder;
    private string _lastPinnedFingerprint = "";
    private string _lastWidgetsFingerprint = "";

    private TextBlock? _wWeatherIcon;
    private TextBlock? _wWeatherTemp;
    private Border? _wWeatherBorder;
    private TextBlock? _wCalWeekday;
    private TextBlock? _wCalShortDate;
    private TextBlock? _wClockText;
    private TextBlock? _wCpuText;
    private TextBlock? _wRamText;
    private Border? _wCpuBarFill;
    private Border? _wRamBarFill;
    private TextBlock? _wMediaTitle;
    private TextBlock? _wMediaPlayGlyph;
    private Image? _wMediaArt;
    private TextBlock? _wPomoText;
    private TextBlock? _wPomoPlayGlyph;
    private TextBlock? _wSwText;
    private TextBlock? _wSwPlayGlyph;
    private TextBlock? _wMuteGlyph;
    private TextBlock? _wDayProgPct;
    private readonly List<Border> _wDayProgDots = new();

    private WeatherInfo? _lastWeather;
    private MediaTrackInfo? _lastMedia;
    private SystemMetrics? _lastMetrics;
    private TimeSpan _pomoRemaining = TimeSpan.FromMinutes(25);
    private bool _pomoRunning;
    private TimeSpan _swElapsed = TimeSpan.Zero;
    private bool _swRunning;

    private bool IsTaskListOpen => (_taskListPopup != null && _taskListPopup.IsVisible) || (_controlFlyout != null && _controlFlyout.IsVisible);

    private static readonly SolidColorBrush ActivePillBrush;
    private static readonly SolidColorBrush RunningPillBrush;
    private static readonly SolidColorBrush MinimizedPillBrush;

    static SmartDockWindow()
    {
        ActivePillBrush = new SolidColorBrush(Color.FromRgb(248, 250, 252)); ActivePillBrush.Freeze();
        RunningPillBrush = new SolidColorBrush(Color.FromArgb(190, 203, 213, 225)); RunningPillBrush.Freeze();
        MinimizedPillBrush = new SolidColorBrush(Color.FromArgb(110, 148, 163, 184)); MinimizedPillBrush.Freeze();
    }

    public SmartDockWindow(
        Action toggleIslandAction,
        Action toggleClipboardAction,
        Action toggleSettingsAction,
        Action toggleLaunchpadAction,
        AppSettings settings,
        WeatherService weatherService,
        WindowTrackerService windowTracker,
        AudioControlService audioService,
        SystemMonitorService monitorService,
        MediaService mediaService,
        int? fixedMonitorIndex = null)
    {
        InitializeComponent();

        _toggleIslandAction = toggleIslandAction;
        _toggleClipboardAction = toggleClipboardAction;
        _toggleSettingsAction = toggleSettingsAction;
        _toggleLaunchpadAction = toggleLaunchpadAction;
        _settings = settings;
        _weatherService = weatherService;
        _windowTracker = windowTracker;
        _audioService = audioService;
        _monitorService = monitorService;
        _mediaService = mediaService;
        _fixedMonitorIndex = fixedMonitorIndex;

        _calendarTimer = new DispatcherTimer(DispatcherPriority.Background);
        _calendarTimer.Tick += (s, e) => UpdateCalendarAndClockWidgets();

        _widgetTickTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _widgetTickTimer.Tick += (_, _) => OnWidgetSecondTick();

        _recycleBinTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
        _recycleBinTimer.Tick += (s, e) => UpdateRecycleBinState();
        _recycleBinTimer.Start();

        _previewHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _previewHideTimer.Tick += (s, e) =>
        {
            _previewHideTimer.Stop();
            if (_previewPopup != null && !_previewPopup.IsPointerInside && !DockInteractiveArea.IsMouseOver)
            {
                _previewPopup.HidePopup();
                ScheduleAutoHideIfNeeded();
            }
        };

        _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _autoHideTimer.Tick += (s, e) =>
        {
            if (!_settings.DockAutoHide || _isAutoHidden || _isContextMenuOpen || IsTaskListOpen)
            {
                _cursorLeftHaloUtc = null;
                _autoHideTimer.Stop();
                return;
            }
            if (IsCursorInsideDockHalo(26) || (_previewPopup?.IsPointerInside ?? false))
            {
                _cursorLeftHaloUtc = null;
                return;
            }

            _cursorLeftHaloUtc ??= DateTime.UtcNow;
            if ((DateTime.UtcNow - _cursorLeftHaloUtc.Value).TotalMilliseconds < 1400)
            {
                return;
            }

            _cursorLeftHaloUtc = null;
            _autoHideTimer.Stop();
            TryAutoHideNow();
        };

        _settings.SettingsChanged += ApplySettings;
        _windowTracker.GroupsChanged += OnRunningGroupsChanged;
        _windowTracker.FullscreenStateChanged += OnFullscreenChanged;
        _weatherService.WeatherUpdated += OnDockWeatherUpdated;
        _monitorService.MetricsUpdated += OnDockMetricsUpdated;
        _mediaService.TrackChanged += OnDockMediaUpdated;
        _audioService.VolumeChanged += OnDockVolumeChanged;

        _spring.Register("dock.slideY", 0.0, 19.0, 0.25, v => DockSlideTransform.Y = v);
        _spring.Register("dock.opacity", 1.0, 18.0, 0.01, v => DockSlideContainer.Opacity = Math.Clamp(v, 0.0, 1.0));
        _spring.Register("badge.opacity", 0.0, 22.0, 0.01, v => FloatingHoverBadge.Opacity = Math.Clamp(v, 0, 1));

        Loaded += SmartDockWindow_Loaded;
        SizeChanged += (s, e) => UpdatePosition();
        Drop += SmartDockWindow_Drop;
        DragOver += SmartDockWindow_DragOver;
        Closed += SmartDockWindow_Closed;
    }

    private void SmartDockWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _previewPopup = new WindowPreviewPopup(_settings);
        _previewPopup.MouseLeave += (s, ev) => _previewHideTimer.Start();

        var helper = new WindowInteropHelper(this);
        Win32.MakeToolWindow(helper.Handle, noActivate: true);

        RebuildPinnedApps();
        UpdateCalendarAndClockWidgets();
        UpdateRecycleBinState();
        OnDockMetricsUpdated(_monitorService.CurrentMetrics);
        ApplySettings();
        OnRunningGroupsChanged(_windowTracker.Groups);

        if (_settings.DockAutoHide)
        {
            var initialHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
            initialHide.Tick += (s, ev) =>
            {
                initialHide.Stop();
                TryAutoHideNow();
            };
            initialHide.Start();
        }
    }

    private void SmartDockWindow_Closed(object? sender, EventArgs e)
    {
        _calendarTimer.Stop();
        _recycleBinTimer.Stop();
        _previewHideTimer.Stop();
        _autoHideTimer.Stop();
        _widgetTickTimer.Stop();
        _spring.Dispose();
        _previewPopup?.Close();
        _taskListPopup?.Close();
        _controlFlyout?.Close();
        _widgetGalleryWindow?.Close();
        _settings.SettingsChanged -= ApplySettings;
        _windowTracker.GroupsChanged -= OnRunningGroupsChanged;
        _windowTracker.FullscreenStateChanged -= OnFullscreenChanged;
        _weatherService.WeatherUpdated -= OnDockWeatherUpdated;
        _monitorService.MetricsUpdated -= OnDockMetricsUpdated;
        _mediaService.TrackChanged -= OnDockMediaUpdated;
        _audioService.VolumeChanged -= OnDockVolumeChanged;
    }

    private bool IsCursorInsideDockHalo(int marginPx = 26)
    {
        try
        {
            if (!Win32.GetCursorPos(out var pt)) return false;
            var topLeft = DockBorder.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(this);
            double wPx = (DockBorder.ActualWidth > 0 ? DockBorder.ActualWidth : 460) * dpi.DpiScaleX;
            double hPx = (DockBorder.ActualHeight > 0 ? DockBorder.ActualHeight : 70) * dpi.DpiScaleY;

            return pt.X >= topLeft.X - marginPx &&
                   pt.X <= topLeft.X + wPx + marginPx &&
                   pt.Y >= topLeft.Y - (marginPx + 42) &&
                   pt.Y <= topLeft.Y + hPx + marginPx;
        }
        catch
        {
            return DockInteractiveArea.IsMouseOver;
        }
    }

    private void DockRevealTrigger_MouseEnter(object sender, MouseEventArgs e)
    {
        _autoHideTimer.Stop();
        RevealDock();
    }

    private void DockInteractiveArea_MouseEnter(object sender, MouseEventArgs e)
    {
        _autoHideTimer.Stop();
        RevealDock();
    }

    public void RevealDock()
    {
        if (!_isAutoHidden) return;
        _isAutoHidden = false;
        DockSlideContainer.IsHitTestVisible = true;

        _spring.SetTarget("dock.slideY", 0.0, 28.0);
        _spring.SetTarget("dock.opacity", 1.0, 28.0);
    }

    private void ScheduleAutoHideIfNeeded()
    {
        if (!_settings.DockAutoHide) return;
        if (_isContextMenuOpen || IsTaskListOpen || (_previewPopup?.IsPointerInside ?? false)) return;
        if (!_autoHideTimer.IsEnabled) _autoHideTimer.Start();
    }

    private void TryAutoHideNow()
    {
        if (!_settings.DockAutoHide || _isAutoHidden) return;
        if (_isContextMenuOpen || IsTaskListOpen || IsCursorInsideDockHalo(26) || (_previewPopup?.IsPointerInside ?? false)) return;

        _isAutoHidden = true;
        DockSlideContainer.IsHitTestVisible = false;
        _spring.SetTarget("badge.opacity", 0.0);

        bool isTop = string.Equals(_settings.DockPosition, "Top", StringComparison.OrdinalIgnoreCase);
        _spring.SetTarget("dock.slideY", isTop ? -104.0 : 104.0, 18.0);
        _spring.SetTarget("dock.opacity", 0.0, 20.0);
    }

    public void ApplySettings()
    {
        Dispatcher.BeginInvoke(() =>
        {
            var palette = _settings.BuildGlassPalette();
            bool fullWidth = string.Equals(_settings.TaskbarStyle, "FullWidthBar", StringComparison.OrdinalIgnoreCase);

            double op = Math.Clamp(_settings.DockOpacity, 0.0, 1.0);
            byte topAlpha = (byte)Math.Clamp((int)Math.Round(op * 255.0), 2, 255);
            byte botAlpha = (byte)Math.Clamp((int)Math.Round(Math.Min(1.0, op * 1.10) * 255.0), 4, 255);
            var frostedBg = new LinearGradientBrush(
                Color.FromArgb(topAlpha, 24, 30, 42),
                Color.FromArgb(botAlpha, 14, 18, 28),
                90);
            frostedBg.Freeze();
            DockBorder.Background = frostedBg;
            byte rimAlpha = (byte)Math.Clamp((int)Math.Round(44 + op * 76), 44, 128);
            DockBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(rimAlpha, 255, 255, 255));
            TopSpecularLayer.Background = palette.TopInnerGlowBrush;
            BottomDepthLayer.Background = palette.BottomInnerDepthBrush;
            TopSpecularLayer.Opacity = Math.Clamp(0.08 + op * 0.45, 0.08, 0.55);
            BottomDepthLayer.Opacity = Math.Clamp(0.05 + op * 0.35, 0.05, 0.40);

            double radius = fullWidth ? 0 : _settings.DockCornerRadius;
            double innerRadius = Math.Max(0, radius - 1);
            OuterHaloBorder.Height = Math.Clamp(_settings.DockHeight, 56, 86);
            DockBorder.CornerRadius = new CornerRadius(radius);
            OuterHaloBorder.CornerRadius = new CornerRadius(fullWidth ? 0 : radius + 2);
            OuterHaloBorder.Margin = fullWidth ? new Thickness(0) : new Thickness(6, 0, 6, 6);
            TopSpecularLayer.CornerRadius = new CornerRadius(innerRadius);
            BottomDepthLayer.CornerRadius = new CornerRadius(innerRadius);

            bool isTop = string.Equals(_settings.DockPosition, "Top", StringComparison.OrdinalIgnoreCase);
            DockRevealTrigger.VerticalAlignment = isTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;

            if (!_settings.DockAutoHide && _isAutoHidden)
            {
                RevealDock();
            }

            if (fullWidth)
            {
                DockSlideContainer.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
            else
            {
                DockSlideContainer.HorizontalAlignment = HorizontalAlignment.Center;
            }

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                Win32.SetGhostMode(hwnd, _settings.GhostMode);
                LiquidGlassBackdrop.ApplyGpuBlurBehind(hwnd, palette.AcrylicTintAbgr, _settings.EnableGpuBackdrop && fullWidth);
            }

            string pinnedFp = string.Join("|", _settings.PinnedApps.Select(p => $"{p.Id}:{p.Target}:{p.Name}"));
            if (!string.Equals(pinnedFp, _lastPinnedFingerprint, StringComparison.Ordinal))
            {
                _lastPinnedFingerprint = pinnedFp;
                RebuildPinnedApps();
            }

            var widgetIds = _settings.DockWidgets ?? AppSettings.CreateDefaultDockWidgets();
            string widgetsFp = string.Join("|", widgetIds);
            if (!string.Equals(widgetsFp, _lastWidgetsFingerprint, StringComparison.Ordinal))
            {
                _lastWidgetsFingerprint = widgetsFp;
                RebuildDockWidgets();
            }

            UpdatePosition();
        });
    }

    private int ResolveMonitorIndex() => _fixedMonitorIndex ?? (_settings.TargetMonitorIndex < 0 ? 0 : _settings.TargetMonitorIndex);

    private void UpdatePosition()
    {

        var mon = MonitorHelper.GetTargetMonitor(ResolveMonitorIndex());
        bool fullWidth = string.Equals(_settings.TaskbarStyle, "FullWidthBar", StringComparison.OrdinalIgnoreCase);
        bool isTop = string.Equals(_settings.DockPosition, "Top", StringComparison.OrdinalIgnoreCase);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            double visualScaleY = VisualTreeHelper.GetDpi(this).DpiScaleY;
            double safeScaleY = Math.Max(mon.DpiScaleY, visualScaleY);
            int pxW = mon.WidthPx;
            int pxH = (int)Math.Round(Height * safeScaleY);
            int bottomPx = (TaskbarManager.IsTaskbarHidden || _settings.DockAutoHide)
                ? mon.MonitorPx.Bottom
                : mon.WorkAreaPx.Bottom;
            int pxLeft = mon.MonitorPx.Left;
            int pxTop = isTop ? mon.WorkAreaPx.Top : bottomPx - pxH;

            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, pxLeft, pxTop, pxW, pxH, Win32.SWP_NOACTIVATE);
            Topmost = true;

            int barPx = (int)Math.Round(74 * mon.DpiScaleY);
            TaskbarManager.UpdateAppBarReservation(hwnd, _settings.ReserveWorkArea && fullWidth && !_settings.DockAutoHide, isTop, barPx, mon.MonitorPx);
        }
        else
        {
            double workAreaBottom = TaskbarManager.IsTaskbarHidden || _settings.DockAutoHide
                ? mon.MonitorDip.Bottom
                : mon.WorkAreaDip.Bottom;
            Width = mon.MonitorDip.Width;
            Left = mon.MonitorDip.Left;
            Top = isTop ? mon.WorkAreaDip.Top : workAreaBottom - Height;
            Topmost = true;
        }
    }

    private void OnFullscreenChanged(bool isFullscreen)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_settings.AutoHideOnFullscreen)
            {
                if (_hiddenByFullscreen)
                {
                    _hiddenByFullscreen = false;
                    Visibility = Visibility.Visible;
                }
                return;
            }

            if (isFullscreen && !_hiddenByFullscreen)
            {
                _hiddenByFullscreen = true;
                _previewPopup?.HidePopup();
                _taskListPopup?.Hide();
                _controlFlyout?.Hide();
                Visibility = Visibility.Collapsed;
            }
            else if (!isFullscreen && _hiddenByFullscreen)
            {
                _hiddenByFullscreen = false;
                Visibility = Visibility.Visible;
                AssertTopmostZOrder();
            }
        });
    }

    private void AssertTopmostZOrder()
    {
        if (_hiddenByFullscreen) return;
        Topmost = true;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }
    }

    private void RebuildPinnedApps()
    {
        foreach (var child in PinnedAppsPanel.Children)
            if (child is Button oldBtn) UnregisterSpringForButton(oldBtn);

        PinnedAppsPanel.Children.Clear();
        _pinnedButtons.Clear();
        _pinnedActiveGroups.Clear();

        foreach (var item in _settings.PinnedApps)
        {
            var btn = new Button
            {
                Style = (Style)FindResource("DockItemStyle"),
                Tag = item.Name,
                DataContext = item
            };

            var grid = new Grid();
            var img = new Image
            {
                Margin = new Thickness(4, 4, 4, 7),
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

            ImageSource? icon = IconExtractorService.GetIconForFile(item.Target);
            if (icon == null && !string.IsNullOrWhiteSpace(item.ThemeIconKey))
            {
                icon = IconExtractorService.GetThemeIcon(item.ThemeIconKey + "_dark")
                    ?? IconExtractorService.GetThemeIcon(item.ThemeIconKey);
            }
            img.Source = icon;

            var led = new Border
            {
                Height = 4.5,
                Width = 4.5,
                CornerRadius = new CornerRadius(2.25),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Visibility = Visibility.Collapsed
            };

            grid.Children.Add(img);
            grid.Children.Add(led);
            btn.Content = grid;

            string resolvedExe = System.IO.Path.GetFileName(IconExtractorService.ResolveExecutablePath(item.Target));
            _pinnedButtons[btn] = (item, resolvedExe, led);
            _pinnedActiveGroups[btn] = null;

            var captured = item;
            btn.Click += (s, e) =>
            {
                if (_didDragReorder)
                {
                    _didDragReorder = false;
                    return;
                }
                PlayJumpAnimation(btn);
                _previewPopup?.HidePopup();

                if (_pinnedActiveGroups.TryGetValue(btn, out var activeGroup) && activeGroup != null && activeGroup.Windows.Count > 0)
                {
                    ActivateOrToggleGroup(activeGroup);
                }
                else
                {
                    SafeLaunch(captured.Target, captured.Arguments);
                }
            };
            btn.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (_pinnedActiveGroups.TryGetValue(btn, out var activeGroup) && activeGroup != null)
                    ShowRunningGroupContextMenu(activeGroup);
                else
                    ShowPinnedContextMenu(captured);
            };

            btn.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (_settings.LockDockIcons) return;
                _dragStartPoint = e.GetPosition(PinnedAppsPanel);
                _draggedButton = btn;
                _draggedPinnedItem = captured;
                _didDragReorder = false;
            };
            btn.PreviewMouseMove += (s, e) =>
            {
                if (_settings.LockDockIcons || _draggedButton != btn || _draggedPinnedItem != captured || e.LeftButton != MouseButtonState.Pressed) return;
                var curPos = e.GetPosition(PinnedAppsPanel);
                if (!_didDragReorder)
                {
                    if (Math.Abs(curPos.X - _dragStartPoint.X) < 10) return;
                    _didDragReorder = true;
                    btn.Opacity = 0.72;
                    btn.CaptureMouse();
                }

                int currentIdx = PinnedAppsPanel.Children.IndexOf(btn);
                if (currentIdx < 0) return;

                for (int i = 0; i < PinnedAppsPanel.Children.Count; i++)
                {
                    if (i == currentIdx || PinnedAppsPanel.Children[i] is not Button sibling) continue;
                    var sibLeft = sibling.TranslatePoint(new Point(0, 0), PinnedAppsPanel).X;
                    double sibCenter = sibLeft + sibling.ActualWidth / 2.0;

                    bool moveLeft = i < currentIdx && curPos.X < sibCenter;
                    bool moveRight = i > currentIdx && curPos.X > sibCenter;
                    if (moveLeft || moveRight)
                    {
                        PinnedAppsPanel.Children.RemoveAt(currentIdx);
                        PinnedAppsPanel.Children.Insert(i, btn);

                        int modelOld = _settings.PinnedApps.IndexOf(captured);
                        if (modelOld >= 0 && i < _settings.PinnedApps.Count)
                        {
                            _settings.PinnedApps.RemoveAt(modelOld);
                            _settings.PinnedApps.Insert(i, captured);
                        }
                        RebuildDockButtonList();
                        break;
                    }
                }
            };
            btn.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (_draggedButton != btn) return;
                bool wasDragging = _didDragReorder;
                _draggedButton = null;
                _draggedPinnedItem = null;
                btn.Opacity = 1.0;

                if (wasDragging)
                {
                    if (btn.IsMouseCaptured) btn.ReleaseMouseCapture();
                    e.Handled = true;
                    _lastPinnedFingerprint = string.Join("|", _settings.PinnedApps.Select(p => $"{p.Id}:{p.Target}:{p.Name}"));
                    _settings.Save();
                    _didDragReorder = false;
                }
            };

            EnsureSpringTransform(btn);
            PinnedAppsPanel.Children.Add(btn);
        }

        RebuildDockButtonList();
        OnRunningGroupsChanged(_windowTracker.Groups);
    }

    private void ShowPinnedContextMenu(PinnedAppItem item)
    {
        var menu = CreateTrackedContextMenu();
        var openItem = new MenuItem { Header = $"Open {item.Name}" };
        openItem.Click += (s, e) => SafeLaunch(item.Target, item.Arguments);

        var unpinItem = new MenuItem { Header = "Remove from Dock" };
        unpinItem.Click += (s, e) =>
        {
            _settings.PinnedApps.RemoveAll(p => p.Id == item.Id && p.Target == item.Target);
            _settings.Save();
        };

        menu.Items.Add(openItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(unpinItem);
        menu.IsOpen = true;
    }

    private void SmartDockWindow_DragOver(object sender, DragEventArgs e)
    {
        RevealDock();
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void SmartDockWindow_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;

        bool changed = false;
        foreach (string file in files)
        {
            if (string.IsNullOrWhiteSpace(file)) continue;
            string name = System.IO.Path.GetFileNameWithoutExtension(file);
            if (_settings.PinnedApps.Any(p => string.Equals(p.Target, file, StringComparison.OrdinalIgnoreCase)))
                continue;

            _settings.PinnedApps.Add(new PinnedAppItem
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = name,
                Target = file,
                ThemeIconKey = ""
            });
            changed = true;
        }

        if (changed) _settings.Save();
    }

    private void OnRunningGroupsChanged(IReadOnlyList<RunningAppGroup> groups)
    {
        Dispatcher.BeginInvoke(() =>
        {

            foreach (var kv in _pinnedButtons)
            {
                _pinnedActiveGroups[kv.Key] = null;
                kv.Value.LedPill.Visibility = Visibility.Collapsed;
                kv.Key.DataContext = kv.Value.Item;
                kv.Key.Tag = kv.Value.Item.Name;
            }

            var activeUnpinnedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int unpinnedCount = 0;

            foreach (var group in groups)
            {
                string groupExe = !string.IsNullOrWhiteSpace(group.ProcessPath)
                    ? System.IO.Path.GetFileName(group.ProcessPath)
                    : "";

                Button? matchedPinned = null;
                if (!string.IsNullOrWhiteSpace(groupExe))
                {
                    foreach (var kv in _pinnedButtons)
                    {
                        if (!string.IsNullOrWhiteSpace(kv.Value.ExeName) &&
                            string.Equals(kv.Value.ExeName, groupExe, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedPinned = kv.Key;
                            break;
                        }
                    }
                }

                if (matchedPinned != null)
                {
                    var info = _pinnedButtons[matchedPinned];
                    _pinnedActiveGroups[matchedPinned] = group;
                    matchedPinned.DataContext = group;
                    matchedPinned.Tag = group.Windows.Count == 1 ? group.Windows[0].Title : $"{info.Item.Name} ({group.Windows.Count})";
                    info.LedPill.Visibility = Visibility.Visible;
                    UpdateRunningGroupIndicator(info.LedPill, group);
                    continue;
                }

                if (unpinnedCount++ >= 10) continue;
                activeUnpinnedKeys.Add(group.GroupKey);

                if (_runningGroupButtons.TryGetValue(group.GroupKey, out var existingBtn))
                {
                    UpdateRunningGroupButton(existingBtn, group);
                }
                else
                {
                    var btn = CreateRunningGroupButton(group);
                    _runningGroupButtons[group.GroupKey] = btn;
                    RunningAppsPanel.Children.Add(btn);
                }
            }

            var toRemove = _runningGroupButtons.Keys.Where(k => !activeUnpinnedKeys.Contains(k)).ToList();
            foreach (var key in toRemove)
            {
                var btn = _runningGroupButtons[key];
                UnregisterSpringForButton(btn);
                RunningAppsPanel.Children.Remove(btn);
                _runningGroupButtons.Remove(key);
            }

            RunningDivider.Visibility = _runningGroupButtons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            RebuildDockButtonList();
            AssertTopmostZOrder();
        });
    }

    private Button CreateRunningGroupButton(RunningAppGroup group)
    {
        var btn = new Button
        {
            Style = (Style)FindResource("DockItemStyle"),
            Tag = group.Windows.Count == 1 ? group.Windows[0].Title : $"{group.DisplayName} ({group.Windows.Count})",
            DataContext = group
        };

        var grid = new Grid();
        var img = new Image
        {
            Margin = new Thickness(4, 4, 4, 7),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

        img.Source = (!string.IsNullOrWhiteSpace(group.ProcessPath)
                ? IconExtractorService.GetIconForFile(group.ProcessPath)
                : null)
            ?? IconExtractorService.GetIconForWindow(group.PrimaryHwnd);

        var pill = new Border
        {
            Name = "LedPill",
            Height = 4.5,
            Width = 4.5,
            CornerRadius = new CornerRadius(2.25),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 0)
        };

        grid.Children.Add(img);
        grid.Children.Add(pill);
        btn.Content = grid;

        UpdateRunningGroupIndicator(pill, group);

        btn.Click += (s, e) =>
        {
            if (btn.DataContext is RunningAppGroup g && g.Windows.Count > 0)
            {
                PlayJumpAnimation(btn);
                _previewPopup?.HidePopup();
                ActivateOrToggleGroup(g);
            }
        };

        btn.MouseRightButtonUp += (s, e) =>
        {
            e.Handled = true;
            if (btn.DataContext is RunningAppGroup g)
                ShowRunningGroupContextMenu(g);
        };

        EnsureSpringTransform(btn);
        return btn;
    }

    private static void UpdateRunningGroupButton(Button btn, RunningAppGroup group)
    {
        btn.DataContext = group;
        btn.Tag = group.Windows.Count == 1 ? group.Windows[0].Title : $"{group.DisplayName} ({group.Windows.Count})";

        if (btn.Content is Grid grid && grid.Children.Count >= 2 && grid.Children[1] is Border pill)
        {
            UpdateRunningGroupIndicator(pill, group);
        }
    }

    private static void UpdateRunningGroupIndicator(Border pill, RunningAppGroup group)
    {

        pill.Width = 4.5;
        pill.Height = 4.5;
        pill.CornerRadius = new CornerRadius(2.25);
        pill.Background = group.IsActive ? ActivePillBrush : (group.AllMinimized ? MinimizedPillBrush : RunningPillBrush);
    }

    private static void ActivateOrToggleGroup(RunningAppGroup group)
    {
        if (group.Windows.Count == 0) return;

        IntPtr fg = Win32.GetForegroundWindow();
        if (group.Windows.Count == 1)
        {
            IntPtr target = group.Windows[0].Hwnd;
            if (Win32.IsIconic(target))
            {
                Win32.ForceForegroundWindow(target);
            }
            else if (fg == target)
            {
                Win32.ShowWindowAsync(target, Win32.SW_MINIMIZE);
            }
            else
            {
                Win32.ForceForegroundWindow(target);
            }
            return;
        }

        int activeIdx = -1;
        for (int i = 0; i < group.Windows.Count; i++)
        {
            if (group.Windows[i].Hwnd == fg)
            {
                activeIdx = i;
                break;
            }
        }

        IntPtr nextTarget = activeIdx >= 0
            ? group.Windows[(activeIdx + 1) % group.Windows.Count].Hwnd
            : group.PrimaryHwnd;
        Win32.ForceForegroundWindow(nextTarget);
    }

    private void ShowRunningGroupContextMenu(RunningAppGroup group)
    {
        var menu = CreateTrackedContextMenu();

        if (!string.IsNullOrWhiteSpace(group.ProcessPath))
        {
            bool isPinned = _settings.PinnedApps.Any(p => string.Equals(p.Target, group.ProcessPath, StringComparison.OrdinalIgnoreCase));
            var pinItem = new MenuItem { Header = isPinned ? "Remove from Dock" : "Keep in Dock" };
            pinItem.Click += (s, e) =>
            {
                if (isPinned)
                    _settings.PinnedApps.RemoveAll(p => string.Equals(p.Target, group.ProcessPath, StringComparison.OrdinalIgnoreCase));
                else
                    _settings.PinnedApps.Add(new PinnedAppItem
                    {
                        Id = Guid.NewGuid().ToString("N")[..8],
                        Name = group.DisplayName,
                        Target = group.ProcessPath
                    });
                _settings.Save();
            };
            menu.Items.Add(pinItem);
            menu.Items.Add(new Separator());
        }

        var restoreItem = new MenuItem { Header = "Show Window" };
        restoreItem.Click += (s, e) => Win32.ForceForegroundWindow(group.PrimaryHwnd);

        var minItem = new MenuItem { Header = "Minimize" };
        minItem.Click += (s, e) =>
        {
            foreach (var w in group.Windows) Win32.ShowWindow(w.Hwnd, Win32.SW_MINIMIZE);
        };

        var closeItem = new MenuItem { Header = group.Windows.Count > 1 ? $"Quit All ({group.Windows.Count})" : "Quit" };
        closeItem.Click += (s, e) =>
        {
            foreach (var w in group.Windows) Win32.PostMessage(w.Hwnd, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        };

        menu.Items.Add(restoreItem);
        menu.Items.Add(minItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(closeItem);
        menu.IsOpen = true;
    }

    private const double BaseIconSize = 54.0;
    private const double FisheyeRadiusPx = 168.0;

    private void EnsureSpringTransform(Button btn)
    {
        if (!_buttonSpringKey.TryGetValue(btn, out _))
        {
            var translate = new TranslateTransform(0, 0);
            btn.RenderTransform = translate;

            string key = $"btn_{++_springIdCounter}";
            _buttonSpringKey[btn] = key;

            _spring.Register($"{key}.sz", BaseIconSize, 17.5, 0.12, v =>
            {
                btn.Width = v;
                btn.Height = v;
            }, dampingRatio: 0.88);
            _spring.Register($"{key}.y", 0.0, 17.5, 0.08, v => translate.Y = v, dampingRatio: 0.88);
        }
    }

    private void UnregisterSpringForButton(Button btn)
    {
        if (_buttonSpringKey.TryGetValue(btn, out var key))
        {
            _spring.Unregister($"{key}.sz");
            _spring.Unregister($"{key}.y");
            _buttonSpringKey.Remove(btn);
        }
    }

    private void RebuildDockButtonList()
    {
        _allDockButtons.Clear();
        _allDockButtons.Add(BtnStart);

        foreach (var child in PinnedAppsPanel.Children)
            if (child is Button b) _allDockButtons.Add(b);

        foreach (var child in RunningAppsPanel.Children)
            if (child is Button b) _allDockButtons.Add(b);

        _allDockButtons.Add(BtnTrash);

        foreach (var btn in _allDockButtons)
            EnsureSpringTransform(btn);
    }

    private void DockBorder_MouseMove(object sender, MouseEventArgs e)
    {
        _previewHideTimer.Stop();
        _autoHideTimer.Stop();
        _cursorLeftHaloUtc = null;
        if (_isAutoHidden) RevealDock();

        var mousePos = e.GetPosition(DockInteractiveArea);
        double mouseX = mousePos.X;

        Button? hoveredIcon = null;
        double minIconX = double.MaxValue;
        double maxIconX = double.MinValue;
        var iconCenters = new double[_allDockButtons.Count];

        for (int i = 0; i < _allDockButtons.Count; i++)
        {
            var btn = _allDockButtons[i];
            if (!btn.IsVisible) { iconCenters[i] = -9999; continue; }

            if (btn.IsMouseOver) hoveredIcon = btn;

            try
            {
                var pt = btn.TranslatePoint(new Point(btn.ActualWidth / 2.0, 0), DockInteractiveArea);
                iconCenters[i] = pt.X;
                if (pt.X - btn.ActualWidth / 2.0 < minIconX) minIconX = pt.X - btn.ActualWidth / 2.0;
                if (pt.X + btn.ActualWidth / 2.0 > maxIconX) maxIconX = pt.X + btn.ActualWidth / 2.0;
            }
            catch
            {
                iconCenters[i] = -9999;
            }
        }

        bool insideIconZone = hoveredIcon != null || (mouseX >= minIconX - 18 && mouseX <= maxIconX + 18);

        double maxAdd = Math.Clamp((_settings.HoverMagnification - 1.0) * 105.0, 0.0, 34.0);

        for (int i = 0; i < _allDockButtons.Count; i++)
        {
            var btn = _allDockButtons[i];
            if (!btn.IsVisible || !_buttonSpringKey.TryGetValue(btn, out var key)) continue;

            if (insideIconZone && iconCenters[i] > -9000)
            {
                double dist = Math.Abs(mouseX - iconCenters[i]);

                double factor = dist < FisheyeRadiusPx
                    ? 0.5 * (1.0 + Math.Cos(Math.PI * dist / FisheyeRadiusPx))
                    : 0.0;

                _spring.SetTarget($"{key}.sz", BaseIconSize + maxAdd * factor);
                _spring.SetTarget($"{key}.y", -10.0 * factor);
            }
            else
            {
                _spring.SetTarget($"{key}.sz", BaseIconSize);
                _spring.SetTarget($"{key}.y", 0.0);
            }
        }

        if (hoveredIcon != null)
        {
            if (_lastHoveredButton != hoveredIcon)
            {
                _lastHoveredButton = hoveredIcon;

                if (_settings.EnableWindowPreviews && hoveredIcon.DataContext is RunningAppGroup group && _previewPopup != null)
                {
                    _spring.SetTarget("badge.opacity", 0.0);
                    var screenPx = hoveredIcon.PointToScreen(new Point(hoveredIcon.ActualWidth / 2.0, -14));
                    var mon = MonitorHelper.GetTargetMonitor(ResolveMonitorIndex());
                    bool openDown = string.Equals(_settings.DockPosition, "Top", StringComparison.OrdinalIgnoreCase);
                    _previewPopup.ShowForGroup(group, screenPx, mon, openDown);
                }
                else
                {
                    _previewPopup?.HidePopup();
                    ShowFloatingBadge(hoveredIcon);
                }
            }
            else if (FloatingHoverBadge.Opacity > 0.05)
            {

                ShowFloatingBadge(hoveredIcon);
            }
        }
        else
        {
            _lastHoveredButton = null;
            _spring.SetTarget("badge.opacity", 0.0);
            _previewHideTimer.Start();
        }
    }

    private void ShowFloatingBadge(Button btn)
    {
        string title = btn.Tag?.ToString() ?? "";
        if (string.IsNullOrWhiteSpace(title))
        {
            _spring.SetTarget("badge.opacity", 0.0);
            return;
        }

        HoverBadgeText.Text = title;
        FloatingHoverBadge.UpdateLayout();

        try
        {
            var center = btn.TranslatePoint(new Point(btn.ActualWidth / 2.0, 0), BadgeCanvas);
            double left = Math.Clamp(center.X - FloatingHoverBadge.ActualWidth / 2.0, 4, Math.Max(4, BadgeCanvas.ActualWidth - FloatingHoverBadge.ActualWidth - 4));
            double top = Math.Max(4, BadgeCanvas.ActualHeight - FloatingHoverBadge.ActualHeight - 4);
            Canvas.SetLeft(FloatingHoverBadge, left);
            Canvas.SetTop(FloatingHoverBadge, top);
            _spring.SetTarget("badge.opacity", 1.0);
        }
        catch { }
    }

    private void DockBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        _lastHoveredButton = null;
        _spring.SetTarget("badge.opacity", 0.0);
        _previewHideTimer.Start();

        foreach (var btn in _allDockButtons)
        {
            if (_buttonSpringKey.TryGetValue(btn, out var key))
            {
                _spring.SetTarget($"{key}.sz", BaseIconSize);
                _spring.SetTarget($"{key}.y", 0.0);
            }
        }

        ScheduleAutoHideIfNeeded();
    }

    private void PlayJumpAnimation(Button btn)
    {
        if (!_buttonSpringKey.TryGetValue(btn, out var key)) return;
        _spring.Snap($"{key}.y", -22.0);
        _spring.SetTarget($"{key}.y", 0.0, 14.0);
    }

    public void OpenWidgetGallery()
    {
        if (_widgetGalleryWindow == null || !_widgetGalleryWindow.IsLoaded)
        {
            _widgetGalleryWindow = new WidgetGalleryWindow(_settings);
        }
        _widgetGalleryWindow.Show();
        _widgetGalleryWindow.WindowState = WindowState.Normal;
        _widgetGalleryWindow.Activate();
    }

    private void RebuildDockWidgets()
    {
        DockWidgetsPanel.Children.Clear();
        _wWeatherIcon = null; _wWeatherTemp = null; _wWeatherBorder = null;
        _wCalWeekday = null; _wCalShortDate = null;
        _wClockText = null;
        _wCpuText = null; _wRamText = null; _wCpuBarFill = null; _wRamBarFill = null;
        _wMediaTitle = null; _wMediaPlayGlyph = null; _wMediaArt = null;
        _wPomoText = null; _wPomoPlayGlyph = null;
        _wSwText = null; _wSwPlayGlyph = null;
        _wMuteGlyph = null;
        _wDayProgPct = null;
        _wDayProgDots.Clear();

        var ids = _settings.DockWidgets ?? AppSettings.CreateDefaultDockWidgets();
        foreach (string id in ids)
        {
            UIElement? widget = id.ToLowerInvariant() switch
            {
                "weather" => CreateWeatherWidget(),
                "calendar" => CreateCalendarWidget(),
                "clock" => CreateClockWidget(),
                "day_progress" => CreateDayProgressWidget(),
                "pomodoro" => CreatePomodoroWidget(),
                "stopwatch" => CreateStopwatchWidget(),
                "system_stats" => CreateSystemStatsWidget(),
                "storage" => CreateStorageWidget(),
                "quick_toggles" => CreateQuickTogglesWidget(),
                "now_playing" => CreateNowPlayingWidget(),
                _ => null
            };
            if (widget != null)
            {
                AttachWidgetContextMenu(widget, id);
                DockWidgetsPanel.Children.Add(widget);
            }
        }

        UpdateCalendarAndClockWidgets();
        if (_lastWeather != null) OnDockWeatherUpdated(_lastWeather);
        if (_lastMetrics != null) OnDockMetricsUpdated(_lastMetrics);
        if (_lastMedia != null) OnDockMediaUpdated(_lastMedia);
        UpdateWidgetTimerState();
    }

    private void AttachWidgetContextMenu(UIElement widget, string widgetId)
    {
        if (widget is FrameworkElement fe)
        {
            fe.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                var menu = CreateTrackedContextMenu();
                var galleryItem = new MenuItem { Header = "Widgets Gallery..." };
                galleryItem.Click += (_, _) => OpenWidgetGallery();
                var removeItem = new MenuItem { Header = "Remove Widget" };
                removeItem.Click += (_, _) =>
                {
                    _settings.DockWidgets?.RemoveAll(w => string.Equals(w, widgetId, StringComparison.OrdinalIgnoreCase));
                    _settings.Save();
                };
                menu.Items.Add(galleryItem);
                menu.Items.Add(new Separator());
                menu.Items.Add(removeItem);
                menu.IsOpen = true;
            };
        }
    }

    private static Border CreateGlassWidgetPill(double? width = null, double padX = 12) => new()
    {
        Width = width ?? double.NaN,
        Height = 52,
        CornerRadius = new CornerRadius(14),
        Background = new SolidColorBrush(Color.FromArgb(64, 18, 24, 36)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(62, 255, 255, 255)),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(padX, 0, padX, 0),
        Margin = new Thickness(3, 0, 3, 2),
        VerticalAlignment = VerticalAlignment.Bottom,
        Cursor = Cursors.Hand
    };

    private UIElement CreateWeatherWidget()
    {
        var border = new Border
        {
            Width = 54, Height = 52,
            CornerRadius = new CornerRadius(14),
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(4, 0, 3, 2),
            VerticalAlignment = VerticalAlignment.Bottom,
            ClipToBounds = true,
            Cursor = Cursors.Hand,
            ToolTip = "Live Weather (Click to refresh)",
            Background = new LinearGradientBrush(Color.FromArgb(188, 56, 189, 248), Color.FromArgb(205, 29, 78, 216), 90)
        };
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _wWeatherIcon = new TextBlock { Text = _lastWeather?.Icon ?? "⛅", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -2, 0, -1) };
        _wWeatherTemp = new TextBlock { Text = (_lastWeather?.Temperature ?? "28°C").Replace("C", ""), Foreground = Brushes.White, FontSize = 12.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(_wWeatherIcon);
        sp.Children.Add(_wWeatherTemp);
        border.Child = sp;
        border.MouseLeftButtonUp += (_, e) => { e.Handled = true; _ = _weatherService.RefreshWeatherAsync(); };
        _wWeatherBorder = border;
        return border;
    }

    private UIElement CreateCalendarWidget()
    {
        var now = DateTime.Now;
        var card = new Border
        {
            Width = 54,
            Height = 52,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(200, 22, 26, 36)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(68, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(3, 0, 3, 2),
            VerticalAlignment = VerticalAlignment.Bottom,
            ClipToBounds = true,
            Cursor = Cursors.Hand,
            ToolTip = now.ToString("dddd, dd/MM/yyyy")
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var topBand = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(225, 29, 72)),
            CornerRadius = new CornerRadius(13, 13, 0, 0)
        };
        _wCalWeekday = new TextBlock
        {
            Text = $"T{now.Month}",
            Foreground = Brushes.White,
            FontSize = 9.5,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        topBand.Child = _wCalWeekday;
        Grid.SetRow(topBand, 0);

        _wCalShortDate = new TextBlock
        {
            Text = now.Day.ToString("00"),
            Foreground = Brushes.White,
            FontSize = 18.5,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -1, 0, 0)
        };
        Grid.SetRow(_wCalShortDate, 1);

        grid.Children.Add(topBand);
        grid.Children.Add(_wCalShortDate);
        card.Child = grid;
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; SafeLaunch("outlookcal:"); };
        return card;
    }

    private UIElement CreateClockWidget()
    {
        var pill = CreateGlassWidgetPill(padX: 13);
        pill.ToolTip = "Local Time";
        _wClockText = new TextBlock { Text = DateTime.Now.ToString("HH:mm"), Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        pill.Child = _wClockText;
        return pill;
    }

    private UIElement CreateDayProgressWidget()
    {
        var pill = CreateGlassWidgetPill(padX: 11);
        pill.ToolTip = "Day Progress";
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var dotsRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _wDayProgDots.Clear();
        for (int i = 0; i < 10; i++)
        {
            var dot = new Border { Width = 5.5, Height = 5.5, CornerRadius = new CornerRadius(3), Margin = new Thickness(1.5, 0, 1.5, 0), Background = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)) };
            _wDayProgDots.Add(dot);
            dotsRow.Children.Add(dot);
        }
        _wDayProgPct = new TextBlock { Text = "50%", Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)), FontSize = 10, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        sp.Children.Add(dotsRow);
        sp.Children.Add(_wDayProgPct);
        pill.Child = sp;
        return pill;
    }

    private UIElement CreatePomodoroWidget()
    {
        var pill = CreateGlassWidgetPill(padX: 10);
        pill.ToolTip = "Pomodoro Focus (Click to start/pause · Right-click to remove)";
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        left.Children.Add(new TextBlock { Text = "FOCUS", Foreground = new SolidColorBrush(Color.FromRgb(251, 113, 133)), FontSize = 8.5, FontWeight = FontWeights.Bold });
        _wPomoText = new TextBlock { Text = $"{(int)_pomoRemaining.TotalMinutes:00}:{_pomoRemaining.Seconds:00}", Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.Bold };
        left.Children.Add(_wPomoText);

        var playCircle = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromRgb(225, 29, 72)), VerticalAlignment = VerticalAlignment.Center };
        _wPomoPlayGlyph = new TextBlock { Text = _pomoRunning ? "\uE769" : "\uE768", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = Brushes.White, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        playCircle.Child = _wPomoPlayGlyph;

        row.Children.Add(left);
        row.Children.Add(playCircle);
        pill.Child = row;
        pill.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_pomoRemaining <= TimeSpan.Zero) _pomoRemaining = TimeSpan.FromMinutes(25);
            _pomoRunning = !_pomoRunning;
            if (_wPomoPlayGlyph != null) _wPomoPlayGlyph.Text = _pomoRunning ? "\uE769" : "\uE768";
            UpdateWidgetTimerState();
        };
        return pill;
    }

    private UIElement CreateStopwatchWidget()
    {
        var pill = CreateGlassWidgetPill(padX: 10);
        pill.ToolTip = "Stopwatch (Click to start/pause)";
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        left.Children.Add(new TextBlock { Text = "TIMER", Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36)), FontSize = 8.5, FontWeight = FontWeights.Bold });
        _wSwText = new TextBlock { Text = $"{(int)_swElapsed.TotalMinutes}:{_swElapsed.Seconds:00}", Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.Bold };
        left.Children.Add(_wSwText);

        var playCircle = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromRgb(217, 119, 6)), VerticalAlignment = VerticalAlignment.Center };
        _wSwPlayGlyph = new TextBlock { Text = _swRunning ? "\uE769" : "\uE768", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = Brushes.White, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        playCircle.Child = _wSwPlayGlyph;

        row.Children.Add(left);
        row.Children.Add(playCircle);
        pill.Child = row;
        pill.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _swRunning = !_swRunning;
            if (_wSwPlayGlyph != null) _wSwPlayGlyph.Text = _swRunning ? "\uE769" : "\uE768";
            UpdateWidgetTimerState();
        };
        return pill;
    }

    private UIElement CreateSystemStatsWidget()
    {
        var pill = CreateGlassWidgetPill(width: 112, padX: 10);
        pill.ToolTip = "CPU & RAM Usage (Click to open Task Manager)";
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        var cpuRow = new Grid { Margin = new Thickness(0, 0, 0, 3) };
        cpuRow.Children.Add(new TextBlock { Text = "CPU", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 9.5, FontWeight = FontWeights.SemiBold });
        _wCpuText = new TextBlock { Text = "0%", Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
        cpuRow.Children.Add(_wCpuText);
        var cpuTrack = new Border { Height = 3.5, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Margin = new Thickness(0, 0, 0, 5) };
        _wCpuBarFill = new Border { Height = 3.5, Width = 14, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromRgb(56, 189, 248)), HorizontalAlignment = HorizontalAlignment.Left };
        cpuTrack.Child = _wCpuBarFill;

        var ramRow = new Grid { Margin = new Thickness(0, 0, 0, 3) };
        ramRow.Children.Add(new TextBlock { Text = "RAM", Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), FontSize = 9.5, FontWeight = FontWeights.SemiBold });
        _wRamText = new TextBlock { Text = "0%", Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
        ramRow.Children.Add(_wRamText);
        var ramTrack = new Border { Height = 3.5, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) };
        _wRamBarFill = new Border { Height = 3.5, Width = 32, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromRgb(167, 139, 250)), HorizontalAlignment = HorizontalAlignment.Left };
        ramTrack.Child = _wRamBarFill;

        sp.Children.Add(cpuRow);
        sp.Children.Add(cpuTrack);
        sp.Children.Add(ramRow);
        sp.Children.Add(ramTrack);
        pill.Child = sp;
        pill.MouseLeftButtonUp += (_, e) => { e.Handled = true; SafeLaunch("taskmgr.exe"); };
        return pill;
    }

    private UIElement CreateStorageWidget()
    {
        var pill = CreateGlassWidgetPill(width: 118, padX: 10);
        pill.ToolTip = "System Drive Storage (Click to open This PC)";

        string freeText = "C: -- GB";
        double usedRatio = 0.5;
        string pctText = "50%";
        try
        {
            var drive = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            if (drive.IsReady && drive.TotalSize > 0)
            {
                double freeGb = drive.AvailableFreeSpace / (1024.0 * 1024 * 1024);
                usedRatio = Math.Clamp(1.0 - (double)drive.AvailableFreeSpace / drive.TotalSize, 0.05, 1.0);
                freeText = $"{freeGb:0} GB free";
                pctText = $"{usedRatio * 100:0}%";
            }
        }
        catch { }

        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var topRow = new Grid();
        topRow.Children.Add(new TextBlock { Text = "Storage", Foreground = new SolidColorBrush(Color.FromRgb(251, 146, 60)), FontSize = 9.5, FontWeight = FontWeights.Bold });
        topRow.Children.Add(new TextBlock { Text = pctText, Foreground = Brushes.White, FontSize = 9.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right });

        var valText = new TextBlock { Text = freeText, Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 1, 0, 4) };
        var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) };
        track.Child = new Border { Height = 4, Width = Math.Round(96 * usedRatio), CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromRgb(251, 146, 60)), HorizontalAlignment = HorizontalAlignment.Left };

        sp.Children.Add(topRow);
        sp.Children.Add(valText);
        sp.Children.Add(track);
        pill.Child = sp;
        pill.MouseLeftButtonUp += (_, e) => { e.Handled = true; SafeLaunch("explorer.exe", "shell:MyComputerFolder"); };
        return pill;
    }

    private void OpenControlFlyout(ControlFlyoutMode mode, FrameworkElement anchor)
    {
        _autoHideTimer.Stop();
        _controlFlyout ??= new ControlFlyoutPopup(
            _audioService,
            _mediaService,
            _monitorService,
            onClosedOrHidden: () => ScheduleAutoHideIfNeeded());

        bool openDown = string.Equals(_settings.DockPosition, "Top", StringComparison.OrdinalIgnoreCase);
        var btnCenterPx = anchor.PointToScreen(new Point(anchor.ActualWidth / 2.0, 0));
        var dockEdgePx = DockBorder.PointToScreen(new Point(0, openDown ? DockBorder.ActualHeight : 0));
        var anchorPx = new Point(btnCenterPx.X, dockEdgePx.Y);
        var mon = MonitorHelper.GetTargetMonitor(ResolveMonitorIndex());
        _controlFlyout.ToggleModeAt(mode, anchorPx, mon, openDown);
    }

    private UIElement CreateQuickTogglesWidget()
    {
        var pill = CreateGlassWidgetPill(padX: 7);
        pill.ToolTip = "Wi-Fi · Bluetooth · Sound · Control Center";
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var iconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        Border MakeBtn(string glyph, string tip, Action<Border> onClick, out TextBlock tb)
        {
            var b = new Border
            {
                Width = 32, Height = 32,
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                Margin = new Thickness(2.5, 0, 2.5, 0),
                Cursor = Cursors.Hand,
                ToolTip = tip
            };
            tb = new TextBlock { Text = glyph, FontFamily = iconFont, Foreground = Brushes.White, FontSize = 13.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            b.Child = tb;
            b.MouseEnter += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
            b.MouseLeave += (_, _) => b.Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            b.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(b); };
            return b;
        }

        row.Children.Add(MakeBtn("\uE701", "Wi-Fi Networks", _ => SafeLaunch("ms-availablenetworks:"), out _));
        row.Children.Add(MakeBtn("\uE702", "Bluetooth Devices", b => OpenControlFlyout(ControlFlyoutMode.Bluetooth, b), out _));
        row.Children.Add(MakeBtn(_audioService.IsMuted ? "\uE74F" : "\uE767", "Sound & Audio Output", b => OpenControlFlyout(ControlFlyoutMode.Sound, b), out _wMuteGlyph));
        row.Children.Add(MakeBtn("\uE9E9", "Control Center", b => OpenControlFlyout(ControlFlyoutMode.ControlCenter, b), out _));

        pill.Child = row;
        return pill;
    }

    private UIElement CreateNowPlayingWidget()
    {
        var pill = CreateGlassWidgetPill(width: 176, padX: 8);
        pill.ToolTip = "Now Playing (Click Play/Pause or open Dynamic Island)";
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var artFrame = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), ClipToBounds = true, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _wMediaArt = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(_wMediaArt, BitmapScalingMode.HighQuality);
        artFrame.Child = _wMediaArt;
        Grid.SetColumn(artFrame, 0);

        _wMediaTitle = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_lastMedia?.Title) ? "Nothing Playing" : _lastMedia.Title,
            Foreground = Brushes.White,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        Grid.SetColumn(_wMediaTitle, 1);

        var playBtn = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
        _wMediaPlayGlyph = new TextBlock { Text = (_lastMedia?.IsPlaying ?? false) ? "\uE769" : "\uE768", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = Brushes.White, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        playBtn.Child = _wMediaPlayGlyph;
        playBtn.MouseLeftButtonUp += (_, e) => { e.Handled = true; _ = _mediaService.PlayPauseAsync(); };
        Grid.SetColumn(playBtn, 2);

        grid.Children.Add(artFrame);
        grid.Children.Add(_wMediaTitle);
        grid.Children.Add(playBtn);
        pill.Child = grid;
        pill.MouseLeftButtonUp += (_, e) => { e.Handled = true; _toggleIslandAction(); };
        return pill;
    }

    private void UpdateWidgetTimerState()
    {
        bool needsSecondTick = _wClockText != null || _pomoRunning || _swRunning;
        if (needsSecondTick && !_widgetTickTimer.IsEnabled) _widgetTickTimer.Start();
        else if (!needsSecondTick && _widgetTickTimer.IsEnabled) _widgetTickTimer.Stop();
    }

    private void OnWidgetSecondTick()
    {
        if (_wClockText != null) _wClockText.Text = DateTime.Now.ToString("HH:mm");

        if (_pomoRunning)
        {
            _pomoRemaining = _pomoRemaining > TimeSpan.FromSeconds(1)
                ? _pomoRemaining - TimeSpan.FromSeconds(1)
                : TimeSpan.Zero;
            if (_pomoRemaining == TimeSpan.Zero)
            {
                _pomoRunning = false;
                if (_wPomoPlayGlyph != null) _wPomoPlayGlyph.Text = "\uE768";
                UpdateWidgetTimerState();
            }
            if (_wPomoText != null) _wPomoText.Text = $"{(int)_pomoRemaining.TotalMinutes:00}:{_pomoRemaining.Seconds:00}";
        }

        if (_swRunning)
        {
            _swElapsed += TimeSpan.FromSeconds(1);
            if (_wSwText != null) _wSwText.Text = $"{(int)_swElapsed.TotalMinutes}:{_swElapsed.Seconds:00}";
        }
    }

    private void UpdateCalendarAndClockWidgets()
    {
        var now = DateTime.Now;
        if (_wCalWeekday != null) _wCalWeekday.Text = $"{GetShortVietnameseWeekday(now.DayOfWeek)} · T{now.Month}";
        if (_wCalShortDate != null) _wCalShortDate.Text = now.Day.ToString("00");
        if (_wClockText != null) _wClockText.Text = now.ToString("HH:mm");

        if (_wDayProgDots.Count == 10 && _wDayProgPct != null)
        {
            double pct = (now.Hour * 60 + now.Minute) / 1440.0;
            int filled = (int)Math.Round(pct * 10);
            var lit = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            var dim = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));
            for (int i = 0; i < 10; i++) _wDayProgDots[i].Background = i < filled ? lit : dim;
            _wDayProgPct.Text = $"{pct * 100:0}%";
        }

        _calendarTimer.Interval = TimeSpan.FromMinutes(5);
        if (!_calendarTimer.IsEnabled) _calendarTimer.Start();
    }

    private void OnDockWeatherUpdated(WeatherInfo info)
    {
        _lastWeather = info;
        Dispatcher.BeginInvoke(() =>
        {
            string shortTemp = info.Temperature.Replace("C", "");
            if (_wWeatherIcon != null) _wWeatherIcon.Text = info.Icon;
            if (_wWeatherTemp != null) _wWeatherTemp.Text = shortTemp;
            if (_wWeatherBorder != null) _wWeatherBorder.ToolTip = $"{info.Condition} ({info.Temperature}) · Click to refresh";
        });
    }

    private void OnDockMetricsUpdated(SystemMetrics metrics)
    {
        _lastMetrics = metrics;
        if (_wCpuText == null && _wRamText == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_wCpuText != null) _wCpuText.Text = $"{metrics.CpuPercent:0}%";
            if (_wRamText != null) _wRamText.Text = $"{metrics.RamPercent:0}%";
            if (_wCpuBarFill != null) _wCpuBarFill.Width = Math.Clamp(90.0 * metrics.CpuPercent / 100.0, 4, 90);
            if (_wRamBarFill != null) _wRamBarFill.Width = Math.Clamp(90.0 * metrics.RamPercent / 100.0, 4, 90);
        });
    }

    private void OnDockVolumeChanged(int percent, bool muted)
    {
        if (_wMuteGlyph == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_wMuteGlyph != null)
                _wMuteGlyph.Text = muted || percent == 0 ? "\uE74F" : "\uE767";
        });
    }

    private void OnDockMediaUpdated(MediaTrackInfo info)
    {
        _lastMedia = info;
        if (_wMediaTitle == null && _wMediaPlayGlyph == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_wMediaTitle != null) _wMediaTitle.Text = string.IsNullOrWhiteSpace(info.Title) ? "Nothing Playing" : info.Title;
            if (_wMediaPlayGlyph != null) _wMediaPlayGlyph.Text = info.IsPlaying ? "\uE769" : "\uE768";
            if (_wMediaArt != null) _wMediaArt.Source = info.AlbumArt;
        });
    }

    private void TrayChevron_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _autoHideTimer.Stop();

        _taskListPopup ??= new TaskListPopup(
            _windowTracker,
            _toggleIslandAction,
            openWidgetsAction: OpenWidgetGallery,
            _toggleSettingsAction,
            onClosedOrHidden: () => ScheduleAutoHideIfNeeded());

        var screenPx = DockTrayChevron.PointToScreen(new Point(DockTrayChevron.ActualWidth / 2.0, 0));
        var mon = MonitorHelper.GetTargetMonitor(ResolveMonitorIndex());
        bool openDown = string.Equals(_settings.DockPosition, "Top", StringComparison.OrdinalIgnoreCase);

        _taskListPopup.ToggleAt(screenPx, mon, openDown);
    }

    private void UpdateRecycleBinState()
    {
        bool empty = Win32.IsRecycleBinEmpty();
        ImgTrash.Source = IconExtractorService.GetRecycleBinNativeIcon(empty);
    }

    private ContextMenu CreateTrackedContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (s, e) => { _isContextMenuOpen = true; _autoHideTimer.Stop(); };
        menu.Closed += (s, e) => { _isContextMenuOpen = false; ScheduleAutoHideIfNeeded(); };
        return menu;
    }

    private static string GetShortVietnameseWeekday(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Sunday => "CN",
        DayOfWeek.Monday => "T2",
        DayOfWeek.Tuesday => "T3",
        DayOfWeek.Wednesday => "T4",
        DayOfWeek.Thursday => "T5",
        DayOfWeek.Friday => "T6",
        DayOfWeek.Saturday => "T7",
        _ => "CN"
    };

    private void DockBorder_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement fe && fe.DataContext is PinnedAppItem or RunningAppGroup) return;

        var menu = CreateTrackedContextMenu();
        var widgetsItem = new MenuItem { Header = "Widgets..." };
        widgetsItem.Click += (s, ev) => OpenWidgetGallery();

        var studioItem = new MenuItem { Header = "Dock Preferences (Taskpa Studio)" };
        studioItem.Click += (s, ev) => _toggleSettingsAction();

        var lockItem = new MenuItem { Header = _settings.LockDockIcons ? "✓ Lock Dock Icons (Unlock)" : "Lock Dock Icons" };
        lockItem.Click += (s, ev) =>
        {
            _settings.LockDockIcons = !_settings.LockDockIcons;
            _settings.Save();
        };

        var autoHideItem = new MenuItem { Header = _settings.DockAutoHide ? "✓ Auto-Hide Dock" : "Auto-Hide Dock" };
        autoHideItem.Click += (s, ev) =>
        {
            _settings.DockAutoHide = !_settings.DockAutoHide;
            _settings.Save();
        };

        var toggleWinBar = new MenuItem { Header = TaskbarManager.IsTaskbarHidden ? "Show Windows Taskbar" : "Hide Windows Taskbar" };
        toggleWinBar.Click += (s, ev) => TaskbarManager.SetNativeTaskbarVisibility(TaskbarManager.IsTaskbarHidden);

        var taskMgrItem = new MenuItem { Header = "Task Manager" };
        taskMgrItem.Click += (s, ev) => SafeLaunch("taskmgr.exe");

        menu.Items.Add(widgetsItem);
        menu.Items.Add(studioItem);
        menu.Items.Add(lockItem);
        menu.Items.Add(autoHideItem);
        menu.Items.Add(toggleWinBar);
        menu.Items.Add(new Separator());
        menu.Items.Add(taskMgrItem);
        menu.IsOpen = true;
    }

    private void StartBtn_Click(object sender, RoutedEventArgs e) { PlayJumpAnimation(BtnStart); _toggleLaunchpadAction(); }
    private void RecycleBinBtn_Click(object sender, RoutedEventArgs e) { PlayJumpAnimation(BtnTrash); SafeLaunch("explorer.exe", "shell:RecycleBinFolder"); }

    private void RecycleBin_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var menu = CreateTrackedContextMenu();
        var openItem = new MenuItem { Header = "Open" };
        openItem.Click += (s, ev) => SafeLaunch("explorer.exe", "shell:RecycleBinFolder");

        var emptyItem = new MenuItem { Header = "Empty the trash" };
        emptyItem.Click += (s, ev) =>
        {
            var helper = new WindowInteropHelper(this);
            Win32.SHEmptyRecycleBin(helper.Handle, null, Win32.SHERB_NOCONFIRMATION);
            UpdateRecycleBinState();
        };

        menu.Items.Add(openItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(emptyItem);
        menu.IsOpen = true;
    }

    private static void SafeLaunch(string command, string args = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo(command, args) { UseShellExecute = true });
        }
        catch { }
    }
}
