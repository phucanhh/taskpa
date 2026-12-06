using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Taskpa.Services;

public static class IconExtractorService
{
    private static readonly ConcurrentDictionary<string, ImageSource> _cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<IntPtr, ImageSource> _windowCache = new();

    private const int WM_GETICON = 0x007F;
    private const int ICON_BIG = 1;
    private const int ICON_SMALL = 0;
    private const int GCLP_HICON = -14;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint SHGFI_SYSICONINDEX = 0x00004000;
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const int SHIL_JUMBO = 0x4;
    private const int SHIL_EXTRALARGE = 0x2;
    private const int ILD_TRANSPARENT = 0x00000001;

    private static readonly Guid IID_IShellItemImageFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
    private static readonly Guid IID_IImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");

    public static void EvictWindow(IntPtr hWnd) => _windowCache.TryRemove(hWnd, out _);

    public static string ResolveExecutablePath(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return "";

        string t = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));

        if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveDefaultBrowserPath() ?? @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
        }

        if (File.Exists(t) || Directory.Exists(t)) return t;

        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string sys32 = Environment.SystemDirectory;

        string[] directCandidates =
        {
            Path.Combine(winDir, t),
            Path.Combine(sys32, t),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps", t)
        };
        foreach (var c in directCandidates)
        {
            if (File.Exists(c)) return c;
        }

        string? appPath = LookupRegistryAppPath(t);
        if (!string.IsNullOrEmpty(appPath) && File.Exists(appPath))
            return appPath;

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim(), t);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }

        return t;
    }

    private static string? LookupRegistryAppPath(string exeName)
    {
        string subKey = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}";
        try
        {
            using var k1 = Registry.CurrentUser.OpenSubKey(subKey, false);
            if (k1?.GetValue(null) is string s1 && !string.IsNullOrWhiteSpace(s1)) return s1.Trim('"');
            using var k2 = Registry.LocalMachine.OpenSubKey(subKey, false);
            if (k2?.GetValue(null) is string s2 && !string.IsNullOrWhiteSpace(s2)) return s2.Trim('"');
        }
        catch { }
        return null;
    }

    private static string? ResolveDefaultBrowserPath()
    {
        try
        {
            using var userChoice = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", false);
            string? progId = userChoice?.GetValue("ProgId") as string;
            if (!string.IsNullOrWhiteSpace(progId))
            {
                using var cmdKey = Registry.ClassesRoot.OpenSubKey($@"{progId}\shell\open\command", false);
                if (cmdKey?.GetValue(null) is string cmd)
                {
                    string exe = ExtractExeFromCommand(cmd);
                    if (File.Exists(exe)) return exe;
                }
            }
        }
        catch { }
        return null;
    }

    private static string ExtractExeFromCommand(string command)
    {
        string trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
        {
            int end = trimmed.IndexOf('"', 1);
            if (end > 1) return trimmed[1..end];
        }
        int space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }

    public static ImageSource? GetIconForFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;

        if (_cache.Count > 48) _cache.Clear();
        string resolved = ResolveExecutablePath(filePath);
        string key = "native_" + (string.IsNullOrWhiteSpace(resolved) ? filePath : resolved).ToLowerInvariant();
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        try
        {

            var shellBmp = GetShellItemIcon256(resolved);
            if (shellBmp != null)
            {
                _cache[key] = shellBmp;
                return shellBmp;
            }

            var jumboBmp = GetJumboShellIcon(resolved);
            if (jumboBmp != null)
            {
                _cache[key] = jumboBmp;
                return jumboBmp;
            }

            var shinfo = new SHFILEINFO();
            SHGetFileInfo(resolved, 0, ref shinfo, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON);
            if (shinfo.hIcon != IntPtr.Zero)
            {
                var src = CreateFrozenFromHIcon(shinfo.hIcon);
                DestroyIcon(shinfo.hIcon);
                if (src != null)
                {
                    _cache[key] = src;
                    return src;
                }
            }
        }
        catch { }

        return null;
    }

    public static ImageSource? GetRecycleBinNativeIcon(bool isEmpty)
    {
        string key = isEmpty ? "shell_recycle_empty" : "shell_recycle_full";
        if (_cache.TryGetValue(key, out var cached)) return cached;

        var bmp = GetShellItemIcon256("shell:RecycleBinFolder");
        if (bmp != null)
        {
            _cache[key] = bmp;
            return bmp;
        }

        return GetThemeIcon(isEmpty ? "Trash_Empty_dark" : "Trash_Full_dark");
    }

    public static ImageSource? GetIconForWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return null;
        if (_windowCache.TryGetValue(hWnd, out var cached)) return cached;

        try
        {

            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid != 0)
            {
                IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProcess != IntPtr.Zero)
                {
                    try
                    {
                        var sb = new StringBuilder(1024);
                        int capacity = sb.Capacity;
                        if (QueryFullProcessImageName(hProcess, 0, sb, ref capacity))
                        {
                            string exePath = sb.ToString();
                            var exeIcon = GetIconForFile(exePath);
                            if (exeIcon != null)
                            {
                                _windowCache[hWnd] = exeIcon;
                                return exeIcon;
                            }
                        }
                    }
                    finally
                    {
                        CloseHandle(hProcess);
                    }
                }
            }

            IntPtr hIcon = SendMessage(hWnd, WM_GETICON, ICON_BIG, 0);
            if (hIcon == IntPtr.Zero) hIcon = GetClassLongPtr(hWnd, GCLP_HICON);
            if (hIcon == IntPtr.Zero) hIcon = SendMessage(hWnd, WM_GETICON, ICON_SMALL, 0);

            if (hIcon != IntPtr.Zero)
            {
                var src = CreateFrozenFromHIcon(hIcon);
                if (src != null)
                {
                    _windowCache[hWnd] = src;
                    return src;
                }
            }
        }
        catch { }

        return null;
    }

    public static ImageSource? GetThemeIcon(string iconName)
    {
        if (string.IsNullOrWhiteSpace(iconName)) return null;

        string key = "theme_" + iconName.ToLowerInvariant();
        if (_cache.TryGetValue(key, out var cached)) return cached;

        try
        {
            string[] possibleDirs =
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "icons"),
                Path.Combine(Environment.CurrentDirectory, "assets", "icons")
            };

            foreach (var dir in possibleDirs)
            {
                if (!Directory.Exists(dir)) continue;

                string exactPath = Path.Combine(dir, $"{iconName}.png");
                string? targetFile = File.Exists(exactPath)
                    ? exactPath
                    : Directory.GetFiles(dir, $"{iconName}*.png") is { Length: > 0 } m ? m[0] : null;

                if (targetFile != null)
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(targetFile, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 96;
                    bmp.EndInit();
                    bmp.Freeze();
                    _cache[key] = bmp;
                    return bmp;
                }
            }
        }
        catch { }

        return null;
    }

    private static BitmapSource? GetShellItemIcon256(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Guid iid = IID_IShellItemImageFactory;
            int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory);
            if (hr != 0 || factory == null) return null;

            var size = new SIZE { cx = 96, cy = 96 };

            hr = factory.GetImage(size, 0x00000004 | 0x00000001, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                hr = factory.GetImage(size, 0x00000000, out hBitmap);
            }
            if (hr != 0 || hBitmap == IntPtr.Zero) return null;

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    private static BitmapSource? GetJumboShellIcon(string path)
    {
        try
        {
            var shinfo = new SHFILEINFO();
            IntPtr res = SHGetFileInfo(path, 0, ref shinfo, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_SYSICONINDEX);
            if (res == IntPtr.Zero) return null;

            foreach (int listType in new[] { SHIL_JUMBO, SHIL_EXTRALARGE })
            {
                Guid iid = IID_IImageList;
                if (SHGetImageList(listType, ref iid, out IImageList? imgList) == 0 && imgList != null)
                {
                    try
                    {
                        if (imgList.GetIcon(shinfo.iIcon, ILD_TRANSPARENT, out IntPtr hIcon) == 0 && hIcon != IntPtr.Zero)
                        {
                            var src = CreateFrozenFromHIcon(hIcon);
                            DestroyIcon(hIcon);
                            if (src != null) return src;
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(imgList);
                    }
                }
            }
        }
        catch { }
        return null;
    }

    private static BitmapSource? CreateFrozenFromHIcon(IntPtr hIcon)
    {
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx; public int cy; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, uint flags, out IntPtr phbm);
    }

    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList
    {
        int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
        int ReplaceIcon(int i, IntPtr hicon, ref int pi);
        int SetOverlayImage(int iImage, int iOverlay);
        int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
        int Draw(IntPtr pimldp);
        int Remove(int i);
        [PreserveSig]
        int GetIcon(int i, int flags, out IntPtr picon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItemImageFactory? ppv);

    [DllImport("shell32.dll", EntryPoint = "#727")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList? ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

    [DllImport("user32.dll", EntryPoint = "GetClassLongPtr")]
    private static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetClassLong")]
    private static extern IntPtr GetClassLong32(IntPtr hWnd, int nIndex);

    private static IntPtr GetClassLongPtr(IntPtr hWnd, int nIndex)
        => IntPtr.Size > 4 ? GetClassLongPtr64(hWnd, nIndex) : GetClassLong32(hWnd, nIndex);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder text, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
