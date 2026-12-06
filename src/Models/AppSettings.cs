using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using Taskpa.Native;

namespace Taskpa.Models;

public class PinnedAppItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string ThemeIconKey { get; set; } = "";
}

public class AppSettings
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Taskpa", "settings.json");

    public string ThemeName { get; set; } = "Glass";
    public double DockOpacity { get; set; } = 0.24;
    public double SpecularIntensity { get; set; } = 0.88;
    public double DockCornerRadius { get; set; } = 21;
    public double DockHeight { get; set; } = 68;
    public string DockPosition { get; set; } = "Bottom";
    public int TargetMonitorIndex { get; set; } = 0;
    public string TaskbarStyle { get; set; } = "FloatingDock";
    public bool ReserveWorkArea { get; set; } = false;
    public bool DockAutoHide { get; set; } = true;
    public bool LockDockIcons { get; set; } = false;
    public bool AutoHideOnFullscreen { get; set; } = true;
    public bool EnableGpuBackdrop { get; set; } = true;

    public double HoverMagnification { get; set; } = 1.30;
    public bool EnableWindowPreviews { get; set; } = true;
    public bool EnableCursorSheen { get; set; } = true;

    public bool ShowWeather { get; set; } = true;
    public bool ShowClock { get; set; } = false;
    public bool ShowBattery { get; set; } = false;
    public bool ShowVolume { get; set; } = true;
    public List<string> DockWidgets { get; set; } = CreateDefaultDockWidgets();

    public static List<string> CreateDefaultDockWidgets() => new()
    {
        "weather",
        "calendar"
    };

    public bool IslandEnabled { get; set; } = true;
    public string IslandStyle { get; set; } = "Notch";
    public double IslandOpacity { get; set; } = 0.72;
    public double IslandWidth { get; set; } = 156;
    public bool IslandAutoExpandMedia { get; set; } = true;
    public bool IslandAutoHide { get; set; } = false;
    public bool IslandAmbientGlow { get; set; } = true;
    public bool ShowPrivacyDots { get; set; } = true;
    public bool GhostMode { get; set; } = false;

    public bool RunAtStartup { get; set; } = true;
    public bool HideWindowsTaskbar { get; set; } = false;
    public bool OpenSettingsOnStartup { get; set; } = false;
    public uint HideTaskbarHotkeyModifiers { get; set; } = Win32.MOD_WIN | Win32.MOD_ALT;
    public uint HideTaskbarHotkeyVk { get; set; } = 0x48;
    public string HideTaskbarHotkeyDisplay { get; set; } = "Win + Alt + H";

    public static string FormatHotkey(uint modifiers, uint vk)
    {
        var parts = new List<string>();
        if ((modifiers & Win32.MOD_WIN) != 0) parts.Add("Win");
        if ((modifiers & Win32.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & Win32.MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & Win32.MOD_SHIFT) != 0) parts.Add("Shift");

        string keyName = System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)vk).ToString();
        if (keyName.Length == 2 && keyName[0] == 'D' && char.IsDigit(keyName[1]))
            keyName = keyName[1].ToString();
        parts.Add(keyName);
        return string.Join(" + ", parts);
    }

    public List<PinnedAppItem> PinnedApps { get; set; } = CreateDefaultPinnedApps();

    public event Action? SettingsChanged;

    public static List<PinnedAppItem> CreateDefaultPinnedApps() => new()
    {
        new PinnedAppItem { Id = "explorer", Name = "File Explorer", Target = "explorer.exe", ThemeIconKey = "explorer" },
        new PinnedAppItem { Id = "terminal", Name = "Terminal", Target = "wt.exe", ThemeIconKey = "terminal" },
        new PinnedAppItem { Id = "browser", Name = "Browser", Target = "https://google.com", ThemeIconKey = "browser" },
        new PinnedAppItem { Id = "notepad", Name = "Notepad", Target = "notepad.exe", ThemeIconKey = "notepad" },
        new PinnedAppItem { Id = "taskmgr", Name = "Task Manager", Target = "taskmgr.exe", ThemeIconKey = "taskmgr" },
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var info = new FileInfo(SettingsPath);
                if (info.Length <= 262_144)
                {
                    string json = File.ReadAllText(SettingsPath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json);
                    if (settings != null)
                    {
                        if (settings.PinnedApps == null || settings.PinnedApps.Count == 0)
                        {
                            settings.PinnedApps = CreateDefaultPinnedApps();
                        }
                        if (settings.DockWidgets == null)
                        {
                            settings.DockWidgets = CreateDefaultDockWidgets();
                        }
                        return settings;
                    }
                }
            }
        }
        catch { }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            string dir = Path.GetDirectoryName(SettingsPath)!;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch { }

        SettingsChanged?.Invoke();
    }

    public GlassVisualPalette BuildGlassPalette(Color? ambientAccent = null)
        => LiquidGlassBackdrop.BuildPalette(ThemeName, DockOpacity, SpecularIntensity, ambientAccent);

    public Brush GetDockBackgroundBrush() => BuildGlassPalette().BodyBrush;
    public Brush GetBorderBrush() => BuildGlassPalette().RimBrush;
    public Brush GetForegroundBrush() => BuildGlassPalette().ForegroundBrush;
}
