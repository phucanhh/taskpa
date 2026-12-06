using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;

namespace Taskpa.Native;

public sealed record DisplayMonitorInfo(
    int Index,
    string DisplayName,
    Win32.RECT MonitorPx,
    Win32.RECT WorkAreaPx,
    double DpiScaleX,
    double DpiScaleY,
    bool IsPrimary)
{
    public int WidthPx => Math.Max(1, MonitorPx.Right - MonitorPx.Left);
    public int HeightPx => Math.Max(1, MonitorPx.Bottom - MonitorPx.Top);
    public Rect MonitorDip => new(
        MonitorPx.Left / DpiScaleX,
        MonitorPx.Top / DpiScaleY,
        WidthPx / DpiScaleX,
        HeightPx / DpiScaleY);
    public Rect WorkAreaDip => new(
        WorkAreaPx.Left / DpiScaleX,
        WorkAreaPx.Top / DpiScaleY,
        Math.Max(1, WorkAreaPx.Right - WorkAreaPx.Left) / DpiScaleX,
        Math.Max(1, WorkAreaPx.Bottom - WorkAreaPx.Top) / DpiScaleY);
}

public static class MonitorHelper
{
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref Win32.RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private const uint MONITORINFOF_PRIMARY = 0x00000001;
    private const int MDT_EFFECTIVE_DPI = 0;

    public static List<DisplayMonitorInfo> GetMonitors()
    {
        var result = new List<DisplayMonitorInfo>();

        int idx = 0;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref Win32.RECT rc, IntPtr data) =>
        {
            var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
            if (Win32.GetMonitorInfo(hMon, ref mi))
            {
                bool isPrimary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0;
                int pxW = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int pxH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;

                double scaleX = 1.0, scaleY = 1.0;
                try
                {
                    if (GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out uint dx, out uint dy) == 0 && dx >= 96 && dy >= 96)
                    {
                        scaleX = dx / 96.0;
                        scaleY = dy / 96.0;
                    }
                }
                catch { }

                string label = isPrimary
                    ? $"Display {idx + 1} · {pxW}×{pxH} (Primary)"
                    : $"Display {idx + 1} · {pxW}×{pxH}";

                result.Add(new DisplayMonitorInfo(idx, label, mi.rcMonitor, mi.rcWork, scaleX, scaleY, isPrimary));
                idx++;
            }
            return true;
        }, IntPtr.Zero);

        if (result.Count == 0)
        {
            var rect = new Win32.RECT
            {
                Left = 0,
                Top = 0,
                Right = (int)SystemParameters.PrimaryScreenWidth,
                Bottom = (int)SystemParameters.PrimaryScreenHeight
            };
            result.Add(new DisplayMonitorInfo(0, $"Display 1 · {rect.Right}×{rect.Bottom} (Primary)", rect, rect, 1.0, 1.0, true));
        }

        return result;
    }

    public static DisplayMonitorInfo GetTargetMonitor(int targetIndex)
    {
        var monitors = GetMonitors();
        if (targetIndex >= 0 && targetIndex < monitors.Count)
            return monitors[targetIndex];
        return monitors.Find(m => m.IsPrimary) ?? monitors[0];
    }
}
