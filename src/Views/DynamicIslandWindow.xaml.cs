using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Taskpa.Models;
using Taskpa.Native;
using Taskpa.Services;
using Taskpa.UI;

namespace Taskpa.Views;

public partial class DynamicIslandWindow : Window
{
    public enum IslandState
    {
        Mini,
        Media,
        Hardware,
        Expanded,
        Volume
    }

    private static readonly SolidColorBrush MintBrush;
    private static readonly SolidColorBrush DarkTextBrush;
    private static readonly SolidColorBrush MutedDotBrush;
    private static readonly SolidColorBrush ChargingDotBrush;
    private static readonly SolidColorBrush LowQuotaBrush;

    static DynamicIslandWindow()
    {
        MintBrush = new SolidColorBrush(Color.FromRgb(110, 231, 183)); MintBrush.Freeze();
        DarkTextBrush = new SolidColorBrush(Color.FromRgb(6, 40, 30)); DarkTextBrush.Freeze();
        MutedDotBrush = new SolidColorBrush(Color.FromArgb(75, 255, 255, 255)); MutedDotBrush.Freeze();
        ChargingDotBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11)); ChargingDotBrush.Freeze();
        LowQuotaBrush = new SolidColorBrush(Color.FromRgb(251, 113, 133)); LowQuotaBrush.Freeze();
    }

    private IslandState _currentState = IslandState.Mini;
    private int _activePage;
    private const int TotalPages = 6;
    private const int AgyPageIndex = 2;

    private readonly SystemMonitorService _monitorService;
    private readonly MediaService _mediaService;
    private readonly AudioControlService _audioService;
    private readonly PrivacyMonitorService _privacyService;
    private readonly WindowTrackerService _windowTracker;
    private readonly AntigravityUsageService _agyService;
    private readonly AppSettings _settings;
    private readonly Action _openSettingsAction;

    private readonly SpringPhysicsEngine _spring = new();
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _timerTick;
    private readonly DispatcherTimer _volumeRevertTimer;
    private readonly DispatcherTimer _collapseTimer;

    private bool _isStopwatchMode;
    private int _timerSeconds = 5 * 60;
    private int _stopwatchSeconds;
    private bool _isTimerRunning;
    private bool _isPinned;
    private bool _isDialogOpen;
    private bool _hiddenByFullscreen;
    private bool _draggingCtrlVol;
    private DateTime _holdOpenUntilUtc = DateTime.MinValue;
    private Color? _activeMediaAccent;
    private readonly int? _fixedMonitorIndex;

    public DynamicIslandWindow(
        SystemMonitorService monitorService,
        MediaService mediaService,
        AudioControlService audioService,
        PrivacyMonitorService privacyService,
        WindowTrackerService windowTracker,
        AntigravityUsageService agyService,
        AppSettings settings,
        Action openSettingsAction,
        int? fixedMonitorIndex = null)
    {
        InitializeComponent();

        _monitorService = monitorService;
        _mediaService = mediaService;
        _audioService = audioService;
        _privacyService = privacyService;
        _windowTracker = windowTracker;
        _agyService = agyService;
        _settings = settings;
        _openSettingsAction = openSettingsAction;
        _fixedMonitorIndex = fixedMonitorIndex;

        double miniW = Math.Max(120.0, _settings.IslandWidth);
        _spring.Register("w", miniW, 20.0, 0.3, v => IslandBorder.Width = Math.Max(110, v));
        _spring.Register("h", 23.0, 20.0, 0.3, v => IslandBorder.Height = Math.Max(4, v));
        _spring.Register("r", 11.5, 20.0, 0.2, ApplyIslandCornerRadius);

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background);
        _clockTimer.Tick += (s, e) => UpdateClockAndScheduleNextMinute();

        _timerTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timerTick.Tick += TimerTick_Elapsed;

        _volumeRevertTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _volumeRevertTimer.Tick += (s, e) =>
        {
            _volumeRevertTimer.Stop();
            SwitchState(IslandState.Mini);
        };

        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _collapseTimer.Tick += (s, e) =>
        {
            if (_isPinned || _isDialogOpen || _currentState != IslandState.Expanded)
            {
                _collapseTimer.Stop();
                return;
            }

            if (IsCursorInsideIslandHalo(12))
            {
                _holdOpenUntilUtc = DateTime.MinValue;
                return;
            }

            if (DateTime.UtcNow < _holdOpenUntilUtc)
            {
                return;
            }

            _collapseTimer.Stop();
            SwitchState(IslandState.Mini);
        };

        _monitorService.MetricsUpdated += OnMetricsUpdated;
        _mediaService.TrackChanged += OnTrackChanged;
        _mediaService.WaveformUpdated += OnWaveformUpdated;
        _audioService.VolumeChanged += OnSystemVolumeChanged;
        _privacyService.PrivacyStateChanged += OnPrivacyChanged;
        _windowTracker.FullscreenStateChanged += OnFullscreenChanged;
        _agyService.UsageUpdated += OnAntigravityUsageUpdated;
        _settings.SettingsChanged += ApplySettings;

        Loaded += DynamicIslandWindow_Loaded;
        Closed += DynamicIslandWindow_Closed;
        DragOver += DynamicIslandWindow_DragOver;
        Drop += DynamicIslandWindow_Drop;
        CtrlVolTrack.SizeChanged += (_, _) => SyncControlCenterVolume(_audioService.VolumePercent, _audioService.IsMuted);
    }

    private void DynamicIslandWindow_Loaded(object sender, RoutedEventArgs e)
    {
        PositionFixedCanvas();
        var helper = new WindowInteropHelper(this);
        Win32.MakeToolWindow(helper.Handle, noActivate: true);

        UpdateClockAndScheduleNextMinute();
        RebuildQuickLaunchIcons();
        ApplySettings();
        OnMetricsUpdated(_monitorService.CurrentMetrics);
        OnTrackChanged(_mediaService.CurrentTrack);
        OnPrivacyChanged(_privacyService.CameraActive, _privacyService.MicActive);
        OnAntigravityUsageUpdated(_agyService.Current);
        SyncControlCenterVolume(_audioService.VolumePercent, _audioService.IsMuted);
        _ = RefreshBluetoothStatusAsync();
    }

    private void DynamicIslandWindow_Closed(object? sender, EventArgs e)
    {
        _clockTimer.Stop();
        _timerTick.Stop();
        _volumeRevertTimer.Stop();
        _collapseTimer.Stop();
        _spring.Dispose();

        _monitorService.MetricsUpdated -= OnMetricsUpdated;
        _mediaService.TrackChanged -= OnTrackChanged;
        _mediaService.WaveformUpdated -= OnWaveformUpdated;
        _audioService.VolumeChanged -= OnSystemVolumeChanged;
        _privacyService.PrivacyStateChanged -= OnPrivacyChanged;
        _windowTracker.FullscreenStateChanged -= OnFullscreenChanged;
        _agyService.UsageUpdated -= OnAntigravityUsageUpdated;
        _settings.SettingsChanged -= ApplySettings;
    }

    private int ResolveMonitorIndex() => _fixedMonitorIndex ?? (_settings.TargetMonitorIndex < 0 ? 0 : _settings.TargetMonitorIndex);

    private void PositionFixedCanvas()
    {
        var mon = MonitorHelper.GetTargetMonitor(ResolveMonitorIndex());
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {

            int pxW = mon.WidthPx;
            int pxH = (int)Math.Round(Height * mon.DpiScaleY);
            int pxLeft = mon.MonitorPx.Left;
            int pxTop = mon.WorkAreaPx.Top;
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, pxLeft, pxTop, pxW, pxH, Win32.SWP_NOACTIVATE);
            Topmost = true;
        }
        else
        {
            Width = mon.MonitorDip.Width;
            Left = mon.MonitorDip.Left;
            Top = mon.WorkAreaDip.Top;
            Topmost = true;
        }
    }

    private void ApplyIslandCornerRadius(double r)
    {
        double cr = Math.Max(2, r);
        bool isNotch = string.Equals(_settings.IslandStyle, "Notch", StringComparison.OrdinalIgnoreCase);
        var radius = isNotch ? new CornerRadius(0, 0, cr, cr) : new CornerRadius(cr);
        var innerRadius = isNotch ? new CornerRadius(0, 0, Math.Max(1, cr - 1), Math.Max(1, cr - 1)) : new CornerRadius(Math.Max(1, cr - 1));
        IslandBorder.CornerRadius = radius;
        IslandTopGlow.CornerRadius = isNotch ? new CornerRadius(0) : innerRadius;
        IslandBottomDepth.CornerRadius = innerRadius;
    }

    public void ApplySettings()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_hiddenByFullscreen)
            {
                Visibility = _settings.IslandEnabled ? Visibility.Visible : Visibility.Collapsed;
            }

            string style = _settings.IslandStyle ?? "Notch";
            bool isNotch = string.Equals(style, "Notch", StringComparison.OrdinalIgnoreCase);
            bool isThinLine = string.Equals(style, "ThinLine", StringComparison.OrdinalIgnoreCase);

            IslandBorder.Margin = (isNotch || isThinLine) ? new Thickness(0) : new Thickness(0, 6, 0, 0);
            IslandBorder.BorderThickness = isNotch ? new Thickness(1, 0, 1, 1) : new Thickness(1);
            IslandStyleBtn.Content = style;

            double islandOp = Math.Clamp(_settings.IslandOpacity, 0.0, 1.0);
            byte islandAlpha = (byte)Math.Clamp((int)Math.Round(islandOp * 255.0), 4, 255);
            var islandBg = new SolidColorBrush(Color.FromArgb(islandAlpha, 12, 15, 22));
            islandBg.Freeze();
            IslandBorder.Background = islandBg;

            Color? ambient = _settings.IslandAmbientGlow ? _activeMediaAccent : null;
            var palette = _settings.BuildGlassPalette(ambient);
            IslandBorder.BorderBrush = palette.RimBrush;
            IslandTopGlow.Background = palette.TopInnerGlowBrush;
            IslandBottomDepth.Background = palette.BottomInnerDepthBrush;
            IslandTopGlow.Opacity = Math.Clamp(islandOp, 0.15, 1.0);
            IslandBottomDepth.Opacity = Math.Clamp(islandOp, 0.15, 1.0);

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                Win32.SetGhostMode(hwnd, _settings.GhostMode);
            }

            RebuildQuickLaunchIcons();

            if (_currentState == IslandState.Mini)
            {
                if (isThinLine && !IslandBorder.IsMouseOver)
                {
                    MiniStateGrid.Visibility = Visibility.Collapsed;
                    ThinLineDot.Visibility = Visibility.Visible;
                    _spring.SetTarget("w", 152.0);
                    _spring.SetTarget("h", 6.5);
                    _spring.SetTarget("r", 3.2);
                    ApplyIslandCornerRadius(3.2);
                }
                else
                {
                    ThinLineDot.Visibility = Visibility.Collapsed;
                    MiniStateGrid.Visibility = Visibility.Visible;
                    _spring.SetTarget("w", Math.Max(120.0, _settings.IslandWidth));
                    _spring.SetTarget("h", 23.0);
                    _spring.SetTarget("r", 11.5);
                    ApplyIslandCornerRadius(11.5);
                }
            }
            else
            {
                ApplyIslandCornerRadius(22.0);
            }

            UpdatePrivacyDotsVisibility();
            PositionFixedCanvas();
        });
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
                    Visibility = _settings.IslandEnabled ? Visibility.Visible : Visibility.Collapsed;
                }
                return;
            }

            if (isFullscreen && !_hiddenByFullscreen)
            {
                _hiddenByFullscreen = true;
                Visibility = Visibility.Collapsed;
            }
            else if (!isFullscreen && _hiddenByFullscreen)
            {
                _hiddenByFullscreen = false;
                Visibility = _settings.IslandEnabled ? Visibility.Visible : Visibility.Collapsed;
                Topmost = true;
            }
        });
    }

    private bool IsCursorInsideIslandHalo(int marginPx = 16)
    {
        try
        {
            if (!Win32.GetCursorPos(out var cursorPt)) return false;
            var topLeft = IslandBorder.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(this);
            double wPx = (IslandBorder.ActualWidth > 0 ? IslandBorder.ActualWidth : IslandBorder.Width) * dpi.DpiScaleX;
            double hPx = (IslandBorder.ActualHeight > 0 ? IslandBorder.ActualHeight : IslandBorder.Height) * dpi.DpiScaleY;

            return cursorPt.X >= topLeft.X - marginPx &&
                   cursorPt.X <= topLeft.X + wPx + marginPx &&
                   cursorPt.Y >= topLeft.Y - marginPx &&
                   cursorPt.Y <= topLeft.Y + hPx + marginPx;
        }
        catch
        {
            return IslandBorder.IsMouseOver;
        }
    }

    private void DynamicIslandWindow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && _currentState == IslandState.Mini)
        {
            CycleIslandStyle();
            return;
        }

        if (_currentState != IslandState.Expanded)
        {
            _activePage = GetDefaultOpenPage();
            SwitchState(IslandState.Expanded);
            _ = _agyService.RefreshAsync();
        }
    }

    private int GetDefaultOpenPage()
    {
        if (_mediaService.CurrentTrack.IsPlaying) return 0;
        return 1;
    }

    private void DynamicIslandWindow_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();

        if (_currentState == IslandState.Mini)
        {
            _activePage = GetDefaultOpenPage();
            SwitchState(IslandState.Expanded);
            _ = _agyService.RefreshAsync();
        }
    }

    private void DynamicIslandWindow_PreviewMouseMove(object sender, MouseEventArgs e)
    {

    }

    private void DynamicIslandWindow_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isPinned && _currentState == IslandState.Expanded && !_collapseTimer.IsEnabled)
        {
            _collapseTimer.Start();
        }
    }

    private void DynamicIslandWindow_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        _audioService.AdjustVolume(e.Delta > 0 ? 4 : -4);
        ShowVolumeHud(_audioService.VolumePercent, _audioService.IsMuted);
        e.Handled = true;
    }

    private void PrevPage_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _holdOpenUntilUtc = DateTime.UtcNow.AddMilliseconds(900);
        do
        {
            _activePage = (_activePage - 1 + TotalPages) % TotalPages;
        } while (_activePage == AgyPageIndex);
        ApplyActiveExpandedPage();
    }

    private void NextPage_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _holdOpenUntilUtc = DateTime.UtcNow.AddMilliseconds(900);
        do
        {
            _activePage = (_activePage + 1) % TotalPages;
        } while (_activePage == AgyPageIndex);
        ApplyActiveExpandedPage();
    }

    private void PinToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _isPinned = !_isPinned;
        PinBtnMedia.Background = _isPinned ? MintBrush : new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _openSettingsAction();
    }

    private void CycleIslandStyle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        CycleIslandStyle();
    }

    private void CycleIslandStyle()
    {
        _settings.IslandStyle = _settings.IslandStyle switch
        {
            "Notch" => "Floating",
            "Floating" => "ThinLine",
            _ => "Notch"
        };
        _settings.Save();
    }

    public void SwitchState(IslandState newState)
    {
        _currentState = newState;

        MiniStateGrid.Visibility = Visibility.Collapsed;
        ThinLineDot.Visibility = Visibility.Collapsed;
        VolumeStateGrid.Visibility = Visibility.Collapsed;
        ExpandedStateGrid.Visibility = Visibility.Collapsed;
        PageDotsPanel.Visibility = Visibility.Collapsed;

        switch (newState)
        {
            case IslandState.Mini:
                bool isThin = string.Equals(_settings.IslandStyle, "ThinLine", StringComparison.OrdinalIgnoreCase);
                MiniStateGrid.Visibility = isThin ? Visibility.Collapsed : Visibility.Visible;
                ThinLineDot.Visibility = isThin ? Visibility.Visible : Visibility.Collapsed;
                _spring.SetTarget("w", isThin ? 152.0 : Math.Max(120.0, _settings.IslandWidth));
                _spring.SetTarget("h", isThin ? 6.5 : 23.0);
                _spring.SetTarget("r", isThin ? 3.2 : 11.5);
                _monitorService.SetHighFrequency(false);
                break;

            case IslandState.Volume:
                VolumeStateGrid.Visibility = Visibility.Visible;
                _spring.SetTarget("w", 280.0);
                _spring.SetTarget("h", 44.0);
                _spring.SetTarget("r", 22.0);
                break;

            case IslandState.Media:
                _activePage = 0;
                _currentState = IslandState.Expanded;
                if (!IsCursorInsideIslandHalo(12)) _holdOpenUntilUtc = DateTime.UtcNow.AddSeconds(4.5);
                ApplyActiveExpandedPage();
                break;

            case IslandState.Hardware:
                _activePage = 5;
                _currentState = IslandState.Expanded;
                if (!IsCursorInsideIslandHalo(12)) _holdOpenUntilUtc = DateTime.UtcNow.AddSeconds(4.5);
                ApplyActiveExpandedPage();
                break;

            case IslandState.Expanded:
                if (!IsCursorInsideIslandHalo(12)) _holdOpenUntilUtc = DateTime.UtcNow.AddSeconds(4.5);
                ApplyActiveExpandedPage();
                break;
        }
    }

    private void ApplyActiveExpandedPage()
    {
        if (_activePage == AgyPageIndex) _activePage = 0;

        ExpandedStateGrid.Visibility = Visibility.Visible;
        PageDotsPanel.Visibility = Visibility.Visible;

        PageMedia.Visibility = _activePage == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageControls.Visibility = _activePage == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageAgy.Visibility = Visibility.Collapsed;
        Dot2.Visibility = Visibility.Collapsed;
        PageTimer.Visibility = _activePage == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageQuickLaunch.Visibility = _activePage == 4 ? Visibility.Visible : Visibility.Collapsed;
        PageHardware.Visibility = _activePage == 5 ? Visibility.Visible : Visibility.Collapsed;

        Ellipse[] dots = { Dot0, Dot1, Dot2, Dot3, Dot4, Dot5 };
        for (int i = 0; i < dots.Length; i++)
        {
            dots[i].Fill = i == _activePage ? MintBrush : MutedDotBrush;
            dots[i].Width = i == _activePage ? 6 : 4;
            dots[i].Height = i == _activePage ? 6 : 4;
        }

        var (targetW, targetH) = _activePage switch
        {
            0 => (700.0, 88.0),
            1 => (700.0, 108.0),
            2 => (700.0, 128.0),
            3 => (700.0, 114.0),
            4 => (700.0, 118.0),
            _ => (700.0, 104.0)
        };

        if (_activePage == 1)
        {
            _audioService.ReadCurrentVolume();
            SyncControlCenterVolume(_audioService.VolumePercent, _audioService.IsMuted);
            _ = RefreshBluetoothStatusAsync();
        }

        _monitorService.SetHighFrequency(_activePage == 5);
        _spring.SetTarget("w", targetW);
        _spring.SetTarget("h", targetH);
        _spring.SetTarget("r", 22.0);

        if (!_isPinned && !_isDialogOpen && !_collapseTimer.IsEnabled)
        {
            _collapseTimer.Start();
        }
    }

    private void RebuildQuickLaunchIcons()
    {
        QuickLaunchRow.Children.Clear();
        foreach (var app in _settings.PinnedApps)
        {
            var btn = new Button
            {
                Style = (Style)FindResource("CircleIconBtn"),
                Width = 46,
                Height = 46,
                Margin = new Thickness(0, 0, 10, 0),
                ToolTip = $"{app.Name} (Right-click to remove)"
            };
            var img = new Image
            {
                Width = 26,
                Height = 26,
                Stretch = Stretch.Uniform,
                Source = IconExtractorService.GetIconForFile(app.Target)
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            btn.Content = img;

            var captured = app;
            btn.Click += (s, e) =>
            {
                e.Handled = true;
                try { Process.Start(new ProcessStartInfo(captured.Target, captured.Arguments) { UseShellExecute = true }); } catch { }
            };
            btn.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                var menu = new ContextMenu();
                menu.Opened += (_, _) => _isDialogOpen = true;
                menu.Closed += (_, _) =>
                {
                    _isDialogOpen = false;
                    if (!_isPinned && _currentState == IslandState.Expanded) _collapseTimer.Start();
                };

                var openItem = new MenuItem { Header = $"Open {captured.Name}" };
                openItem.Click += (_, _) =>
                {
                    try { Process.Start(new ProcessStartInfo(captured.Target, captured.Arguments) { UseShellExecute = true }); } catch { }
                };
                var removeItem = new MenuItem { Header = "Remove from Quick Launch" };
                removeItem.Click += (_, _) =>
                {
                    _settings.PinnedApps.RemoveAll(p => p.Id == captured.Id && string.Equals(p.Target, captured.Target, StringComparison.OrdinalIgnoreCase));
                    _settings.Save();
                };

                menu.Items.Add(openItem);
                menu.Items.Add(new Separator());
                menu.Items.Add(removeItem);
                menu.IsOpen = true;
            };
            QuickLaunchRow.Children.Add(btn);
        }

        var addBtn = new Button
        {
            Style = (Style)FindResource("CircleIconBtn"),
            Width = 46,
            Height = 46,
            ToolTip = "Add App to Quick Launch"
        };
        addBtn.Content = new TextBlock
        {
            Text = "+",
            Foreground = MintBrush,
            FontSize = 22,
            FontWeight = FontWeights.Light,
            Margin = new Thickness(0, -2, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        addBtn.Click += AddQuickLaunchApp_Click;
        QuickLaunchRow.Children.Add(addBtn);
    }

    private void AddQuickLaunchApp_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _isDialogOpen = true;
        _collapseTimer.Stop();

        try
        {
            var picker = new AppPickerWindow();
            if (picker.ShowDialog() == true && picker.SelectedApp != null)
            {
                var app = picker.SelectedApp;
                if (!_settings.PinnedApps.Exists(p => string.Equals(p.Target, app.Target, StringComparison.OrdinalIgnoreCase)))
                {
                    _settings.PinnedApps.Add(new PinnedAppItem
                    {
                        Id = Guid.NewGuid().ToString("N")[..8],
                        Name = app.Name,
                        Target = app.Target,
                        Arguments = app.Args,
                        ThemeIconKey = ""
                    });
                    _settings.Save();
                }
            }
        }
        catch { }
        finally
        {
            _isDialogOpen = false;
            if (!_isPinned && _currentState == IslandState.Expanded)
            {
                _collapseTimer.Start();
            }
        }
    }

    private void OnAntigravityUsageUpdated(AntigravityUsageSnapshot snap)
    {
        Dispatcher.BeginInvoke(() =>
        {

            bool showAgy = snap.IsIdeRunning;
            Dot2.Visibility = showAgy ? Visibility.Visible : Visibility.Collapsed;

            if (!showAgy)
            {
                if (_currentState == IslandState.Expanded && _activePage == AgyPageIndex)
                {
                    _activePage = 1;
                    ApplyActiveExpandedPage();
                }
                return;
            }

            AgySourceBadgeText.Text = snap.SourceBadge;
            double barMaxW = 176.0;

            if (snap.Models.Count > 0)
            {
                var m1 = snap.Models[0];
                Model1Name.Text = m1.Name;
                Model1Reset.Text = m1.ResetCountdown;
                Model1Pct.Text = $"{m1.PercentLeft}%";
                Model1Bar.Width = Math.Clamp(m1.PercentLeft / 100.0 * barMaxW, 4, barMaxW);
            }
            if (snap.Models.Count > 1)
            {
                var m2 = snap.Models[1];
                Model2Name.Text = m2.Name;
                Model2Reset.Text = m2.ResetCountdown;
                Model2Pct.Text = $"{m2.PercentLeft}%";
                Model2Bar.Width = Math.Clamp(m2.PercentLeft / 100.0 * barMaxW, 4, barMaxW);
            }
            if (snap.Models.Count > 2)
            {
                var m3 = snap.Models[2];
                Model3Name.Text = m3.Name;
                Model3Reset.Text = m3.ResetCountdown;
                Model3Pct.Text = $"{m3.PercentLeft}%";
                Model3Bar.Width = Math.Clamp(m3.PercentLeft / 100.0 * barMaxW, 4, barMaxW);
            }
        });
    }

    private async void RefreshAgyBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _agyService.RefreshAsync();
    }

    private void EditAgyQuotaBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _agyService.EnsureTemplateQuotaFile();
        try { Process.Start(new ProcessStartInfo(AntigravityUsageService.QuotaFilePath) { UseShellExecute = true }); } catch { }
    }

    private void PasteAgyQuotaBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (Clipboard.ContainsText() && _agyService.TryImportFromText(Clipboard.GetText()))
            {
                AgySourceBadgeText.Text = "Synced ✓";
            }
        }
        catch { }
    }

    private void OnSystemVolumeChanged(int percent, bool muted)
    {
        Dispatcher.BeginInvoke(() =>
        {
            MediaMuteIcon.Text = muted || percent == 0 ? "\uE74F" : "\uE767";
            SyncControlCenterVolume(percent, muted);
            if (!_settings.IslandEnabled || _hiddenByFullscreen) return;
            ShowVolumeHud(percent, muted);
        });
    }

    private void SyncControlCenterVolume(int percent, bool muted)
    {
        CtrlVolIcon.Text = muted || percent == 0 ? "\uE74F" : (percent < 35 ? "\uE992" : (percent < 70 ? "\uE994" : "\uE767"));
        CtrlVolPercentText.Text = muted ? "Mute" : $"{percent}%";
        double trackW = CtrlVolTrack.ActualWidth > 0 ? CtrlVolTrack.ActualWidth : 165.0;
        double minW = 16.0;
        CtrlVolFill.Width = muted ? minW : minW + (Math.Max(0, trackW - minW) * (Math.Clamp(percent, 0, 100) / 100.0));
    }

    private void VolDownBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _audioService.AdjustVolume(-5);
    }

    private void VolUpBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _audioService.AdjustVolume(5);
    }

    private void UpdateIslandVolumeFromPointer(MouseEventArgs e)
    {
        double w = CtrlVolTrack.ActualWidth;
        if (w <= 16) return;
        double ratio = Math.Clamp((e.GetPosition(CtrlVolTrack).X - 8.0) / (w - 16.0), 0.0, 1.0);
        int pct = (int)Math.Round(ratio * 100.0);
        SyncControlCenterVolume(pct, false);
        _audioService.SetVolume(pct);
    }

    private void CtrlVolTrack_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _draggingCtrlVol = true;
        CtrlVolTrack.CaptureMouse();
        UpdateIslandVolumeFromPointer(e);
    }

    private void CtrlVolTrack_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_draggingCtrlVol || e.LeftButton != MouseButtonState.Pressed) return;
        e.Handled = true;
        UpdateIslandVolumeFromPointer(e);
    }

    private void CtrlVolTrack_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_draggingCtrlVol) return;
        e.Handled = true;
        _draggingCtrlVol = false;
        CtrlVolTrack.ReleaseMouseCapture();
    }

    private void WifiPill_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try { Process.Start(new ProcessStartInfo("ms-availablenetworks:") { UseShellExecute = true }); }
        catch
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:network-wifi") { UseShellExecute = true }); } catch { }
        }
    }

    private void WifiPill_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try { Process.Start(new ProcessStartInfo("ms-settings:network-wifi") { UseShellExecute = true }); } catch { }
    }

    private async void BluetoothPill_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try
        {
            var radios = await Windows.Devices.Radios.Radio.GetRadiosAsync();
            var bt = System.Linq.Enumerable.FirstOrDefault(radios, r => r.Kind == Windows.Devices.Radios.RadioKind.Bluetooth);
            if (bt != null)
            {
                var nextState = bt.State == Windows.Devices.Radios.RadioState.On
                    ? Windows.Devices.Radios.RadioState.Off
                    : Windows.Devices.Radios.RadioState.On;
                await bt.SetStateAsync(nextState);
                await RefreshBluetoothStatusAsync();
                return;
            }
        }
        catch { }

        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); } catch { }
    }

    private void BluetoothPill_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); } catch { }
    }

    private async System.Threading.Tasks.Task RefreshBluetoothStatusAsync()
    {
        try
        {
            var radios = await Windows.Devices.Radios.Radio.GetRadiosAsync();
            var bt = System.Linq.Enumerable.FirstOrDefault(radios, r => r.Kind == Windows.Devices.Radios.RadioKind.Bluetooth);
            bool isOn = bt?.State == Windows.Devices.Radios.RadioState.On;
            _ = Dispatcher.BeginInvoke(() =>
            {
                BluetoothStatusText.Text = bt == null ? "Devices" : (isOn ? "On" : "Off");
                BluetoothPill.Opacity = bt == null || isOn ? 1.0 : 0.55;
            });
        }
        catch
        {
            _ = Dispatcher.BeginInvoke(() => BluetoothStatusText.Text = "Devices");
        }
    }

    private void ShowVolumeHud(int percent, bool muted)
    {
        if (_currentState == IslandState.Expanded) return;

        double trackW = 160.0;
        VolFillBar.Width = muted ? 0 : Math.Clamp(percent / 100.0 * trackW, 0, trackW);
        VolPercentText.Text = muted ? "Mute" : $"{percent}%";
        VolIcon.Text = muted || percent == 0 ? "\uE74F" : (percent < 35 ? "\uE992" : (percent < 70 ? "\uE994" : "\uE767"));

        if (_currentState != IslandState.Volume)
        {
            SwitchState(IslandState.Volume);
        }

        _volumeRevertTimer.Stop();
        _volumeRevertTimer.Start();
    }

    private void MuteBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _audioService.ToggleMute();
    }

    private void OnTrackChanged(MediaTrackInfo track)
    {
        Dispatcher.BeginInvoke(() =>
        {
            ExpMediaTitle.Text = track.Title;
            ExpMediaArtist.Text = track.Artist;
            ExpPlayIcon.Text = track.IsPlaying ? "\uE769" : "\uE768";
            MediaSourceText.Text = string.IsNullOrWhiteSpace(track.SourceApp) ? "Media" : track.SourceApp;
            MiniWavePanel.Visibility = track.IsPlaying ? Visibility.Visible : Visibility.Collapsed;

            if (track.AlbumArt != null)
            {
                ExpArtBrush.ImageSource = track.AlbumArt;
                ExpArtEllipse.Visibility = Visibility.Visible;
                ExpArtFallback.Visibility = Visibility.Collapsed;
            }
            else
            {
                ExpArtEllipse.Visibility = Visibility.Collapsed;
                ExpArtFallback.Visibility = Visibility.Visible;
            }
            UpdateSeekBarVisual(track);

            Color? nextAccent = track.HasSession && track.IsPlaying ? track.AccentColor : null;
            if (_activeMediaAccent != nextAccent)
            {
                _activeMediaAccent = nextAccent;
                ApplySettings();
            }
        });
    }

    private void OnWaveformUpdated(double[] bars)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (bars.Length < 5) return;
            WaveScale1.ScaleY = bars[0];
            WaveScale2.ScaleY = bars[1];
            WaveScale3.ScaleY = bars[2];
            WaveScale4.ScaleY = bars[3];
            WaveScale5.ScaleY = bars[4];
            WaveScale6.ScaleY = (bars[1] + bars[3]) * 0.5;

            MiniWaveScale1.ScaleY = bars[0];
            MiniWaveScale2.ScaleY = bars[2];
            MiniWaveScale3.ScaleY = bars[4];

            if (_currentState == IslandState.Expanded && _activePage == 0 && _mediaService.CurrentTrack.DurationSeconds > 0.5)
            {
                UpdateSeekBarVisual(_mediaService.CurrentTrack);
            }
        });
    }

    private void UpdateSeekBarVisual(MediaTrackInfo track)
    {
        double trackWidth = SeekBarTrack.ActualWidth > 0 ? SeekBarTrack.ActualWidth : 640.0;
        SeekBarFill.Width = Math.Clamp(track.Progress / 100.0 * trackWidth, 0, trackWidth);
    }

    private async void SeekBarTrack_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        double w = SeekBarTrack.ActualWidth;
        if (w <= 0) return;
        await _mediaService.SeekToFractionAsync(Math.Clamp(e.GetPosition(SeekBarTrack).X / w, 0.0, 1.0));
    }

    private async void MediaPlayBtn_Click(object sender, RoutedEventArgs e) { e.Handled = true; await _mediaService.PlayPauseAsync(); }
    private async void MediaNextBtn_Click(object sender, RoutedEventArgs e) { e.Handled = true; await _mediaService.NextAsync(); }
    private async void MediaPrevBtn_Click(object sender, RoutedEventArgs e) { e.Handled = true; await _mediaService.PreviousAsync(); }
    private async void MediaSourcePill_Click(object sender, MouseButtonEventArgs e) { e.Handled = true; await _mediaService.SwitchSessionAsync(1); }

    private void ModeTimer_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _isStopwatchMode = false;
        ModeTimerBtn.Background = MintBrush; ModeTimerBtn.Foreground = DarkTextBrush;
        ModeStopwatchBtn.Background = Brushes.Transparent; ModeStopwatchBtn.Foreground = Brushes.LightGray;
        TimerPresetsPanel.Visibility = Visibility.Visible;
        TimerText.Text = $"{_timerSeconds / 60:00}:{_timerSeconds % 60:00}";
    }

    private void ModeStopwatch_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _isStopwatchMode = true;
        ModeStopwatchBtn.Background = MintBrush; ModeStopwatchBtn.Foreground = DarkTextBrush;
        ModeTimerBtn.Background = Brushes.Transparent; ModeTimerBtn.Foreground = Brushes.LightGray;
        TimerPresetsPanel.Visibility = Visibility.Collapsed;
        TimerText.Text = $"{_stopwatchSeconds / 60:00}:{_stopwatchSeconds % 60:00}";
    }

    private void TimerPreset_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button b && int.TryParse(b.Tag?.ToString(), out int mins))
        {
            _isTimerRunning = false;
            _timerTick.Stop();
            _timerSeconds = mins * 60;
            TimerText.Text = $"{mins:00}:00";
            TimerPlayIcon.Text = "\uE768";
            MiniTimerBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void TimerToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _isTimerRunning = !_isTimerRunning;
        if (_isTimerRunning)
        {
            _timerTick.Start();
            TimerPlayIcon.Text = "\uE769";
            MiniTimerBadge.Visibility = Visibility.Visible;
        }
        else
        {
            _timerTick.Stop();
            TimerPlayIcon.Text = "\uE768";
        }
    }

    private void TimerReset_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _isTimerRunning = false;
        _timerTick.Stop();
        TimerPlayIcon.Text = "\uE768";
        MiniTimerBadge.Visibility = Visibility.Collapsed;
        if (_isStopwatchMode)
        {
            _stopwatchSeconds = 0;
            TimerText.Text = "00:00";
        }
        else
        {
            _timerSeconds = 5 * 60;
            TimerText.Text = "05:00";
        }
    }

    private void TimerTick_Elapsed(object? sender, EventArgs e)
    {
        if (_isStopwatchMode)
        {
            _stopwatchSeconds++;
            string txt = $"{_stopwatchSeconds / 60:00}:{_stopwatchSeconds % 60:00}";
            TimerText.Text = txt;
            MiniTimerBadge.Text = txt;
        }
        else if (_timerSeconds > 0)
        {
            _timerSeconds--;
            string txt = $"{_timerSeconds / 60:00}:{_timerSeconds % 60:00}";
            TimerText.Text = txt;
            MiniTimerBadge.Text = txt;
        }
        else
        {
            _timerTick.Stop();
            _isTimerRunning = false;
            TimerPlayIcon.Text = "\uE768";
            TimerText.Text = "00:00";
            MiniTimerBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateClockAndScheduleNextMinute()
    {
        var now = DateTime.Now;
        MiniClockText.Text = now.ToString("HH:mm");
        int ms = (60 - now.Second) * 1000 - now.Millisecond + 40;
        _clockTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(ms, 500, 61000));
        if (!_clockTimer.IsEnabled) _clockTimer.Start();
    }

    private void OnPrivacyChanged(bool cam, bool mic) => Dispatcher.BeginInvoke(UpdatePrivacyDotsVisibility);

    private void UpdatePrivacyDotsVisibility()
    {
        bool show = _settings.ShowPrivacyDots;
        CameraPrivacyDot.Visibility = show && _privacyService.CameraActive ? Visibility.Visible : Visibility.Collapsed;
        MicPrivacyDot.Visibility = show && _privacyService.MicActive ? Visibility.Visible : Visibility.Collapsed;
        MiniStatusDot.Visibility = (CameraPrivacyDot.Visibility == Visibility.Visible || MicPrivacyDot.Visibility == Visibility.Visible)
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnMetricsUpdated(SystemMetrics metrics)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (metrics.HasBattery && metrics.BatteryPercent > 0)
            {
                MiniBatteryText.Visibility = Visibility.Visible;
                MiniBatteryText.Text = $"{metrics.BatteryPercent}%";
                MiniBatteryBolt.Visibility = metrics.IsCharging ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {

                MiniBatteryText.Visibility = Visibility.Collapsed;
                MiniBatteryBolt.Visibility = Visibility.Collapsed;
            }

            WifiStatusText.Text = metrics.IsNetworkConnected ? "Connected" : "Offline";
            WifiPill.Opacity = metrics.IsNetworkConnected ? 1.0 : 0.55;

            if (_currentState == IslandState.Expanded && _activePage == 5)
            {
                ExpCpuText.Text = $"{metrics.CpuPercent:0}%";
                ExpRamText.Text = $"{metrics.RamUsedGb:0.0} / {metrics.RamTotalGb:0.0} GB";
                ExpNetText.Text = $"↓ {metrics.NetDownloadKbps:0}K  ↑ {metrics.NetUploadKbps:0}K";
                ExpBatteryText.Text = metrics.HasBattery
                    ? $"{metrics.BatteryPercent}% {(metrics.IsCharging ? "⚡" : "")}"
                    : "AC Power";
            }
        });
    }

    private void DynamicIslandWindow_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DynamicIslandWindow_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;

        try
        {
            string dropDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TaskpaDrop");
            Directory.CreateDirectory(dropDir);
            int copied = 0;
            foreach (string src in files)
            {
                if (!File.Exists(src)) continue;
                File.Copy(src, System.IO.Path.Combine(dropDir, System.IO.Path.GetFileName(src)), overwrite: true);
                copied++;
            }
            if (copied > 0)
            {
                MiniTimerBadge.Text = $"Saved {copied}";
                MiniTimerBadge.Visibility = Visibility.Visible;
            }
        }
        catch { }
    }
}
