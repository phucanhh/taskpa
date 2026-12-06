using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Taskpa.Native;

public static class MemoryOptimizer
{
    private static DateTime _lastTrim = DateTime.MinValue;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("psapi.dll")]
    private static extern int EmptyWorkingSet(IntPtr hwProc);

    public static void TrimWorkingSet(bool force = false)
    {
        try
        {
            if (!force && (DateTime.UtcNow - _lastTrim).TotalSeconds < 90)
            {
                return;
            }

            _lastTrim = DateTime.UtcNow;

            if (force)
            {
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
                EmptyWorkingSet(GetCurrentProcess());
            }
            else
            {

                GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false);
            }
        }
        catch
        {

        }
    }

    public static double GetWorkingSetMb()
    {
        try
        {
            using var currentProcess = Process.GetCurrentProcess();
            return currentProcess.WorkingSet64 / (1024.0 * 1024.0);
        }
        catch
        {
            return 0.0;
        }
    }
}
