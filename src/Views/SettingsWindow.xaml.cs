using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;
using Taskpa.Models;
using Taskpa.Native;
using Taskpa.Services;

namespace Taskpa.Views;

public partial class SettingsWindow : Window
{
    private const string RUN_REG_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string APP_NAME = "Taskpa";

    private readonly AppSettings _settings;
    private readonly DynamicIslandWindow _islandWindow;
    private bool _recordingTaskbarHotkey;
    private bool _isInitializing = true;

    public SettingsWindow(AppSettings settings, DynamicIslandWindow islandWindow)
    {
        _settings = settings;
        _islandWindow = islandWindow;

        InitializeComponent();

        Loaded += SettingsWindow_Loaded;
        PreviewKeyDown += SettingsWindow_PreviewKeyDown;
        Closing += (s, e) => { e.Cancel = true; Hide(); };
    }

    private void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _isInitializing = true;
        Activate();
        Focus();

        double dockTrans = Math.Clamp(Math.Round((1.0 - _settings.DockOpacity) * 100.0), 0, 100);
        OpacitySlider.Value = dockTrans;
        OpacityValueText.Text = $"{dockTrans:0}%";

        RadiusSlider.Value = _settings.DockCornerRadius;
        RadiusValueText.Text = $"{_settings.DockCornerRadius}px";

        DockHeightSlider.Value = _settings.DockHeight;
        DockHeightValueText.Text = $"{_settings.DockHeight}px";

        IslandWidthSlider.Value = Math.Clamp(_settings.IslandWidth, IslandWidthSlider.Minimum, IslandWidthSlider.Maximum);
        IslandWidthValueText.Text = $"{Math.Round(_settings.IslandWidth)}px";

        double islandTrans = Math.Clamp(Math.Round((1.0 - _settings.IslandOpacity) * 100.0), 0, 100);
        IslandOpacitySlider.Value = islandTrans;
        IslandOpacityValueText.Text = $"{islandTrans:0}%";

        IslandEnableCheck.IsChecked = _settings.IslandEnabled;
        IslandAutoHideCheck.IsChecked = _settings.IslandAutoHide;
        IslandAutoMediaCheck.IsChecked = _settings.IslandAutoExpandMedia;

        var widgets = _settings.DockWidgets ?? AppSettings.CreateDefaultDockWidgets();
        ShowWeatherCheck.IsChecked = widgets.Any(w => string.Equals(w, "weather", StringComparison.OrdinalIgnoreCase));
        ShowClockCheck.IsChecked = widgets.Any(w => string.Equals(w, "calendar", StringComparison.OrdinalIgnoreCase));
        DockAutoHideCheck.IsChecked = _settings.DockAutoHide;
        LockDockIconsCheck.IsChecked = _settings.LockDockIcons;

        if (_settings.DockPosition == "Top")
        {
            PosTopRadio.IsChecked = true;
        }
        else
        {
            PosBottomRadio.IsChecked = true;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RUN_REG_KEY, false);
            StartupCheck.IsChecked = key?.GetValue(APP_NAME) != null;
        }
        catch { }

        HideTaskbarCheck.IsChecked = TaskbarManager.IsTaskbarHidden;
        TaskbarHotkeyDisplayText.Text = $"Current: {_settings.HideTaskbarHotkeyDisplay}";
        RebuildMonitorSelector();
        UpdateRamDisplay();
        _isInitializing = false;
    }

    private void RebuildMonitorSelector()
    {
        if (MonitorSelectorPanel == null) return;
        MonitorSelectorPanel.Children.Clear();
        var monitors = MonitorHelper.GetMonitors();

        Button MakeMonitorChip(string label, int index)
        {
            bool selected = index == _settings.TargetMonitorIndex;
            var btn = new Button
            {
                Content = selected ? $"✓ {label}" : label,
                Style = (Style)FindResource("ThemeChipBtn"),
                Background = selected
                    ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(72, 110, 231, 183))
                    : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(16, 255, 255, 255)),
                BorderBrush = selected
                    ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(180, 110, 231, 183))
                    : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(30, 255, 255, 255))
            };
            btn.Click += (_, _) =>
            {
                _settings.TargetMonitorIndex = index;
                _settings.Save();
                RebuildMonitorSelector();
            };
            return btn;
        }

        if (monitors.Count > 1)
        {
            MonitorSelectorPanel.Children.Add(MakeMonitorChip($"All Displays ({monitors.Count})", -1));
        }

        foreach (var mon in monitors)
        {
            MonitorSelectorPanel.Children.Add(MakeMonitorChip(mon.DisplayName, mon.Index));
        }
    }

    private void UpdateRamDisplay()
    {
        double mb = MemoryOptimizer.GetWorkingSetMb();
        RamFootprintText.Text = $"RAM: {mb:0.0} MB (Ultra-Optimized)";
    }

    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
            DragMove();
    }

    private void TabNav_Click(object sender, RoutedEventArgs e)
    {
        SectionAppearance.Visibility = TabNavAppearance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionIsland.Visibility = TabNavIsland.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionDock.Visibility = TabNavDock.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SectionSystem.Visibility = TabNavSystem.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (TabNavAppearance.IsChecked == true)
        {
            PageHeaderTitle.Text = "Appearance & Glass";
            PageHeaderSub.Text = "Customize Liquid Glass presets, translucency, and corner geometry.";
        }
        else if (TabNavIsland.IsChecked == true)
        {
            PageHeaderTitle.Text = "Dynamic Island";
            PageHeaderSub.Text = "Configure notch behavior, pill size, and preview modes.";
        }
        else if (TabNavDock.IsChecked == true)
        {
            PageHeaderTitle.Text = "Smart Dock";
            PageHeaderSub.Text = "Tune auto-hide, icon height, and dock modules.";
        }
        else
        {
            PageHeaderTitle.Text = "System & Hotkeys";
            PageHeaderSub.Text = "Startup, Windows Taskbar WorkArea integration, hotkeys, and RAM telemetry.";
            UpdateRamDisplay();
        }
    }

    private void Theme_DarkGlass_Click(object sender, RoutedEventArgs e)
    {
        _settings.ThemeName = "Glass";
        _settings.Save();
    }

    private void Theme_LightGlass_Click(object sender, RoutedEventArgs e)
    {
        _settings.ThemeName = "White";
        _settings.Save();
    }

    private void Theme_CyberNeon_Click(object sender, RoutedEventArgs e)
    {
        _settings.ThemeName = "Tahoe";
        _settings.Save();
    }

    private void Theme_Emerald_Click(object sender, RoutedEventArgs e)
    {
        _settings.ThemeName = "iOSGlass";
        _settings.Save();
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || _settings == null || OpacityValueText == null) return;
        double transPct = Math.Clamp(Math.Round(e.NewValue), 0, 100);
        _settings.DockOpacity = Math.Clamp(1.0 - (transPct / 100.0), 0.0, 1.0);
        OpacityValueText.Text = $"{transPct:0}%";
        _settings.Save();
    }

    private void RadiusSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || _settings == null || RadiusValueText == null) return;
        _settings.DockCornerRadius = e.NewValue;
        RadiusValueText.Text = $"{Math.Round(e.NewValue)}px";
        _settings.Save();
    }

    private void DockHeightSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || _settings == null || DockHeightValueText == null) return;
        _settings.DockHeight = e.NewValue;
        DockHeightValueText.Text = $"{Math.Round(e.NewValue)}px";
        _settings.Save();
    }

    private void IslandWidthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || _settings == null || IslandWidthValueText == null) return;
        _settings.IslandWidth = e.NewValue;
        IslandWidthValueText.Text = $"{Math.Round(e.NewValue)}px";
        _settings.Save();
    }

    private void IslandOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || _settings == null || IslandOpacityValueText == null) return;
        double transPct = Math.Clamp(Math.Round(e.NewValue), 0, 100);
        _settings.IslandOpacity = Math.Clamp(1.0 - (transPct / 100.0), 0.0, 1.0);
        IslandOpacityValueText.Text = $"{transPct:0}%";
        _settings.Save();
    }

    private void IslandStyle_ThinLine_Click(object sender, RoutedEventArgs e)
    {
        _settings.IslandStyle = "ThinLine";
        _settings.Save();
    }

    private void IslandStyle_Notch_Click(object sender, RoutedEventArgs e)
    {
        _settings.IslandStyle = "Notch";
        _settings.Save();
    }

    private void IslandStyle_Floating_Click(object sender, RoutedEventArgs e)
    {
        _settings.IslandStyle = "Floating";
        _settings.Save();
    }

    private void Position_Click(object sender, RoutedEventArgs e)
    {
        _settings.DockPosition = PosTopRadio.IsChecked == true ? "Top" : "Bottom";
        _settings.Save();
    }

    private void IslandSetting_Changed(object sender, RoutedEventArgs e)
    {
        _settings.IslandEnabled = IslandEnableCheck.IsChecked == true;
        _settings.IslandAutoHide = IslandAutoHideCheck.IsChecked == true;
        _settings.IslandAutoExpandMedia = IslandAutoMediaCheck.IsChecked == true;
        _settings.Save();
    }

    private void DockSetting_Changed(object sender, RoutedEventArgs e)
    {
        _settings.DockAutoHide = DockAutoHideCheck.IsChecked == true;
        _settings.LockDockIcons = LockDockIconsCheck.IsChecked == true;
        _settings.ShowWeather = ShowWeatherCheck.IsChecked == true;
        _settings.ShowClock = ShowClockCheck.IsChecked == true;

        _settings.DockWidgets ??= AppSettings.CreateDefaultDockWidgets();
        SetDockWidgetEnabled("weather", _settings.ShowWeather);
        SetDockWidgetEnabled("calendar", _settings.ShowClock);

        _settings.Save();
    }

    private void SetDockWidgetEnabled(string widgetId, bool enabled)
    {
        bool exists = _settings.DockWidgets.Any(w => string.Equals(w, widgetId, StringComparison.OrdinalIgnoreCase));
        if (enabled && !exists) _settings.DockWidgets.Add(widgetId);
        else if (!enabled && exists) _settings.DockWidgets.RemoveAll(w => string.Equals(w, widgetId, StringComparison.OrdinalIgnoreCase));
    }

    private void TestIsland_Mini(object sender, RoutedEventArgs e) => _islandWindow.SwitchState(DynamicIslandWindow.IslandState.Mini);
    private void TestIsland_Media(object sender, RoutedEventArgs e) => _islandWindow.SwitchState(DynamicIslandWindow.IslandState.Media);
    private void TestIsland_Hardware(object sender, RoutedEventArgs e) => _islandWindow.SwitchState(DynamicIslandWindow.IslandState.Hardware);
    private void TestIsland_Volume(object sender, RoutedEventArgs e) => _islandWindow.SwitchState(DynamicIslandWindow.IslandState.Volume);
    private void TestIsland_Expanded(object sender, RoutedEventArgs e) => _islandWindow.SwitchState(DynamicIslandWindow.IslandState.Expanded);

    private void StartupCheck_Click(object sender, RoutedEventArgs e)
    {
        bool enable = StartupCheck.IsChecked == true;
        _settings.RunAtStartup = enable;
        App.SyncWindowsStartupRegistry(enable);
        _settings.Save();
    }

    private void HideTaskbarCheck_Click(object sender, RoutedEventArgs e)
    {
        bool hide = HideTaskbarCheck.IsChecked == true;
        _settings.HideWindowsTaskbar = hide;
        _settings.Save();
        TaskbarManager.SetNativeTaskbarVisibility(!hide);
    }

    private void EditTaskbarHotkey_Click(object sender, RoutedEventArgs e)
    {
        _recordingTaskbarHotkey = !_recordingTaskbarHotkey;
        EditTaskbarHotkeyBtn.Content = _recordingTaskbarHotkey ? "Press keys... (Esc)" : "Edit Hotkey";
        if (_recordingTaskbarHotkey)
        {
            Focus();
        }
    }

    private void ResetTaskbarHotkey_Click(object sender, RoutedEventArgs e)
    {
        _recordingTaskbarHotkey = false;
        EditTaskbarHotkeyBtn.Content = "Edit Hotkey";
        _settings.HideTaskbarHotkeyModifiers = Win32.MOD_WIN | Win32.MOD_ALT;
        _settings.HideTaskbarHotkeyVk = 0x48;
        _settings.HideTaskbarHotkeyDisplay = AppSettings.FormatHotkey(_settings.HideTaskbarHotkeyModifiers, _settings.HideTaskbarHotkeyVk);
        TaskbarHotkeyDisplayText.Text = $"Current: {_settings.HideTaskbarHotkeyDisplay}";
        _settings.Save();
    }

    private void SettingsWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_recordingTaskbarHotkey) return;
        e.Handled = true;

        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        if (key == System.Windows.Input.Key.Escape)
        {
            _recordingTaskbarHotkey = false;
            EditTaskbarHotkeyBtn.Content = "Edit Hotkey";
            return;
        }

        if (key is System.Windows.Input.Key.LeftCtrl or System.Windows.Input.Key.RightCtrl
            or System.Windows.Input.Key.LeftAlt or System.Windows.Input.Key.RightAlt
            or System.Windows.Input.Key.LeftShift or System.Windows.Input.Key.RightShift
            or System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin)
        {
            return;
        }

        uint mods = 0;
        var kbMods = System.Windows.Input.Keyboard.Modifiers;
        if ((kbMods & System.Windows.Input.ModifierKeys.Control) != 0) mods |= Win32.MOD_CONTROL;
        if ((kbMods & System.Windows.Input.ModifierKeys.Alt) != 0) mods |= Win32.MOD_ALT;
        if ((kbMods & System.Windows.Input.ModifierKeys.Shift) != 0) mods |= Win32.MOD_SHIFT;
        if ((kbMods & System.Windows.Input.ModifierKeys.Windows) != 0) mods |= Win32.MOD_WIN;

        bool isFunctionKey = key >= System.Windows.Input.Key.F1 && key <= System.Windows.Input.Key.F12;
        if (mods == 0 && !isFunctionKey)
        {
            TaskbarHotkeyDisplayText.Text = "Hold Ctrl / Alt / Shift / Win + a key";
            return;
        }

        uint vk = (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(key);
        _settings.HideTaskbarHotkeyModifiers = mods;
        _settings.HideTaskbarHotkeyVk = vk;
        _settings.HideTaskbarHotkeyDisplay = AppSettings.FormatHotkey(mods, vk);

        _recordingTaskbarHotkey = false;
        EditTaskbarHotkeyBtn.Content = "Edit Hotkey";
        TaskbarHotkeyDisplayText.Text = $"Current: {_settings.HideTaskbarHotkeyDisplay}";
        _settings.Save();
    }

    private void TrimRam_Click(object sender, RoutedEventArgs e)
    {
        MemoryOptimizer.TrimWorkingSet(force: true);
        UpdateRamDisplay();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }
}
