using System;
using System.Net.NetworkInformation;
using System.Threading;
using System.Windows.Threading;
using Taskpa.Native;

namespace Taskpa.Services;

public class SystemMetrics
{
    public double CpuPercent { get; set; }
    public double RamPercent { get; set; }
    public double RamUsedGb { get; set; }
    public double RamTotalGb { get; set; }
    public int BatteryPercent { get; set; } = 100;
    public bool IsCharging { get; set; } = true;
    public bool HasBattery { get; set; } = true;
    public bool IsNetworkConnected { get; set; } = true;
    public double NetUploadKbps { get; set; }
    public double NetDownloadKbps { get; set; }
}

public class SystemMonitorService : IDisposable
{
    private readonly DispatcherTimer _timer;
    private ulong _prevIdleTime;
    private ulong _prevKernelTime;
    private ulong _prevUserTime;

    private long _prevBytesReceived;
    private long _prevBytesSent;
    private DateTime _prevNetTime = DateTime.UtcNow;

    public SystemMetrics CurrentMetrics { get; private set; } = new();
    public event Action<SystemMetrics>? MetricsUpdated;

    public SystemMonitorService()
    {
        InitializeCpuCounters();
        InitializeNetworkCounters();

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _timer.Tick += (s, e) => UpdateMetrics();
    }

    public void SetHighFrequency(bool highFreq)
    {
        var desired = highFreq ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(3);
        if (_timer.Interval != desired)
        {
            _timer.Interval = desired;
        }
    }

    public void Start()
    {
        UpdateMetrics();
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
    }

    private void InitializeCpuCounters()
    {
        if (Win32.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            _prevIdleTime = ToUInt64(idle);
            _prevKernelTime = ToUInt64(kernel);
            _prevUserTime = ToUInt64(user);
        }
    }

    private void InitializeNetworkCounters()
    {
        try
        {
            long rx = 0, tx = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus == OperationalStatus.Up &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                {
                    var stats = ni.GetIPv4Statistics();
                    rx += stats.BytesReceived;
                    tx += stats.BytesSent;
                }
            }
            _prevBytesReceived = rx;
            _prevBytesSent = tx;
            _prevNetTime = DateTime.UtcNow;
        }
        catch { }
    }

    private void UpdateMetrics()
    {
        var metrics = new SystemMetrics();

        if (Win32.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            ulong currentIdle = ToUInt64(idle);
            ulong currentKernel = ToUInt64(kernel);
            ulong currentUser = ToUInt64(user);

            ulong diffIdle = currentIdle - _prevIdleTime;
            ulong diffKernel = currentKernel - _prevKernelTime;
            ulong diffUser = currentUser - _prevUserTime;
            ulong diffTotal = diffKernel + diffUser;

            if (diffTotal > 0 && diffTotal >= diffIdle)
            {
                double cpu = (1.0 - ((double)diffIdle / diffTotal)) * 100.0;
                metrics.CpuPercent = Math.Clamp(Math.Round(cpu, 1), 0.0, 100.0);
            }

            _prevIdleTime = currentIdle;
            _prevKernelTime = currentKernel;
            _prevUserTime = currentUser;
        }

        var memStatus = new Win32.MEMORYSTATUSEX();
        if (Win32.GlobalMemoryStatusEx(ref memStatus))
        {
            metrics.RamPercent = memStatus.dwMemoryLoad;
            double totalGb = memStatus.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
            double availGb = memStatus.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
            metrics.RamTotalGb = Math.Round(totalGb, 1);
            metrics.RamUsedGb = Math.Round(totalGb - availGb, 1);
        }

        if (Win32.GetSystemPowerStatus(out var power))
        {
            bool hasBat = (power.BatteryFlag & 128) == 0 && power.BatteryFlag != 255;
            metrics.HasBattery = hasBat;
            if (hasBat && power.BatteryLifePercent <= 100)
            {
                metrics.BatteryPercent = power.BatteryLifePercent;
            }
            else if (hasBat)
            {
                metrics.BatteryPercent = CurrentMetrics.BatteryPercent;
            }
            else
            {
                metrics.BatteryPercent = 0;
            }
            metrics.IsCharging = power.ACLineStatus == 1;
        }

        try
        {
            long rx = 0, tx = 0;
            bool hasUpNic = false;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus == OperationalStatus.Up &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                {
                    hasUpNic = true;
                    var stats = ni.GetIPv4Statistics();
                    rx += stats.BytesReceived;
                    tx += stats.BytesSent;
                }
            }
            metrics.IsNetworkConnected = hasUpNic;

            var now = DateTime.UtcNow;
            double seconds = (now - _prevNetTime).TotalSeconds;
            if (seconds > 0.5)
            {
                double downSpeed = ((rx - _prevBytesReceived) * 8.0 / 1024.0) / seconds;
                double upSpeed = ((tx - _prevBytesSent) * 8.0 / 1024.0) / seconds;
                metrics.NetDownloadKbps = Math.Max(0, Math.Round(downSpeed, 1));
                metrics.NetUploadKbps = Math.Max(0, Math.Round(upSpeed, 1));

                _prevBytesReceived = rx;
                _prevBytesSent = tx;
                _prevNetTime = now;
            }
        }
        catch { }

        CurrentMetrics = metrics;
        MetricsUpdated?.Invoke(metrics);
    }

    private static ulong ToUInt64(Win32.FILETIME ft)
    {
        return ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
    }

    public void Dispose()
    {
        _timer.Stop();
    }
}
