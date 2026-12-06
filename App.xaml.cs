using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Taskpa.Models;
using Taskpa.Native;
using Taskpa.Services;
using Taskpa.Views;

namespace Taskpa;

public partial class App : Application
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Taskpa", "debug.log");

    private DispatcherTimer? _memoryTimer;

    private SystemMonitorService? _monitorService;
    private MediaService? _mediaService;
    private ClipboardService? _clipboardService;
    private WeatherService? _weatherService;
    private WindowTrackerService? _windowTracker;
    private AudioControlService? _audioService;
    private PrivacyMonitorService? _privacyService;
    private AntigravityUsageService? _agyService;

    private DynamicIslandWindow? _islandWindow;
    private SmartDockWindow? _dockWindow;
    private readonly System.Collections.Generic.List<SmartDockWindow> _extraDocks = new();
    private readonly System.Collections.Generic.List<DynamicIslandWindow> _extraIslands = new();
    private ClipboardWindow? _clipboardWindow;
    private SettingsWindow? _settingsWindow;
    private LaunchpadWindow? _launchpadWindow;
    private AppSettings? _settings;

    private const int HOTKEY_DOCK_ID = 9001;
    private const int HOTKEY_ISLAND_ID = 9002;
    private const int HOTKEY_CLIPBOARD_ID = 9003;
    private const int HOTKEY_LAUNCHPAD_ID = 9004;
    private const int HOTKEY_WIN_TASKBAR_ID = 9005;

    private HwndSource? _hwndSource;
    private Win32.NOTIFYICONDATA _trayIconData;
    private bool _isTrayAdded;

    public App()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (s, args) =>
        {
            SafeLog($"Dispatcher Exception: {args.Exception}");
            args.Handled = true;
        };
    }

    private static void SafeLog(string message)
    {
        try
        {
            string? dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(LogPath, $"[{DateTime.Now:HH:mm:ss}] {message}\n");
        }
        catch { }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try
        {

            try
            {
                var cur = System.Diagnostics.Process.GetCurrentProcess();
                var others = System.Diagnostics.Process.GetProcessesByName(cur.ProcessName)
                    .Where(p => p.Id != cur.Id)
                    .ToList();
                foreach (var p in others)
                {
                    try { p.Kill(); } catch { }
                }
            }
            catch { }

            AppDomain.CurrentDomain.ProcessExit += (s, ev) => TaskbarManager.RestoreNativeTaskbar();
            AppDomain.CurrentDomain.UnhandledException += (s, ev) =>
            {
                SafeLog($"Unhandled: {ev.ExceptionObject}");
                TaskbarManager.RestoreNativeTaskbar();
            };

            _settings = AppSettings.Load();

            _monitorService = new SystemMonitorService();
            _mediaService = new MediaService();
            _clipboardService = new ClipboardService();
            _weatherService = new WeatherService();
            _windowTracker = new WindowTrackerService(Dispatcher);
            _audioService = new AudioControlService();
            _privacyService = new PrivacyMonitorService();
            _agyService = new AntigravityUsageService();

            _monitorService.Start();
            _weatherService.Start();
            _audioService.Start();
            _privacyService.Start();
            _agyService.Start();
            _windowTracker.Start();

            if (_settings.HideWindowsTaskbar)
            {
                TaskbarManager.SetNativeTaskbarVisibility(false);
            }

            SyncWindowsStartupRegistry(_settings.RunAtStartup);

            _islandWindow = new DynamicIslandWindow(
                _monitorService,
                _mediaService,
                _audioService,
                _privacyService,
                _windowTracker,
                _agyService,
                _settings,
                openSettingsAction: ToggleSettings);

            _dockWindow = new SmartDockWindow(
                toggleIslandAction: ToggleIsland,
                toggleClipboardAction: ToggleClipboard,
                toggleSettingsAction: ToggleSettings,
                toggleLaunchpadAction: ToggleLaunchpad,
                settings: _settings,
                weatherService: _weatherService,
                windowTracker: _windowTracker,
                audioService: _audioService,
                monitorService: _monitorService,
                mediaService: _mediaService);

            _dockWindow.Show();
            if (_settings.IslandEnabled)
            {
                _islandWindow.Show();
            }

            if (_settings.OpenSettingsOnStartup)
            {
                ToggleSettings();
            }

            _clipboardService.RegisterListener(_dockWindow);

            SetupNativeHooksAndTray();
            SyncMultiMonitorWindows();
            _settings.SettingsChanged += ReRegisterTaskbarHotkey;
            _settings.SettingsChanged += SyncMultiMonitorWindows;

            Task.Run(async () =>
            {
                try { await _mediaService.InitializeAsync(); }
                catch (Exception ex) { SafeLog($"Media init error: {ex.Message}"); }
            });

            var startupTrim = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3.5) };
            startupTrim.Tick += (s, ev) =>
            {
                startupTrim.Stop();
                MemoryOptimizer.TrimWorkingSet(force: true);
            };
            startupTrim.Start();

            _memoryTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(90) };
            _memoryTimer.Tick += (s, ev) => MemoryOptimizer.TrimWorkingSet(force: false);
            _memoryTimer.Start();
        }
        catch (Exception ex)
        {
            SafeLog($"Startup Exception: {ex}");
        }
    }

    private void SetupNativeHooksAndTray()
    {
        if (_dockWindow == null) return;

        var helper = new WindowInteropHelper(_dockWindow);
        IntPtr hwnd = helper.Handle;

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(HwndHook);

        Win32.RegisterHotKey(hwnd, HOTKEY_DOCK_ID, Win32.MOD_WIN | Win32.MOD_ALT | Win32.MOD_NOREPEAT, 0x54);
        Win32.RegisterHotKey(hwnd, HOTKEY_ISLAND_ID, Win32.MOD_WIN | Win32.MOD_ALT | Win32.MOD_NOREPEAT, 0x49);
        Win32.RegisterHotKey(hwnd, HOTKEY_CLIPBOARD_ID, Win32.MOD_WIN | Win32.MOD_ALT | Win32.MOD_NOREPEAT, 0x56);
        Win32.RegisterHotKey(hwnd, HOTKEY_LAUNCHPAD_ID, Win32.MOD_WIN | Win32.MOD_ALT | Win32.MOD_NOREPEAT, 0x4C);
        ReRegisterTaskbarHotkey();

        _trayIconData = new Win32.NOTIFYICONDATA
        {
            hWnd = hwnd,
            uID = 1001,
            uFlags = Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP,
            uCallbackMessage = Win32.WM_TRAYICON,
            hIcon = Win32.LoadIcon(IntPtr.Zero, Win32.IDI_APPLICATION),
            szTip = "Taskpa — Liquid Glass Taskbar & Dynamic Island"
        };

        _isTrayAdded = Win32.Shell_NotifyIcon(Win32.NIM_ADD, ref _trayIconData);
    }

    private void ReRegisterTaskbarHotkey()
    {
        if (_dockWindow == null || _settings == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            var hwnd = new WindowInteropHelper(_dockWindow).Handle;
            if (hwnd == IntPtr.Zero) return;
            Win32.UnregisterHotKey(hwnd, HOTKEY_WIN_TASKBAR_ID);
            if (_settings.HideTaskbarHotkeyVk != 0)
            {
                Win32.RegisterHotKey(
                    hwnd,
                    HOTKEY_WIN_TASKBAR_ID,
                    _settings.HideTaskbarHotkeyModifiers | (uint)Win32.MOD_NOREPEAT,
                    _settings.HideTaskbarHotkeyVk);
            }
        });
    }

    private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_HOTKEY)
        {
            switch (wParam.ToInt32())
            {
                case HOTKEY_DOCK_ID: ToggleDock(); handled = true; break;
                case HOTKEY_ISLAND_ID: ToggleIsland(); handled = true; break;
                case HOTKEY_CLIPBOARD_ID: ToggleClipboard(); handled = true; break;
                case HOTKEY_LAUNCHPAD_ID: ToggleLaunchpad(); handled = true; break;
                case HOTKEY_WIN_TASKBAR_ID:
                    bool nextVisible = TaskbarManager.IsTaskbarHidden;
                    TaskbarManager.SetNativeTaskbarVisibility(nextVisible);
                    if (_settings != null)
                    {
                        _settings.HideWindowsTaskbar = !nextVisible;
                    }
                    handled = true;
                    break;
            }
        }
        else if (msg == Win32.WM_TRAYICON)
        {
            int eventId = lParam.ToInt32();
            if (eventId == Win32.WM_RBUTTONUP)
            {
                ShowTrayContextMenu();
                handled = true;
            }
            else if (eventId == Win32.WM_LBUTTONDBLCLK)
            {
                ToggleSettings();
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private void ShowTrayContextMenu()
    {
        var menu = new ContextMenu();

        var header = new MenuItem { Header = $"Taskpa (RAM: {MemoryOptimizer.GetWorkingSetMb():0.0} MB)", IsEnabled = false };
        var islandItem = new MenuItem { Header = "Toggle Dynamic Island (Win+Alt+I)" };
        islandItem.Click += (s, e) => ToggleIsland();

        var dockItem = new MenuItem { Header = "Toggle Smart Taskbar (Win+Alt+T)" };
        dockItem.Click += (s, e) => ToggleDock();

        var clipItem = new MenuItem { Header = "Clipboard Shelf (Win+Alt+V)" };
        clipItem.Click += (s, e) => ToggleClipboard();

        var launchpadItem = new MenuItem { Header = "Launchpad (Win+Alt+L)" };
        launchpadItem.Click += (s, e) => ToggleLaunchpad();

        var settingsItem = new MenuItem { Header = "Taskpa Studio / Settings" };
        settingsItem.Click += (s, e) => ToggleSettings();

        var restoreItem = new MenuItem { Header = "Restore Windows Taskbar" };
        restoreItem.Click += (s, e) => TaskbarManager.RestoreNativeTaskbar();

        var trimItem = new MenuItem { Header = "Trim Memory Now" };
        trimItem.Click += (s, e) => MemoryOptimizer.TrimWorkingSet(force: true);

        var exitItem = new MenuItem { Header = "Exit Taskpa" };
        exitItem.Click += (s, e) => ExitApp();

        menu.Items.Add(header);
        menu.Items.Add(new Separator());
        menu.Items.Add(islandItem);
        menu.Items.Add(dockItem);
        menu.Items.Add(clipItem);
        menu.Items.Add(launchpadItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(settingsItem);
        menu.Items.Add(restoreItem);
        menu.Items.Add(trimItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(exitItem);

        menu.IsOpen = true;
    }

    private void ToggleLaunchpad()
    {
        _launchpadWindow ??= new LaunchpadWindow();
        _launchpadWindow.ToggleVisibility();
    }

    public static void SyncWindowsStartupRegistry(bool enable)
    {
        try
        {
            const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKey, true);
            if (key == null) return;
            if (enable)
            {
                string? exePath = Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue("Taskpa", $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue("Taskpa", false);
            }
        }
        catch { }
    }

    private void ToggleSettings()
    {
        if (_settings == null || _islandWindow == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_settingsWindow == null || !_settingsWindow.IsLoaded)
            {
                _settingsWindow = new SettingsWindow(_settings, _islandWindow);
            }

            if (_settingsWindow.Visibility == Visibility.Visible && _settingsWindow.IsActive)
            {
                _settingsWindow.Hide();
            }
            else
            {
                _settingsWindow.WindowState = WindowState.Normal;
                _settingsWindow.Show();
                _settingsWindow.Topmost = true;
                _settingsWindow.Activate();
                _settingsWindow.Focus();
                var hwnd = new WindowInteropHelper(_settingsWindow).Handle;
                if (hwnd != IntPtr.Zero) Win32.SetForegroundWindow(hwnd);
                _settingsWindow.Topmost = false;
            }
        });
    }

    private void SyncMultiMonitorWindows()
    {
        if (_settings == null || _monitorService == null || _mediaService == null ||
            _audioService == null || _privacyService == null || _windowTracker == null ||
            _agyService == null || _weatherService == null) return;

        Dispatcher.BeginInvoke(() =>
        {
            bool allDisplays = _settings.TargetMonitorIndex < 0;
            var monitors = MonitorHelper.GetMonitors();
            int desiredExtras = allDisplays ? Math.Max(0, monitors.Count - 1) : 0;

            if (_extraDocks.Count != desiredExtras || _extraIslands.Count != desiredExtras)
            {
                foreach (var d in _extraDocks) { try { d.Close(); } catch { } }
                foreach (var isl in _extraIslands) { try { isl.Close(); } catch { } }
                _extraDocks.Clear();
                _extraIslands.Clear();

                for (int i = 1; i < (allDisplays ? monitors.Count : 1); i++)
                {
                    var extraIsland = new DynamicIslandWindow(
                        _monitorService,
                        _mediaService,
                        _audioService,
                        _privacyService,
                        _windowTracker,
                        _agyService,
                        _settings,
                        openSettingsAction: ToggleSettings,
                        fixedMonitorIndex: i);

                    var extraDock = new SmartDockWindow(
                        toggleIslandAction: ToggleIsland,
                        toggleClipboardAction: ToggleClipboard,
                        toggleSettingsAction: ToggleSettings,
                        toggleLaunchpadAction: ToggleLaunchpad,
                        settings: _settings,
                        weatherService: _weatherService,
                        windowTracker: _windowTracker,
                        audioService: _audioService,
                        monitorService: _monitorService,
                        mediaService: _mediaService,
                        fixedMonitorIndex: i);

                    _extraIslands.Add(extraIsland);
                    _extraDocks.Add(extraDock);

                    extraDock.Show();
                    if (_settings.IslandEnabled) extraIsland.Show();
                }
            }
        });
    }

    private void ToggleDock()
    {
        if (_dockWindow == null) return;
        var next = _dockWindow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        _dockWindow.Visibility = next;
        foreach (var d in _extraDocks) d.Visibility = next;
    }

    private void ToggleIsland()
    {
        if (_islandWindow == null) return;
        if (_islandWindow.Visibility == Visibility.Visible)
        {
            _islandWindow.SwitchState(DynamicIslandWindow.IslandState.Media);
            foreach (var isl in _extraIslands) isl.SwitchState(DynamicIslandWindow.IslandState.Media);
        }
        else
        {
            _islandWindow.Visibility = Visibility.Visible;
            _islandWindow.SwitchState(DynamicIslandWindow.IslandState.Media);
            foreach (var isl in _extraIslands)
            {
                isl.Visibility = Visibility.Visible;
                isl.SwitchState(DynamicIslandWindow.IslandState.Media);
            }
        }
    }

    private void ToggleClipboard()
    {
        if (_clipboardService == null) return;
        _clipboardWindow ??= new ClipboardWindow(_clipboardService);
        _clipboardWindow.ToggleVisibility();
    }

    private void ExitApp()
    {
        TaskbarManager.RestoreNativeTaskbar();
        _memoryTimer?.Stop();

        if (_dockWindow != null)
        {
            var helper = new WindowInteropHelper(_dockWindow);
            Win32.UnregisterHotKey(helper.Handle, HOTKEY_DOCK_ID);
            Win32.UnregisterHotKey(helper.Handle, HOTKEY_ISLAND_ID);
            Win32.UnregisterHotKey(helper.Handle, HOTKEY_CLIPBOARD_ID);
            Win32.UnregisterHotKey(helper.Handle, HOTKEY_LAUNCHPAD_ID);
            Win32.UnregisterHotKey(helper.Handle, HOTKEY_WIN_TASKBAR_ID);
        }

        if (_isTrayAdded)
        {
            Win32.Shell_NotifyIcon(Win32.NIM_DELETE, ref _trayIconData);
        }

        foreach (var d in _extraDocks) { try { d.Close(); } catch { } }
        foreach (var isl in _extraIslands) { try { isl.Close(); } catch { } }
        _extraDocks.Clear();
        _extraIslands.Clear();

        _windowTracker?.Dispose();
        _audioService?.Dispose();
        _privacyService?.Dispose();
        _agyService?.Dispose();
        _monitorService?.Dispose();
        _mediaService?.Dispose();
        _clipboardService?.Dispose();
        _weatherService?.Dispose();

        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        TaskbarManager.RestoreNativeTaskbar();
        base.OnExit(e);
    }
}
