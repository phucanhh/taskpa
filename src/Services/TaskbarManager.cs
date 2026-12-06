using System;
using System.Runtime.InteropServices;
using Taskpa.Native;

namespace Taskpa.Services;

public static class TaskbarManager
{
    private static bool _isTaskbarHidden = false;
    private static IntPtr _appBarHwnd = IntPtr.Zero;
    private static bool _appBarRegistered = false;
    private static Win32.RECT _savedPrimaryWorkArea;
    private static bool _hasSavedWorkArea = false;
    private static uint _savedTaskbarState = 0;
    private static bool _hasSavedTaskbarState = false;

    public static bool IsTaskbarHidden => _isTaskbarHidden;

    public static void SetNativeTaskbarVisibility(bool visible)
    {
        try
        {
            IntPtr primaryTray = Win32.FindWindow("Shell_TrayWnd", null);

            if (!visible)
            {

                if (primaryTray != IntPtr.Zero && !_hasSavedTaskbarState)
                {
                    var getAbd = new Win32.APPBARDATA
                    {
                        cbSize = (uint)Marshal.SizeOf<Win32.APPBARDATA>(),
                        hWnd = primaryTray
                    };
                    _savedTaskbarState = Win32.SHAppBarMessage(Win32.ABM_GETSTATE, ref getAbd);
                    _hasSavedTaskbarState = true;
                }

                if (primaryTray != IntPtr.Zero)
                {
                    var setAbd = new Win32.APPBARDATA
                    {
                        cbSize = (uint)Marshal.SizeOf<Win32.APPBARDATA>(),
                        hWnd = primaryTray,
                        lParam = (IntPtr)Win32.ABS_AUTOHIDE
                    };
                    Win32.SHAppBarMessage(Win32.ABM_SETSTATE, ref setAbd);
                }
            }
            else if (primaryTray != IntPtr.Zero && _hasSavedTaskbarState)
            {

                var restoreAbd = new Win32.APPBARDATA
                {
                    cbSize = (uint)Marshal.SizeOf<Win32.APPBARDATA>(),
                    hWnd = primaryTray,
                    lParam = (IntPtr)(int)_savedTaskbarState
                };
                Win32.SHAppBarMessage(Win32.ABM_SETSTATE, ref restoreAbd);
                _hasSavedTaskbarState = false;
            }

            int cmd = visible ? Win32.SW_SHOW : Win32.SW_HIDE;
            if (primaryTray != IntPtr.Zero)
            {
                Win32.ShowWindow(primaryTray, cmd);
            }

            IntPtr secondaryTray = Win32.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_SecondaryTrayWnd", null);
            int guard = 0;
            while (secondaryTray != IntPtr.Zero && guard++ < 16)
            {
                Win32.ShowWindow(secondaryTray, cmd);
                secondaryTray = Win32.FindWindowEx(IntPtr.Zero, secondaryTray, "Shell_SecondaryTrayWnd", null);
            }

            _isTaskbarHidden = !visible;

            UpdateDesktopWorkAreaForTaskbar(visible);
        }
        catch { }
    }

    private static void UpdateDesktopWorkAreaForTaskbar(bool taskbarVisible)
    {
        try
        {
            if (!taskbarVisible)
            {
                if (!_hasSavedWorkArea)
                {
                    var cur = new Win32.RECT();
                    if (Win32.SystemParametersInfo(Win32.SPI_GETWORKAREA, 0, ref cur, 0) && cur.Width > 0 && cur.Height > 0)
                    {
                        _savedPrimaryWorkArea = cur;
                        _hasSavedWorkArea = true;
                    }
                }

                IntPtr primaryTray = Win32.FindWindow("Shell_TrayWnd", null);
                IntPtr hMon = Win32.MonitorFromWindow(primaryTray != IntPtr.Zero ? primaryTray : Win32.GetShellWindow(), Win32.MONITOR_DEFAULTTONEAREST);
                var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
                if (Win32.GetMonitorInfo(hMon, ref mi) && mi.rcMonitor.Width > 0)
                {
                    var fullRect = mi.rcMonitor;
                    Win32.SystemParametersInfo(Win32.SPI_SETWORKAREA, 0, ref fullRect, Win32.SPIF_SENDCHANGE);
                }
            }
            else if (_hasSavedWorkArea)
            {
                var restoreRect = _savedPrimaryWorkArea;
                Win32.SystemParametersInfo(Win32.SPI_SETWORKAREA, 0, ref restoreRect, Win32.SPIF_SENDCHANGE);
                _hasSavedWorkArea = false;
            }
        }
        catch { }
    }

    public static void RestoreNativeTaskbar()
    {
        UnregisterAppBar();
        if (_isTaskbarHidden)
        {
            SetNativeTaskbarVisibility(true);
        }
    }

    public static void UpdateAppBarReservation(IntPtr hwnd, bool reserve, bool isTop, int heightPx, Win32.RECT monitorRect)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            if (!reserve)
            {
                UnregisterAppBar();
                return;
            }

            if (!_appBarRegistered || _appBarHwnd != hwnd)
            {
                UnregisterAppBar();
                var abdNew = new Win32.APPBARDATA
                {
                    cbSize = (uint)Marshal.SizeOf<Win32.APPBARDATA>(),
                    hWnd = hwnd,
                    uCallbackMessage = Win32.WM_USER + 42
                };
                Win32.SHAppBarMessage(Win32.ABM_NEW, ref abdNew);
                _appBarHwnd = hwnd;
                _appBarRegistered = true;
            }

            var abd = new Win32.APPBARDATA
            {
                cbSize = (uint)Marshal.SizeOf<Win32.APPBARDATA>(),
                hWnd = hwnd,
                uEdge = isTop ? Win32.ABE_TOP : Win32.ABE_BOTTOM,
                rc = new Win32.RECT
                {
                    Left = monitorRect.Left,
                    Right = monitorRect.Right,
                    Top = isTop ? monitorRect.Top : monitorRect.Bottom - heightPx,
                    Bottom = isTop ? monitorRect.Top + heightPx : monitorRect.Bottom
                }
            };

            Win32.SHAppBarMessage(Win32.ABM_QUERYPOS, ref abd);
            if (isTop)
            {
                abd.rc.Bottom = abd.rc.Top + heightPx;
            }
            else
            {
                abd.rc.Top = abd.rc.Bottom - heightPx;
            }
            Win32.SHAppBarMessage(Win32.ABM_SETPOS, ref abd);
        }
        catch { }
    }

    public static void UnregisterAppBar()
    {
        if (!_appBarRegistered || _appBarHwnd == IntPtr.Zero) return;
        try
        {
            var abd = new Win32.APPBARDATA
            {
                cbSize = (uint)Marshal.SizeOf<Win32.APPBARDATA>(),
                hWnd = _appBarHwnd
            };
            Win32.SHAppBarMessage(Win32.ABM_REMOVE, ref abd);
        }
        catch { }
        finally
        {
            _appBarRegistered = false;
            _appBarHwnd = IntPtr.Zero;
        }
    }

    public static bool IsForegroundWindowFullscreen(IntPtr? ownProcessWindow = null)
    {
        try
        {
            IntPtr foreground = Win32.GetForegroundWindow();
            if (foreground == IntPtr.Zero || foreground == Win32.GetShellWindow())
            {
                return false;
            }

            if (ownProcessWindow.HasValue && foreground == ownProcessWindow.Value)
            {
                return false;
            }

            Win32.GetWindowThreadProcessId(foreground, out uint pid);
            if (pid == (uint)Environment.ProcessId)
            {
                return false;
            }

            if (Win32.IsWindowCloaked(foreground) || Win32.IsIconic(foreground))
            {
                return false;
            }

            const int WS_CAPTION = 0x00C00000;
            const int WS_THICKFRAME = 0x00040000;
            int style = Win32.GetWindowLong(foreground, Win32.GWL_STYLE);
            bool hasNormalChrome = (style & WS_CAPTION) == WS_CAPTION || (style & WS_THICKFRAME) != 0;
            if (Win32.IsZoomed(foreground) && hasNormalChrome)
            {
                return false;
            }

            var sb = new System.Text.StringBuilder(64);
            int len = Win32.GetWindowText(foreground, sb, sb.Capacity);
            if (len > 0)
            {
                string title = sb.ToString();
                if (title == "Program Manager" || title == "Windows Input Experience")
                    return false;
            }

            if (Win32.DwmGetWindowAttribute(foreground, Win32.DwmWindowAttribute.DWMWA_EXTENDED_FRAME_BOUNDS,
                out Win32.RECT winRect, Marshal.SizeOf<Win32.RECT>()) != 0)
            {
                if (!Win32.GetWindowRect(foreground, out winRect))
                    return false;
            }

            IntPtr hMon = Win32.MonitorFromWindow(foreground, Win32.MONITOR_DEFAULTTONEAREST);
            var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
            if (!Win32.GetMonitorInfo(hMon, ref mi))
                return false;

            return IsRectCoveringMonitor(winRect, mi.rcMonitor);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsRectCoveringMonitor(Win32.RECT winRect, Win32.RECT monitorRect, int tolerancePx = 2)
    {
        if (monitorRect.Width <= 0 || monitorRect.Height <= 0) return false;
        return winRect.Left <= monitorRect.Left + tolerancePx &&
               winRect.Top <= monitorRect.Top + tolerancePx &&
               winRect.Right >= monitorRect.Right - tolerancePx &&
               winRect.Bottom >= monitorRect.Bottom - tolerancePx;
    }
}
