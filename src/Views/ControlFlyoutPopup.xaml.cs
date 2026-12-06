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
        BluetoothView.Visibility = mode == ControlFlyoutMode.Bluetooth ? Visibility.Visible : Visibility.Collapsed;
        SoundView.Visibility = mode == ControlFlyoutMode.Sound ? Visibility.Visible : Visibility.Collapsed;
        ControlCenterView.Visibility = mode == ControlFlyoutMode.ControlCenter ? Visibility.Visible : Visibility.Collapsed;

        SyncMediaAndAudio();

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
            _ = RefreshControlCenterBluetoothAsync();
            _ = RefreshBrightnessAsync();
        }

        Opacity = 0;
        Show();
        UpdateLayout();

        double wDip = ActualWidth > 0 ? ActualWidth : Width;
        double hDip = ActualHeight > 0 ? ActualHeight : 340;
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

    private void SyncMediaAndAudio()
    {
        _syncingSliders = true;
        int vol = Math.Clamp(_audioService.VolumePercent, 0, 100);
        SoundVolumeSlider.Value = vol;
        SoundVolumeLabel.Text = vol.ToString();
        CcVolumeSlider.Value = vol;
        CcVolumeLabel.Text = vol.ToString();
        CcMuteGlyph.Text = _audioService.IsMuted ? "\uE74F" : "\uE767";
        _syncingSliders = false;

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
        int current = await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo("powershell", "-NoProfile -Command \"(Get-CimInstance -Namespace root/WMI -ClassName WmiMonitorBrightness).CurrentBrightness\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true
                };
                using var proc = Process.Start(psi);
                string? output = proc?.StandardOutput.ReadToEnd()?.Trim();
                if (int.TryParse(output, out int val)) return Math.Clamp(val, 0, 100);
            }
            catch { }
            return -1;
        });

        if (current >= 0)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _syncingSliders = true;
                CcBrightnessSlider.Value = current;
                CcBrightnessLabel.Text = current.ToString();
                _syncingSliders = false;
            });
        }
    }

    private static void SetBrightnessAsync(int level)
    {
        int clamped = Math.Clamp(level, 5, 100);
        Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo("powershell", $"-NoProfile -Command \"(Get-WmiObject -Namespace root/WMI -Class WmiMonitorBrightnessMethods).WmiSetBrightness(1,{clamped})\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var proc = Process.Start(psi);
            }
            catch { }
        });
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

    private void SoundVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingSliders || SoundVolumeLabel == null) return;
        int v = (int)Math.Round(e.NewValue);
        SoundVolumeLabel.Text = v.ToString();
        _audioService.SetVolume(v);
    }

    private void CcVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingSliders || CcVolumeLabel == null) return;
        int v = (int)Math.Round(e.NewValue);
        CcVolumeLabel.Text = v.ToString();
        _audioService.SetVolume(v);
    }

    private void CcBrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingSliders || CcBrightnessLabel == null) return;
        int v = (int)Math.Round(e.NewValue);
        CcBrightnessLabel.Text = v.ToString();
        SetBrightnessAsync(v);
    }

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

    private void CcFocus_Click(object sender, MouseButtonEventArgs e)
    {
        _focusEnabled = !_focusEnabled;
        CcFocusCircle.Background = _focusEnabled ? FocusPurpleBrush : InactiveCircleBrush;
        SafeLaunch("ms-settings:quiethours");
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
