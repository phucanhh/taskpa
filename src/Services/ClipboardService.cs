using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using Taskpa.Native;

namespace Taskpa.Services;

public class ClipboardItem
{
    public string Content { get; set; } = string.Empty;
    public string Preview => Content.Length > 80 ? Content.Substring(0, 80).Replace("\r\n", " ").Replace("\n", " ") + "..." : Content.Replace("\r\n", " ").Replace("\n", " ");
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public bool IsPinned { get; set; } = false;
    public string TimeFormatted => Timestamp.ToString("HH:mm:ss");
}

public class ClipboardService : IDisposable
{
    private IntPtr _hwnd = IntPtr.Zero;
    private HwndSource? _hwndSource;
    private readonly ObservableCollection<ClipboardItem> _history = new();
    private string _lastCopiedText = string.Empty;

    public ObservableCollection<ClipboardItem> History => _history;
    public event Action<ClipboardItem>? ItemAdded;

    public void RegisterListener(Window hostWindow)
    {
        var helper = new WindowInteropHelper(hostWindow);
        _hwnd = helper.Handle;

        if (_hwnd != IntPtr.Zero)
        {
            Win32.AddClipboardFormatListener(_hwnd);
            _hwndSource = HwndSource.FromHwnd(_hwnd);
            _hwndSource?.AddHook(WndProc);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_CLIPBOARDUPDATE)
        {
            OnClipboardChanged();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void OnClipboardChanged()
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                string text = Clipboard.GetText();
                if (!string.IsNullOrWhiteSpace(text) && text != _lastCopiedText)
                {
                    _lastCopiedText = text;
                    AddItem(text);
                }
            }
        }
        catch
        {

        }
    }

    public void AddItem(string content, bool isPinned = false)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            var existing = _history.FirstOrDefault(x => x.Content == content);
            if (existing != null)
            {
                if (!existing.IsPinned)
                {
                    _history.Remove(existing);
                    existing.Timestamp = DateTime.Now;
                    _history.Insert(0, existing);
                }
                return;
            }

            var item = new ClipboardItem
            {
                Content = content,
                Timestamp = DateTime.Now,
                IsPinned = isPinned
            };

            _history.Insert(0, item);
            if (_history.Count > 50)
            {
                var unpinned = _history.LastOrDefault(x => !x.IsPinned);
                if (unpinned != null) _history.Remove(unpinned);
            }

            ItemAdded?.Invoke(item);
        });
    }

    public void CopyToClipboard(ClipboardItem item)
    {
        try
        {
            _lastCopiedText = item.Content;
            Clipboard.SetText(item.Content);
        }
        catch { }
    }

    public void TogglePin(ClipboardItem item)
    {
        item.IsPinned = !item.IsPinned;
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            Win32.RemoveClipboardFormatListener(_hwnd);
            _hwndSource?.RemoveHook(WndProc);
            _hwnd = IntPtr.Zero;
        }
    }
}
