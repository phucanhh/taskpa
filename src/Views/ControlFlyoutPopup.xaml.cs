using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Taskpa.Native;
using Taskpa.Services;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Media.Devices;

namespace Taskpa.Views;

public enum ControlFlyoutMode
{
    Bluetooth,
    Sound,
    ControlCenter
}

public partial class ControlFlyoutPopup : Window
{
    private readonly AudioControlService _audioService;
    private readonly MediaService _mediaService;
    private readonly SystemMonitorService _monitorService;
    private readonly Action _onClosedOrHidden;

    private ControlFlyoutMode _currentMode = ControlFlyoutMode.ControlCenter;
    private bool _syncingSliders;
    private bool _focusEnabled;
    private bool _draggingSoundPill;
    private bool _draggingCcVolume;
    private bool _draggingCcBrightness;
    private int _currentBrightness = 75;
    private Point _lastAnchorPx;
    private DisplayMonitorInfo? _lastMonitor;
    private bool _lastOpenDown;

    private static readonly SolidColorBrush ActiveBlueBrush;
    private static readonly SolidColorBrush InactiveCircleBrush;
    private static readonly SolidColorBrush RowHoverBrush;
    private static readonly SolidColorBrush FocusPurpleBrush;
    private static readonly FontFamily IconFont;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    static ControlFlyoutPopup()
    {
        ActiveBlueBrush = new SolidColorBrush(Color.FromRgb(37, 99, 235)); ActiveBlueBrush.Freeze();
        InactiveCircleBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)); InactiveCircleBrush.Freeze();
        RowHoverBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)); RowHoverBrush.Freeze();
        FocusPurpleBrush = new SolidColorBrush(Color.FromRgb(124, 58, 237)); FocusPurpleBrush.Freeze();
        IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
    }

    public ControlFlyoutPopup(
        AudioControlService audioService,
        MediaService mediaService,
        SystemMonitorService monitorService,
        Action onClosedOrHidden)
    {
        InitializeComponent();
        _audioService = audioService;
        _mediaService = mediaService;
        _monitorService = monitorService;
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

        _audioService.VolumeChanged += OnExternalVolumeChanged;
        _mediaService.TrackChanged += OnExternalTrackChanged;
        Closed += (_, _) =>
        {
            _audioService.VolumeChanged -= OnExternalVolumeChanged;
            _mediaService.TrackChanged -= OnExternalTrackChanged;
        };
    }

    private void OnExternalTrackChanged(MediaTrackInfo track)
    {
        if (!IsVisible) return;
        Dispatcher.BeginInvoke(SyncMediaAndAudio);
    }

    private void OnExternalVolumeChanged(int percent, bool muted)
    {
        if (!IsVisible || _draggingSoundPill || _draggingCcVolume) return;
        Dispatcher.BeginInvoke(() =>
        {
            UpdatePillVisual(SoundPillTrack, SoundPillFill, SoundVolumeLabel, percent);
            UpdatePillVisual(CcVolumeTrack, CcVolumeFill, CcVolumeLabel, percent);
            CcMuteGlyph.Text = muted ? "\uE74F" : "\uE767";
        });
    }

    public void ToggleModeAt(ControlFlyoutMode mode, Point anchorScreenPx, DisplayMonitorInfo mon, bool openDown)
    {
        if (IsVisible && _currentMode == mode)
        {
            Hide();
            _onClosedOrHidden();
            return;
        }

        _currentMode = mode;
        _lastAnchorPx = anchorScreenPx;
        _lastMonitor = mon;
        _lastOpenDown = openDown;

        BluetoothView.Visibility = mode == ControlFlyoutMode.Bluetooth ? Visibility.Visible : Visibility.Collapsed;
        SoundView.Visibility = mode == ControlFlyoutMode.Sound ? Visibility.Visible : Visibility.Collapsed;
        ControlCenterView.Visibility = mode == ControlFlyoutMode.ControlCenter ? Visibility.Visible : Visibility.Collapsed;

        Opacity = 0;
        Show();
        UpdateLayout();
        SyncMediaAndAudio();
        UpdatePillVisual(CcBrightnessTrack, CcBrightnessFill, CcBrightnessLabel, _currentBrightness);
        RepositionAtLastAnchor();

        Opacity = 1;
        Activate();

        if (mode == ControlFlyoutMode.Bluetooth)
        {
            _ = RefreshBluetoothViewAsync();
        }
        else if (mode == ControlFlyoutMode.Sound)
        {
            _ = RefreshAudioOutputsAsync();
        }
        else
        {
            CcWifiSub.Text = _monitorService.CurrentMetrics.IsNetworkConnected ? "Connected" : "Offline";
            CcWifiCircle.Background = _monitorService.CurrentMetrics.IsNetworkConnected ? ActiveBlueBrush : InactiveCircleBrush;
            SyncFocusDndState();
            _ = RefreshControlCenterBluetoothAsync();
            _ = RefreshBrightnessAsync();
        }
    }

    private void RepositionAtLastAnchor()
    {
        if (_lastMonitor == null || !IsVisible) return;
        UpdateLayout();

        var mon = _lastMonitor;
        var visualDpi = VisualTreeHelper.GetDpi(this);
        double scaleX = Math.Max(mon.DpiScaleX, visualDpi.DpiScaleX);
        double scaleY = Math.Max(mon.DpiScaleY, visualDpi.DpiScaleY);

        double wDip = ActualWidth > 0 ? ActualWidth : Width;
        double hDip = ActualHeight > 0 ? ActualHeight : 340;
        int pxW = (int)Math.Round(wDip * scaleX);
        int pxH = (int)Math.Round(hDip * scaleY);
        int gapPx = (int)Math.Round(10 * scaleY);

        int minLeft = mon.MonitorPx.Left + 10;
        int maxLeft = Math.Max(minLeft, mon.MonitorPx.Right - pxW - 10);
        int pxLeft = Math.Clamp((int)Math.Round(_lastAnchorPx.X) - pxW / 2, minLeft, maxLeft);

        int minTop = mon.MonitorPx.Top + 10;
        int maxTop = Math.Max(minTop, mon.MonitorPx.Bottom - pxH - 10);
        int pxTop = _lastOpenDown
            ? Math.Clamp((int)Math.Round(_lastAnchorPx.Y) + gapPx, minTop, maxTop)
            : Math.Clamp((int)Math.Round(_lastAnchorPx.Y) - pxH - gapPx, minTop, maxTop);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, pxLeft, pxTop, pxW, pxH, Win32.SWP_NOACTIVATE);
        }
    }

    private static void UpdatePillVisual(Border track, Border fill, TextBlock label, int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        label.Text = clamped.ToString();
        double trackW = track.ActualWidth > 0 ? track.ActualWidth : 240.0;
        double minW = 26.0;
        fill.Width = minW + (Math.Max(0, trackW - minW) * (clamped / 100.0));
    }

    private void SyncMediaAndAudio()
    {
        _audioService.ReadCurrentVolume();
        int vol = Math.Clamp(_audioService.VolumePercent, 0, 100);
        UpdatePillVisual(SoundPillTrack, SoundPillFill, SoundVolumeLabel, vol);
        UpdatePillVisual(CcVolumeTrack, CcVolumeFill, CcVolumeLabel, vol);
        CcMuteGlyph.Text = _audioService.IsMuted ? "\uE74F" : "\uE767";

        var track = _mediaService.CurrentTrack;
        string title = string.IsNullOrWhiteSpace(track.Title) ? "Nothing Playing" : track.Title;
        string artist = string.IsNullOrWhiteSpace(track.Artist) ? "No active media session" : track.Artist;
        string playGlyph = track.IsPlaying ? "\uE769" : "\uE768";

        SoundMediaTitle.Text = title;
        SoundMediaArtist.Text = artist;
        SoundMediaArt.Source = track.AlbumArt;
        SoundPlayGlyph.Text = playGlyph;

        CcMediaTitle.Text = title;
        CcMediaArt.Source = track.AlbumArt;
        CcPlayGlyph.Text = playGlyph;
    }

    private async Task RefreshBluetoothViewAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            var bt = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            bool isOn = bt != null && bt.State == RadioState.On;

            await Dispatcher.InvokeAsync(() =>
            {
                _syncingSliders = true;
                BtPowerSwitch.IsChecked = isOn;
                _syncingSliders = false;
                BtDevicesList.Children.Clear();
            });

            var devices = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelector());
            await Dispatcher.InvokeAsync(() =>
            {
                BtDevicesList.Children.Clear();
                if (devices.Count == 0)
                {
                    BtDevicesList.Children.Add(new TextBlock
                    {
                        Text = "No paired Bluetooth devices",
                        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        FontSize = 12,
                        Margin = new Thickness(6, 8, 6, 8)
                    });
                    return;
                }

                foreach (var dev in devices.Take(14))
                {
                    bool connected = false;
                    if (dev.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var connObj) && connObj is bool b)
                        connected = b;

                    BtDevicesList.Children.Add(BuildDeviceRow(dev.Name, PickBluetoothGlyph(dev.Name), connected, () =>
                    {
                        SafeLaunch("ms-settings:bluetooth");
                    }));
                }
                RepositionAtLastAnchor();
            });
        }
        catch { }
    }

    private static string PickBluetoothGlyph(string name)
    {
        string lower = name.ToLowerInvariant();
        if (lower.Contains("controller") || lower.Contains("gamepad") || lower.Contains("xbox") || lower.Contains("dualsense"))
            return "\uE7FC";
        if (lower.Contains("phone") || lower.Contains("iphone") || lower.Contains("galaxy"))
            return "\uE8EA";
        if (lower.Contains("keyboard"))
            return "\uE765";
        if (lower.Contains("mouse"))
            return "\uE962";
        return "\uE7F6";
    }

    private async Task RefreshAudioOutputsAsync()
    {
        try
        {
            string defaultId = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector());
            await Dispatcher.InvokeAsync(() =>
            {
                AudioOutputsList.Children.Clear();
                foreach (var dev in devices.Where(d => d.IsEnabled).Take(8))
                {
                    bool isDefault = string.Equals(dev.Id, defaultId, StringComparison.OrdinalIgnoreCase);
                    string glyph = dev.Name.Contains("Headphone", StringComparison.OrdinalIgnoreCase) || dev.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase)
                        ? "\uE7F6"
                        : "\uE7F5";

                    AudioOutputsList.Children.Add(BuildDeviceRow(dev.Name, glyph, isDefault, () =>
                    {
                        SafeLaunch("ms-settings:sound");
                    }));
                }
                RepositionAtLastAnchor();
            });
        }
        catch { }
    }

    private UIElement BuildDeviceRow(string name, string glyph, bool isActive, Action onClick)
    {
        var row = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 1, 0, 1),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand
        };
        row.MouseEnter += (_, _) => row.Background = RowHoverBrush;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) =>
        {
            Hide();
            _onClosedOrHidden();
            onClick();
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var circle = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = isActive ? ActiveBlueBrush : InactiveCircleBrush,
            Margin = new Thickness(0, 0, 10, 0),
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = IconFont,
                Foreground = Brushes.White,
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(circle, 0);

        var tb = new TextBlock
        {
            Text = name,
            Foreground = isActive ? Brushes.White : new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            FontSize = 12.5,
            FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(tb, 1);

        grid.Children.Add(circle);
        grid.Children.Add(tb);
        row.Child = grid;
        return row;
    }

    private async Task RefreshControlCenterBluetoothAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            var bt = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            bool isOn = bt != null && bt.State == RadioState.On;
            await Dispatcher.InvokeAsync(() =>
            {
                CcBtSub.Text = isOn ? "On" : "Off";
                CcBtCircle.Background = isOn ? ActiveBlueBrush : InactiveCircleBrush;
            });
        }
        catch { }
    }

    private async Task ToggleBluetoothRadioAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            var bt = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            if (bt != null)
            {
                var next = bt.State == RadioState.On ? RadioState.Off : RadioState.On;
                await bt.SetStateAsync(next);
            }
        }
        catch { }
    }

    private async Task RefreshBrightnessAsync()
    {
        int current = await Task.Run(BrightnessService.GetBrightness);
        _currentBrightness = Math.Clamp(current, 5, 100);
        await Dispatcher.InvokeAsync(() =>
        {
            UpdatePillVisual(CcBrightnessTrack, CcBrightnessFill, CcBrightnessLabel, _currentBrightness);
        });
    }

    private static int PercentFromTrackPointer(Border track, MouseEventArgs e)
    {
        double w = track.ActualWidth;
        if (w <= 26) return 50;
        double x = e.GetPosition(track).X;
        double ratio = Math.Clamp((x - 13.0) / (w - 26.0), 0.0, 1.0);
        return (int)Math.Round(ratio * 100.0);
    }

    private void ApplyVolumeFromPill(int v)
    {
        int clamped = Math.Clamp(v, 0, 100);
        UpdatePillVisual(SoundPillTrack, SoundPillFill, SoundVolumeLabel, clamped);
        UpdatePillVisual(CcVolumeTrack, CcVolumeFill, CcVolumeLabel, clamped);
        _audioService.SetVolume(clamped);
    }

    private void ApplyBrightnessFromPill(int v)
    {
        _currentBrightness = Math.Clamp(v, 5, 100);
        UpdatePillVisual(CcBrightnessTrack, CcBrightnessFill, CcBrightnessLabel, _currentBrightness);
        BrightnessService.SetBrightnessCoalesced(_currentBrightness);
    }

    private void SoundPill_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingSoundPill = true;
        SoundPillTrack.CaptureMouse();
        ApplyVolumeFromPill(PercentFromTrackPointer(SoundPillTrack, e));
    }

    private void SoundPill_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_draggingSoundPill || e.LeftButton != MouseButtonState.Pressed) return;
        ApplyVolumeFromPill(PercentFromTrackPointer(SoundPillTrack, e));
    }

    private void SoundPill_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_draggingSoundPill) return;
        _draggingSoundPill = false;
        SoundPillTrack.ReleaseMouseCapture();
    }

    private void SoundPill_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        ApplyVolumeFromPill(_audioService.VolumePercent + (e.Delta > 0 ? 4 : -4));
        e.Handled = true;
    }

    private void CcVolumePill_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingCcVolume = true;
        CcVolumeTrack.CaptureMouse();
        ApplyVolumeFromPill(PercentFromTrackPointer(CcVolumeTrack, e));
    }

    private void CcVolumePill_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_draggingCcVolume || e.LeftButton != MouseButtonState.Pressed) return;
        ApplyVolumeFromPill(PercentFromTrackPointer(CcVolumeTrack, e));
    }

    private void CcVolumePill_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_draggingCcVolume) return;
        _draggingCcVolume = false;
        CcVolumeTrack.ReleaseMouseCapture();
    }

    private void CcBrightnessPill_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingCcBrightness = true;
        CcBrightnessTrack.CaptureMouse();
        ApplyBrightnessFromPill(PercentFromTrackPointer(CcBrightnessTrack, e));
    }

    private void CcBrightnessPill_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_draggingCcBrightness || e.LeftButton != MouseButtonState.Pressed) return;
        ApplyBrightnessFromPill(PercentFromTrackPointer(CcBrightnessTrack, e));
    }

    private void CcBrightnessPill_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_draggingCcBrightness) return;
        _draggingCcBrightness = false;
        CcBrightnessTrack.ReleaseMouseCapture();
    }

    private void CcBrightnessPill_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        ApplyBrightnessFromPill(_currentBrightness + (e.Delta > 0 ? 5 : -5));
        e.Handled = true;
    }

    private async void BtPowerSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_syncingSliders) return;
        await ToggleBluetoothRadioAsync();
        await RefreshBluetoothViewAsync();
    }

    private void RefreshBt_Click(object sender, RoutedEventArgs e) => _ = RefreshBluetoothViewAsync();
    private void OpenBtSettings_Click(object sender, MouseButtonEventArgs e) { Hide(); _onClosedOrHidden(); SafeLaunch("ms-settings:bluetooth"); }
    private void OpenSoundSettings_Click(object sender, MouseButtonEventArgs e) { Hide(); _onClosedOrHidden(); SafeLaunch("ms-settings:sound"); }

    private void CcMute_Click(object sender, RoutedEventArgs e)
    {
        _audioService.ToggleMute();
        CcMuteGlyph.Text = _audioService.IsMuted ? "\uE74F" : "\uE767";
    }

    private void CcWifi_Click(object sender, MouseButtonEventArgs e) { Hide(); _onClosedOrHidden(); SafeLaunch("ms-availablenetworks:"); }

    private async void CcBt_Click(object sender, MouseButtonEventArgs e)
    {
        await ToggleBluetoothRadioAsync();
        await RefreshControlCenterBluetoothAsync();
    }

    private void CcHotspot_Click(object sender, MouseButtonEventArgs e) { Hide(); _onClosedOrHidden(); SafeLaunch("ms-settings:network-mobilehotspot"); }

    private const string NotificationsRegPath = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    private const string ToastsEnabledValue = "NOC_GLOBAL_SETTING_TOASTS_ENABLED";

    private void SyncFocusDndState()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(NotificationsRegPath, false);
            object? val = key?.GetValue(ToastsEnabledValue);
            bool toastsDisabled = val is int i && i == 0;
            _focusEnabled = toastsDisabled;
        }
        catch { }

        CcFocusCircle.Background = _focusEnabled ? FocusPurpleBrush : InactiveCircleBrush;
        CcFocusCard.BorderBrush = _focusEnabled
            ? new SolidColorBrush(Color.FromArgb(140, 167, 139, 250))
            : new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
    }

    private void CcFocus_Click(object sender, MouseButtonEventArgs e)
    {
        _focusEnabled = !_focusEnabled;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(NotificationsRegPath, true);
            key?.SetValue(ToastsEnabledValue, _focusEnabled ? 0 : 1, Microsoft.Win32.RegistryValueKind.DWord);
        }
        catch { }

        SyncFocusDndState();
    }

    private void CcTaskView_Click(object sender, MouseButtonEventArgs e)
    {
        Hide();
        _onClosedOrHidden();
        keybd_event(0x5B, 0, 0, UIntPtr.Zero);
        keybd_event(0x09, 0, 0, UIntPtr.Zero);
        keybd_event(0x09, 0, 2, UIntPtr.Zero);
        keybd_event(0x5B, 0, 2, UIntPtr.Zero);
    }

    private void CcMirror_Click(object sender, MouseButtonEventArgs e)
    {
        Hide();
        _onClosedOrHidden();
        SafeLaunch("DisplaySwitch.exe");
    }

    private async void MediaPrev_Click(object sender, RoutedEventArgs e)
    {
        await _mediaService.PreviousAsync();
        SyncMediaAndAudio();
    }

    private async void MediaPlayPause_Click(object sender, RoutedEventArgs e)
    {
        await _mediaService.PlayPauseAsync();
        SyncMediaAndAudio();
    }

    private async void MediaNext_Click(object sender, RoutedEventArgs e)
    {
        await _mediaService.NextAsync();
        SyncMediaAndAudio();
    }

    private static void SafeLaunch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }
}
