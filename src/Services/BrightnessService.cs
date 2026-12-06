using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Taskpa.Native;

namespace Taskpa.Services;

public static class BrightnessService
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS = 0x00230498;
    private const uint IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS = 0x0023049C;

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAY_BRIGHTNESS
    {
        public byte ucDisplayPolicy;
        public byte ucACBrightness;
        public byte ucDCBrightness;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref Win32.RECT lprcMonitor, IntPtr dwData);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFile(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice, uint dwIoControlCode,
        ref DISPLAY_BRIGHTNESS lpInBuffer, int nInBufferSize,
        ref DISPLAY_BRIGHTNESS lpOutBuffer, int nOutBufferSize,
        out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

    private static readonly IntPtr INVALID_HANDLE = new(-1);
    private static int _pendingBrightness = -1;
    private static int _workerRunning;

    public static int GetBrightness()
    {
        if (TryGetLcdBrightness(out int lcd))
            return lcd;

        if (TryGetDdcBrightness(out int ddc))
            return ddc;

        return 75;
    }

    public static void SetBrightnessCoalesced(int percent)
    {
        int clamped = Math.Clamp(percent, 5, 100);
        Volatile.Write(ref _pendingBrightness, clamped);

        if (Interlocked.CompareExchange(ref _workerRunning, 1, 0) == 0)
        {
            Task.Run(ProcessBrightnessQueueAsync);
        }
    }

    private static async Task ProcessBrightnessQueueAsync()
    {
        try
        {
            while (true)
            {
                int target = Interlocked.Exchange(ref _pendingBrightness, -1);
                if (target < 0) break;

                ApplyBrightnessNative(target);
                await Task.Delay(25).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _workerRunning, 0);
            if (Volatile.Read(ref _pendingBrightness) >= 0 && Interlocked.CompareExchange(ref _workerRunning, 1, 0) == 0)
            {
                _ = Task.Run(ProcessBrightnessQueueAsync);
            }
        }
    }

    private static void ApplyBrightnessNative(int percent)
    {
        byte level = (byte)Math.Clamp(percent, 5, 100);
        TrySetLcdBrightness(level);
        TrySetDdcBrightness(level);
    }

    private static bool TryGetLcdBrightness(out int percent)
    {
        percent = -1;
        IntPtr hLcd = CreateFile(@"\\.\LCD", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (hLcd == IntPtr.Zero || hLcd == INVALID_HANDLE) return false;
        try
        {
            var dummy = new DISPLAY_BRIGHTNESS();
            var result = new DISPLAY_BRIGHTNESS();
            int sz = Marshal.SizeOf<DISPLAY_BRIGHTNESS>();
            if (DeviceIoControl(hLcd, IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS, ref dummy, 0, ref result, sz, out _, IntPtr.Zero))
            {
                int val = result.ucACBrightness > 0 ? result.ucACBrightness : result.ucDCBrightness;
                percent = Math.Clamp(val, 0, 100);
                return true;
            }
        }
        catch { }
        finally { CloseHandle(hLcd); }
        return false;
    }

    private static bool TrySetLcdBrightness(byte level)
    {
        IntPtr hLcd = CreateFile(@"\\.\LCD", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (hLcd == IntPtr.Zero || hLcd == INVALID_HANDLE) return false;
        try
        {
            var input = new DISPLAY_BRIGHTNESS
            {
                ucDisplayPolicy = 3,
                ucACBrightness = level,
                ucDCBrightness = level
            };
            var dummy = new DISPLAY_BRIGHTNESS();
            int sz = Marshal.SizeOf<DISPLAY_BRIGHTNESS>();
            return DeviceIoControl(hLcd, IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS, ref input, sz, ref dummy, 0, out _, IntPtr.Zero);
        }
        catch { return false; }
        finally { CloseHandle(hLcd); }
    }

    private static bool TryGetDdcBrightness(out int percent)
    {
        percent = -1;
        int found = -1;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref Win32.RECT rc, IntPtr data) =>
        {
            if (found >= 0) return false;
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) && count > 0)
            {
                var arr = new PHYSICAL_MONITOR[count];
                if (GetPhysicalMonitorsFromHMONITOR(hMon, count, arr))
                {
                    try
                    {
                        for (int i = 0; i < count; i++)
                        {
                            if (GetMonitorBrightness(arr[i].hPhysicalMonitor, out uint min, out uint cur, out uint max) && max > min)
                            {
                                found = Math.Clamp((int)Math.Round((cur - min) * 100.0 / (max - min)), 0, 100);
                                break;
                            }
                        }
                    }
                    finally { DestroyPhysicalMonitors(count, arr); }
                }
            }
            return found < 0;
        }, IntPtr.Zero);

        if (found >= 0)
        {
            percent = found;
            return true;
        }
        return false;
    }

    private static void TrySetDdcBrightness(int percent)
    {
        var handles = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref Win32.RECT rc, IntPtr data) =>
        {
            handles.Add(hMon);
            return true;
        }, IntPtr.Zero);

        foreach (var hMon in handles)
        {
            try
            {
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0) continue;
                var arr = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, arr)) continue;
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (GetMonitorBrightness(arr[i].hPhysicalMonitor, out uint min, out _, out uint max) && max > min)
                        {
                            uint target = (uint)Math.Round(min + (max - min) * (percent / 100.0));
                            SetMonitorBrightness(arr[i].hPhysicalMonitor, target);
                        }
                    }
                }
                finally { DestroyPhysicalMonitors(count, arr); }
            }
            catch { }
        }
    }
}
