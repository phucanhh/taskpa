using System.Collections.Generic;

namespace Taskpa.Models;

public sealed record DockWidgetDefinition(
    string Id,
    string Title,
    string Category,
    string Description,
    string PreviewValue,
    string PreviewSubtext,
    string AccentHex);

public static class DockWidgetCatalog
{
    public static readonly IReadOnlyList<string> Categories = new[]
    {
        "All Widgets",
        "Clock & Date",
        "Productivity",
        "System",
        "Media & Weather"
    };

    public static readonly IReadOnlyList<DockWidgetDefinition> All = new[]
    {
        new DockWidgetDefinition(
            "weather", "Live Weather", "Media & Weather",
            "Real-time sky gradient tile with live temperature",
            "⛅ 28°", "Live Weather", "#38BDF8"),

        new DockWidgetDefinition(
            "calendar", "Today Date", "Clock & Date",
            "Clean weekday and date pill (click to open Calendar)",
            "SUN  Dec 6", "Today", "#F87171"),

        new DockWidgetDefinition(
            "clock", "Digital Clock", "Clock & Date",
            "Crisp live HH:mm digital time pill",
            "19:42", "Local Time", "#A78BFA"),

        new DockWidgetDefinition(
            "day_progress", "Day Progress", "Clock & Date",
            "Lumabar dot-matrix bar showing % of today elapsed",
            "●●●●●●○○  72%", "Day Progress", "#34D399"),

        new DockWidgetDefinition(
            "pomodoro", "Pomodoro Focus", "Productivity",
            "25-minute focus timer with 1-click start, pause & reset",
            "25:00  ▶", "Focus 1/4", "#FB7185"),

        new DockWidgetDefinition(
            "stopwatch", "Stopwatch", "Productivity",
            "Live elapsed stopwatch directly on the taskbar",
            "0:00  ▶", "Stopwatch", "#FBBF24"),

        new DockWidgetDefinition(
            "system_stats", "CPU & RAM", "System",
            "Compact live processor and memory telemetry bars",
            "CPU 18% · RAM 62%", "System Stats", "#60A5FA"),

        new DockWidgetDefinition(
            "storage", "Disk Storage", "System",
            "System drive free space & usage progress bar (C:)",
            "C: 21 GB free", "Storage", "#FB923C"),

        new DockWidgetDefinition(
            "quick_toggles", "Quick Toggles", "System",
            "Wi-Fi, Bluetooth devices, Sound output & macOS Control Center",
            "Wi-Fi · BT · Sound · CC", "Control Center", "#38BDF8"),

        new DockWidgetDefinition(
            "now_playing", "Now Playing", "Media & Weather",
            "Live album art, track title & Play/Pause controls",
            "♪ Now Playing  ⏯", "Media Bar", "#6EE7B7")
    };
}
