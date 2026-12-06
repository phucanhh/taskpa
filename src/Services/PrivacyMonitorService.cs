using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Taskpa.Services;

public sealed class PrivacyMonitorService : IDisposable
{
    private const string WebcamSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";
    private const string MicSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    private readonly CancellationTokenSource _cts = new();
    private Thread? _worker;
    private bool _disposed;

    public bool CameraActive { get; private set; }
    public bool MicActive { get; private set; }

    public event Action<bool, bool>? PrivacyStateChanged;

    public void Start()
    {
        RefreshOnce();
        _worker = new Thread(MonitorLoop)
        {
            IsBackground = true,
            Name = "Taskpa.PrivacyMonitor"
        };
        _worker.Start();
    }

    private void MonitorLoop()
    {
        var token = _cts.Token;
        IntPtr hCam = OpenNotifyKey(WebcamSubKey);
        IntPtr hMic = OpenNotifyKey(MicSubKey);

        IntPtr evCam = CreateEvent(IntPtr.Zero, false, false, null);
        IntPtr evMic = CreateEvent(IntPtr.Zero, false, false, null);
        IntPtr evStop = CreateEvent(IntPtr.Zero, true, false, null);

        using var reg = token.Register(() => SetEvent(evStop));

        try
        {
            while (!token.IsCancellationRequested)
            {
                if (hCam != IntPtr.Zero)
                    RegNotifyChangeKeyValue(hCam, true, REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET, evCam, true);
                if (hMic != IntPtr.Zero)
                    RegNotifyChangeKeyValue(hMic, true, REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET, evMic, true);

                var handles = new[] { evStop, evCam, evMic };
                uint res = WaitForMultipleObjects((uint)handles.Length, handles, false, INFINITE);
                if (res == 0 || token.IsCancellationRequested) break;

                RefreshOnce();
            }
        }
        catch { }
        finally
        {
            if (hCam != IntPtr.Zero) RegCloseKey(hCam);
            if (hMic != IntPtr.Zero) RegCloseKey(hMic);
            if (evCam != IntPtr.Zero) CloseHandle(evCam);
            if (evMic != IntPtr.Zero) CloseHandle(evMic);
            if (evStop != IntPtr.Zero) CloseHandle(evStop);
        }
    }

    private void RefreshOnce()
    {
        bool cam = IsCapabilityActive(WebcamSubKey);
        bool mic = IsCapabilityActive(MicSubKey);
        if (cam != CameraActive || mic != MicActive)
        {
            CameraActive = cam;
            MicActive = mic;
            PrivacyStateChanged?.Invoke(cam, mic);
        }
    }

    private static bool IsCapabilityActive(string subKeyPath)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(subKeyPath, false);
            if (root == null) return false;

            if (HasActiveChild(root)) return true;

            using var nonPackaged = root.OpenSubKey("NonPackaged", false);
            if (nonPackaged != null && HasActiveChild(nonPackaged)) return true;
        }
        catch { }
        return false;
    }

    private static bool HasActiveChild(RegistryKey parent)
    {
        foreach (string name in parent.GetSubKeyNames())
        {
            if (name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                using var child = parent.OpenSubKey(name, false);
                if (child == null) continue;
                object? stopObj = child.GetValue("LastUsedTimeStop");
                object? startObj = child.GetValue("LastUsedTimeStart");
                if (stopObj is long stop && startObj is long start && start > 0 && stop == 0)
                {
                    return true;
                }
            }
            catch { }
        }
        return false;
    }

    private static IntPtr OpenNotifyKey(string subKey)
    {
        return RegOpenKeyEx(HKEY_CURRENT_USER, subKey, 0, KEY_NOTIFY, out IntPtr hKey) == 0 ? hKey : IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }

    private static readonly IntPtr HKEY_CURRENT_USER = new(unchecked((int)0x80000001));
    private const int KEY_NOTIFY = 0x0010;
    private const uint REG_NOTIFY_CHANGE_NAME = 0x00000001;
    private const uint REG_NOTIFY_CHANGE_LAST_SET = 0x00000004;
    private const uint INFINITE = 0xFFFFFFFF;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyEx(IntPtr hKey, string lpSubKey, int ulOptions, int samDesired, out IntPtr phkResult);

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(IntPtr hKey, [MarshalAs(UnmanagedType.Bool)] bool bWatchSubtree, uint dwNotifyFilter, IntPtr hEvent, [MarshalAs(UnmanagedType.Bool)] bool fAsynchronous);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(IntPtr hKey);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateEvent(IntPtr lpEventAttributes, [MarshalAs(UnmanagedType.Bool)] bool bManualReset, [MarshalAs(UnmanagedType.Bool)] bool bInitialState, string? lpName);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetEvent(IntPtr hEvent);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForMultipleObjects(uint nCount, IntPtr[] lpHandles, [MarshalAs(UnmanagedType.Bool)] bool bWaitAll, uint dwMilliseconds);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
