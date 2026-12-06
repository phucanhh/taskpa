using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Taskpa.Models;
using Taskpa.Native;
using Taskpa.Services;

namespace Taskpa.Views;

public partial class WindowPreviewPopup : Window
{
    private const double CardWidth = 328;
    private const double CardHeight = 188;

    private readonly List<IntPtr> _thumbnails = new();
    private readonly List<(IntPtr SrcHwnd, Border Placeholder)> _pendingThumbs = new();
    private readonly AppSettings _settings;

    private Window? _overlayWindow;
    private StackPanel? _overlayCardsPanel;

    private static readonly LinearGradientBrush BottomTitleFadeBrush;
    private static readonly SolidColorBrush CircleBtnBg;
    private static readonly SolidColorBrush CloseHoverBg;
    private static readonly SolidColorBrush PinActiveBg;
    private static readonly SolidColorBrush DarkIconBrush;
    private static readonly SolidColorBrush CardRimIdleBrush;
    private static readonly SolidColorBrush CardRimHoverBrush;

    static WindowPreviewPopup()
    {
        BottomTitleFadeBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        BottomTitleFadeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 8, 10, 14), 0.0));
        BottomTitleFadeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(160, 8, 10, 14), 0.55));
        BottomTitleFadeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(228, 6, 8, 12), 1.0));
        BottomTitleFadeBrush.Freeze();

        CircleBtnBg = new SolidColorBrush(Color.FromArgb(218, 240, 244, 248)); CircleBtnBg.Freeze();
        CloseHoverBg = new SolidColorBrush(Color.FromArgb(238, 225, 29, 72)); CloseHoverBg.Freeze();
        PinActiveBg = new SolidColorBrush(Color.FromArgb(238, 37, 99, 235)); PinActiveBg.Freeze();
        DarkIconBrush = new SolidColorBrush(Color.FromRgb(18, 22, 30)); DarkIconBrush.Freeze();
        CardRimIdleBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)); CardRimIdleBrush.Freeze();
        CardRimHoverBrush = new SolidColorBrush(Color.FromArgb(128, 255, 255, 255)); CardRimHoverBrush.Freeze();
    }

    public bool IsPointerInside => IsMouseOver || (_overlayWindow?.IsMouseOver ?? false);

    public WindowPreviewPopup(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        Loaded += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32.MakeToolWindow(hwnd, noActivate: true);
        };
    }

    private void EnsureOverlayWindow()
    {
        if (_overlayWindow != null) return;

        _overlayCardsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Background = Brushes.Transparent,
            Margin = new Thickness(4)
        };

        _overlayWindow = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = _overlayCardsPanel
        };
        TextOptions.SetTextFormattingMode(_overlayWindow, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(_overlayWindow, TextRenderingMode.ClearType);

        _overlayWindow.Loaded += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(_overlayWindow).Handle;
            Win32.MakeToolWindow(hwnd, noActivate: true);
        };
        _overlayWindow.MouseLeave += (_, e) => RaiseEvent(e);
    }

    public void ShowForGroup(RunningAppGroup group, Point anchorScreenPx, DisplayMonitorInfo mon, bool openDownward)
    {
        ClearThumbnails();
        CardsPanel.Children.Clear();
        _pendingThumbs.Clear();

        var windows = group.Windows.Take(4).ToList();
        if (windows.Count == 0)
        {
            HidePopup();
            return;
        }

        EnsureOverlayWindow();
        _overlayCardsPanel!.Children.Clear();

        foreach (var win in windows)
        {
            IntPtr targetHwnd = win.Hwnd;

            var thumbHost = new Border
            {
                Width = CardWidth,
                Height = CardHeight,
                Margin = new Thickness(8, 4, 8, 4),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(140, 12, 14, 18))
            };
            CardsPanel.Children.Add(thumbHost);
            _pendingThumbs.Add((targetHwnd, thumbHost));

            var overlayCard = new Border
            {
                Width = CardWidth,
                Height = CardHeight,
                Margin = new Thickness(8, 4, 8, 4),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                BorderBrush = CardRimIdleBrush,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Cursor = Cursors.Hand
            };

            var cardGrid = new Grid();

            var actionsBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(8, 8, 0, 0),
                Opacity = 0,
                IsHitTestVisible = false
            };

            var iconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

            var closeGlyph = new TextBlock
            {
                Text = "\uE8BB",
                FontFamily = iconFont,
                FontSize = 11,
                Foreground = DarkIconBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var closeBtn = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Background = CircleBtnBg,
                Margin = new Thickness(0, 0, 7, 0),
                Cursor = Cursors.Hand,
                ToolTip = "Close Window",
                Child = closeGlyph
            };
            closeBtn.MouseEnter += (_, _) => { closeBtn.Background = CloseHoverBg; closeGlyph.Foreground = Brushes.White; };
            closeBtn.MouseLeave += (_, _) => { closeBtn.Background = CircleBtnBg; closeGlyph.Foreground = DarkIconBrush; };
            closeBtn.MouseLeftButtonUp += (_, ev) =>
            {
                ev.Handled = true;
                Win32.PostMessage(targetHwnd, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                HidePopup();
            };

            bool isPinnedTop = (Win32.GetWindowLong(targetHwnd, Win32.GWL_EXSTYLE) & Win32.WS_EX_TOPMOST) != 0;
            var pinGlyph = new TextBlock
            {
                Text = "\uE718",
                FontFamily = iconFont,
                FontSize = 12,
                Foreground = isPinnedTop ? Brushes.White : DarkIconBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var pinBtn = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Background = isPinnedTop ? PinActiveBg : CircleBtnBg,
                Cursor = Cursors.Hand,
                ToolTip = isPinnedTop ? "Unpin from Top" : "Pin Always on Top",
                Child = pinGlyph
            };
            pinBtn.MouseLeftButtonUp += (_, ev) =>
            {
                ev.Handled = true;
                isPinnedTop = !isPinnedTop;
                IntPtr zOrder = isPinnedTop ? Win32.HWND_TOPMOST : new IntPtr(-2);
                Win32.SetWindowPos(targetHwnd, zOrder, 0, 0, 0, 0,
                    Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
                pinBtn.Background = isPinnedTop ? PinActiveBg : CircleBtnBg;
                pinGlyph.Foreground = isPinnedTop ? Brushes.White : DarkIconBrush;
                pinBtn.ToolTip = isPinnedTop ? "Unpin from Top" : "Pin Always on Top";
            };

            actionsBar.Children.Add(closeBtn);
            actionsBar.Children.Add(pinBtn);
            cardGrid.Children.Add(actionsBar);

            var bottomGradient = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                Padding = new Thickness(12, 16, 12, 8),
                Background = BottomTitleFadeBrush,
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = win.Title,
                    Foreground = Brushes.White,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 36,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
            cardGrid.Children.Add(bottomGradient);

            overlayCard.Child = cardGrid;

            overlayCard.MouseEnter += (_, _) =>
            {
                overlayCard.BorderBrush = CardRimHoverBrush;
                actionsBar.Opacity = 1;
                actionsBar.IsHitTestVisible = true;
            };
            overlayCard.MouseLeave += (_, _) =>
            {
                overlayCard.BorderBrush = CardRimIdleBrush;
                actionsBar.Opacity = 0;
                actionsBar.IsHitTestVisible = false;
            };
            overlayCard.MouseLeftButtonUp += (_, _) =>
            {
                if (Win32.IsIconic(targetHwnd))
                    Win32.ShowWindow(targetHwnd, Win32.SW_RESTORE);
                Win32.SetForegroundWindow(targetHwnd);
                HidePopup();
            };

            _overlayCardsPanel.Children.Add(overlayCard);
        }

        Show();
        UpdateLayout();

        double wDip = ActualWidth > 0 ? ActualWidth : windows.Count * (CardWidth + 16) + 8;
        double hDip = ActualHeight > 0 ? ActualHeight : CardHeight + 16;

        int pxW = (int)Math.Round(wDip * mon.DpiScaleX);
        int pxH = (int)Math.Round(hDip * mon.DpiScaleY);
        int gapPx = (int)Math.Round(10 * mon.DpiScaleY);

        int minLeft = mon.MonitorPx.Left + 10;
        int maxLeft = Math.Max(minLeft, mon.MonitorPx.Right - pxW - 10);
        int pxLeft = Math.Clamp((int)Math.Round(anchorScreenPx.X) - pxW / 2, minLeft, maxLeft);

        int minTop = mon.MonitorPx.Top + 10;
        int maxTop = Math.Max(minTop, mon.MonitorPx.Bottom - pxH - 10);
        int pxTop = openDownward
            ? Math.Clamp((int)Math.Round(anchorScreenPx.Y) + gapPx, minTop, maxTop)
            : Math.Clamp((int)Math.Round(anchorScreenPx.Y) - pxH - gapPx, minTop, maxTop);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, pxLeft, pxTop, pxW, pxH, Win32.SWP_NOACTIVATE);
        }
        Topmost = true;

        RegisterThumbnails();

        _overlayWindow!.Owner = this;
        _overlayWindow.Show();
        var overlayHwnd = new WindowInteropHelper(_overlayWindow).Handle;
        if (overlayHwnd != IntPtr.Zero)
        {
            Win32.SetWindowPos(overlayHwnd, Win32.HWND_TOPMOST, pxLeft, pxTop, pxW, pxH, Win32.SWP_NOACTIVATE);
        }
        _overlayWindow.Topmost = true;
    }

    private void RegisterThumbnails()
    {
        var destHwnd = new WindowInteropHelper(this).Handle;
        if (destHwnd == IntPtr.Zero) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX;
        double scaleY = dpi.DpiScaleY;

        foreach (var (srcHwnd, host) in _pendingThumbs)
        {
            if (Win32.DwmRegisterThumbnail(destHwnd, srcHwnd, out IntPtr thumb) != 0 || thumb == IntPtr.Zero)
                continue;

            _thumbnails.Add(thumb);

            var topLeft = host.TranslatePoint(new Point(0, 0), this);
            int destLeft = (int)Math.Round(topLeft.X * scaleX);
            int destTop = (int)Math.Round(topLeft.Y * scaleY);
            int destW = (int)Math.Round(host.ActualWidth * scaleX);
            int destH = (int)Math.Round(host.ActualHeight * scaleY);

            if (Win32.DwmQueryThumbnailSourceSize(thumb, out var srcSize) == 0 && srcSize.x > 0 && srcSize.y > 0)
            {
                double ratio = Math.Min((double)destW / srcSize.x, (double)destH / srcSize.y);
                int fitW = Math.Max(1, (int)Math.Round(srcSize.x * ratio));
                int fitH = Math.Max(1, (int)Math.Round(srcSize.y * ratio));
                destLeft += (destW - fitW) / 2;
                destTop += (destH - fitH) / 2;
                destW = fitW;
                destH = fitH;
            }

            var props = new Win32.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = Win32.DWM_TNP_RECTDESTINATION | Win32.DWM_TNP_VISIBLE | Win32.DWM_TNP_OPACITY | Win32.DWM_TNP_SOURCECLIENTAREAONLY,
                fVisible = true,
                opacity = 255,
                fSourceClientAreaOnly = false,
                rcDestination = new Win32.RECT
                {
                    Left = destLeft,
                    Top = destTop,
                    Right = destLeft + destW,
                    Bottom = destTop + destH
                }
            };
            Win32.DwmUpdateThumbnailProperties(thumb, ref props);
        }
    }

    public void HidePopup()
    {
        ClearThumbnails();
        if (_overlayWindow != null && _overlayWindow.IsVisible) _overlayWindow.Hide();
        if (IsVisible) Hide();
    }

    private void ClearThumbnails()
    {
        foreach (var t in _thumbnails)
        {
            try { Win32.DwmUnregisterThumbnail(t); } catch { }
        }
        _thumbnails.Clear();
    }

    protected override void OnClosed(EventArgs e)
    {
        ClearThumbnails();
        _overlayWindow?.Close();
        base.OnClosed(e);
    }
}
