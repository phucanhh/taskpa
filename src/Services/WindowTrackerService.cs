using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Threading;
using Taskpa.Native;

namespace Taskpa.Services;

public sealed class RunningWindowInfo
{
    public IntPtr Hwnd { get; init; }
    public string Title { get; set; } = "";
    public string ProcessPath { get; init; } = "";
    public bool IsMinimized { get; set; }
    public bool IsFocused { get; set; }
}

public sealed class RunningAppGroup
{
    public string GroupKey { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string ProcessPath { get; init; } = "";
    public IntPtr PrimaryHwnd { get; set; }
    public List<RunningWindowInfo> Windows { get; } = new();
    public bool IsActive { get; set; }
    public bool AllMinimized { get; set; }
}

public sealed class WindowTrackerService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _debounceTimer;
    private readonly List<IntPtr> _hooks = new();
    private Win32.WinEventDelegate? _hookDelegate;

    private List<RunningAppGroup> _groups = new();
    private HashSet<IntPtr> _knownHwnds = new();
    private bool _isFullscreen;
    private bool _disposed;

    public IReadOnlyList<RunningAppGroup> Groups => _groups;
    public bool IsFullscreen => _isFullscreen;

    public event Action<IReadOnlyList<RunningAppGroup>>? GroupsChanged;
    public event Action<bool>? FullscreenStateChanged;

    public WindowTrackerService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _debounceTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(80)
        };
        _debounceTimer.Tick += (s, e) =>
        {
            _debounceTimer.Stop();
            RefreshNow();
        };
    }

    public void Start()
    {
        _hookDelegate = OnWinEvent;
        uint flags = Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS;

        AddHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, flags);
        AddHook(Win32.EVENT_SYSTEM_MINIMIZESTART, Win32.EVENT_SYSTEM_MINIMIZEEND, flags);
        AddHook(Win32.EVENT_OBJECT_CREATE, Win32.EVENT_OBJECT_HIDE, flags);
        AddHook(Win32.EVENT_OBJECT_NAMECHANGE, Win32.EVENT_OBJECT_NAMECHANGE, flags);
        AddHook(Win32.EVENT_OBJECT_CLOAKED, Win32.EVENT_OBJECT_UNCLOAKED, flags);

        RefreshNow();
    }

    private void AddHook(uint min, uint max, uint flags)
    {
        if (_hookDelegate == null) return;
        IntPtr h = Win32.SetWinEventHook(min, max, IntPtr.Zero, _hookDelegate, 0, 0, flags);
        if (h != IntPtr.Zero) _hooks.Add(h);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (_disposed) return;

        if (eventType == Win32.EVENT_SYSTEM_FOREGROUND)
        {
            CheckFullscreen();
            ScheduleRefresh();
            return;
        }

        if (idObject != Win32.OBJID_WINDOW || hwnd == IntPtr.Zero)
            return;

        if (eventType == Win32.EVENT_OBJECT_DESTROY)
        {
            IconExtractorService.EvictWindow(hwnd);
        }

        ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        if (!_debounceTimer.IsEnabled)
        {
            _debounceTimer.Start();
        }
    }

    public void CheckFullscreen()
    {
        bool fs = TaskbarManager.IsForegroundWindowFullscreen();
        if (fs != _isFullscreen)
        {
            _isFullscreen = fs;
            FullscreenStateChanged?.Invoke(fs);
        }
    }

    public void RefreshNow()
    {
        if (_disposed) return;

        var rawWindows = EnumerateUserWindows();
        var nextHwnds = new HashSet<IntPtr>(rawWindows.Select(w => w.Hwnd));

        foreach (var oldHwnd in _knownHwnds)
        {
            if (!nextHwnds.Contains(oldHwnd))
            {
                IconExtractorService.EvictWindow(oldHwnd);
            }
        }
        _knownHwnds = nextHwnds;

        var nextGroups = GroupWindows(rawWindows);
        if (!AreGroupsEquivalent(_groups, nextGroups))
        {
            _groups = nextGroups;
            GroupsChanged?.Invoke(_groups);
        }

        CheckFullscreen();
    }

    public static List<RunningAppGroup> GroupWindows(IReadOnlyList<RunningWindowInfo> windows)
    {
        var map = new Dictionary<string, RunningAppGroup>(StringComparer.OrdinalIgnoreCase);
        var order = new List<RunningAppGroup>();

        foreach (var w in windows)
        {
            string key = !string.IsNullOrWhiteSpace(w.ProcessPath)
                ? w.ProcessPath.ToLowerInvariant()
                : $"hwnd:{w.Hwnd}";

            if (!map.TryGetValue(key, out var group))
            {
                string displayName = !string.IsNullOrWhiteSpace(w.ProcessPath)
                    ? Path.GetFileNameWithoutExtension(w.ProcessPath)
                    : w.Title;

                group = new RunningAppGroup
                {
                    GroupKey = key,
                    DisplayName = displayName,
                    ProcessPath = w.ProcessPath,
                    PrimaryHwnd = w.Hwnd
                };
                map[key] = group;
                order.Add(group);
            }

            group.Windows.Add(w);
            if (w.IsFocused)
            {
                group.IsActive = true;
                group.PrimaryHwnd = w.Hwnd;
            }
        }

        foreach (var g in order)
        {
            g.AllMinimized = g.Windows.All(x => x.IsMinimized);
        }

        return order;
    }

    private static bool AreGroupsEquivalent(List<RunningAppGroup> a, List<RunningAppGroup> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var ga = a[i];
            var gb = b[i];
            if (!string.Equals(ga.GroupKey, gb.GroupKey, StringComparison.OrdinalIgnoreCase)
                || ga.IsActive != gb.IsActive
                || ga.AllMinimized != gb.AllMinimized
                || ga.PrimaryHwnd != gb.PrimaryHwnd
                || ga.Windows.Count != gb.Windows.Count)
                return false;

            for (int j = 0; j < ga.Windows.Count; j++)
            {
                if (ga.Windows[j].Hwnd != gb.Windows[j].Hwnd
                    || ga.Windows[j].IsFocused != gb.Windows[j].IsFocused
                    || ga.Windows[j].IsMinimized != gb.Windows[j].IsMinimized
                    || ga.Windows[j].Title != gb.Windows[j].Title)
                    return false;
            }
        }
        return true;
    }

    private static List<RunningWindowInfo> EnumerateUserWindows()
    {
        var list = new List<RunningWindowInfo>();
        IntPtr shell = Win32.GetShellWindow();
        IntPtr fg = Win32.GetForegroundWindow();
        uint ownPid = (uint)Environment.ProcessId;

        Win32.EnumWindows((hWnd, lParam) =>
        {
            if (hWnd == shell || !Win32.IsWindowVisible(hWnd)) return true;

            Win32.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == ownPid) return true;

            int exStyle = Win32.GetWindowLong(hWnd, Win32.GWL_EXSTYLE);
            if ((exStyle & Win32.WS_EX_TOOLWINDOW) != 0) return true;

            const int WS_EX_APPWINDOW = 0x00040000;
            if ((exStyle & WS_EX_APPWINDOW) == 0 && Win32.GetWindow(hWnd, Win32.GW_OWNER) != IntPtr.Zero)
                return true;

            if (Win32.IsWindowCloaked(hWnd)) return true;

            int length = Win32.GetWindowTextLength(hWnd);
            if (length <= 0) return true;

            var sb = new StringBuilder(length + 1);
            Win32.GetWindowText(hWnd, sb, sb.Capacity);
            string title = sb.ToString();

            if (string.IsNullOrWhiteSpace(title)
                || title == "Program Manager"
                || title == "Windows Input Experience"
                || title == "Microsoft Text Input Application")
                return true;

            string path = Win32.GetProcessPath(hWnd) ?? "";
            list.Add(new RunningWindowInfo
            {
                Hwnd = hWnd,
                Title = title,
                ProcessPath = path,
                IsMinimized = Win32.IsIconic(hWnd),
                IsFocused = hWnd == fg
            });

            return true;
        }, IntPtr.Zero);

        return list;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounceTimer.Stop();
        foreach (var h in _hooks)
        {
            Win32.UnhookWinEvent(h);
        }
        _hooks.Clear();
    }
}
