using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace Taskpa.Native;

public sealed record GlassVisualPalette(
    Brush BodyBrush,
    Brush RimBrush,
    Brush TopInnerGlowBrush,
    Brush BottomInnerDepthBrush,
    Brush ForegroundBrush,
    Brush SecondaryForegroundBrush,
    Brush HoverPillBrush,
    uint AcrylicTintAbgr
);

public static class LiquidGlassBackdrop
{
    public static GlassVisualPalette BuildPalette(string preset, double opacity, double specular = 0.85, Color? ambientAccent = null)
    {
        double clampedOpacity = Math.Clamp(opacity, 0.18, 0.94);
        double spec = Math.Clamp(specular, 0.0, 1.0);
        string p = (preset ?? "Glass").Trim();

        p = p switch
        {
            "DarkGlass" => "Glass",
            "LightGlass" => "White",
            "CyberNeon" => "Tahoe",
            "Emerald" => "iOSGlass",
            _ => p
        };

        byte aMain = (byte)(clampedOpacity * 255);
        byte aTop = (byte)Math.Clamp(aMain + 24, 0, 255);
        byte aBot = (byte)Math.Clamp(aMain - 18, 0, 255);

        Color cTop, cMid, cBot;
        Color fg, fgSub, hoverCol;
        uint acrylicAbgr;

        switch (p)
        {
            case "White":
                cTop = Color.FromArgb(aTop, 252, 254, 255);
                cMid = Color.FromArgb(aMain, 238, 243, 251);
                cBot = Color.FromArgb(aBot, 222, 230, 244);
                fg = Color.FromRgb(15, 23, 42);
                fgSub = Color.FromRgb(71, 85, 105);
                hoverCol = Color.FromArgb(30, 15, 23, 42);
                acrylicAbgr = ToAbgr((byte)Math.Clamp(aMain / 2, 25, 140), 240, 245, 252);
                break;

            case "Black":
                cTop = Color.FromArgb((byte)Math.Clamp(aMain + 70, 180, 245), 18, 19, 24);
                cMid = Color.FromArgb((byte)Math.Clamp(aMain + 60, 175, 240), 11, 12, 16);
                cBot = Color.FromArgb((byte)Math.Clamp(aMain + 55, 170, 238), 7, 8, 11);
                fg = Color.FromRgb(250, 250, 252);
                fgSub = Color.FromRgb(161, 168, 182);
                hoverCol = Color.FromArgb(26, 255, 255, 255);
                acrylicAbgr = ToAbgr(215, 10, 11, 15);
                break;

            case "Midnight":
                cTop = Color.FromArgb(aTop, 22, 28, 44);
                cMid = Color.FromArgb(aMain, 13, 17, 29);
                cBot = Color.FromArgb(aBot, 8, 11, 20);
                fg = Color.FromRgb(245, 248, 255);
                fgSub = Color.FromRgb(148, 163, 184);
                hoverCol = Color.FromArgb(28, 255, 255, 255);
                acrylicAbgr = ToAbgr((byte)Math.Clamp((int)aMain, 60, 180), 12, 16, 28);
                break;

            case "iOSGlass":
                cTop = Color.FromArgb(aTop, 56, 66, 86);
                cMid = Color.FromArgb(aMain, 34, 41, 56);
                cBot = Color.FromArgb(aBot, 22, 27, 38);
                fg = Color.FromRgb(252, 253, 255);
                fgSub = Color.FromRgb(186, 198, 218);
                hoverCol = Color.FromArgb(34, 255, 255, 255);
                acrylicAbgr = ToAbgr((byte)Math.Clamp(aMain * 0.7, 40, 145), 32, 38, 52);
                break;

            case "Tahoe":
                cTop = Color.FromArgb(aTop, 42, 58, 86);
                cMid = Color.FromArgb(aMain, 24, 34, 54);
                cBot = Color.FromArgb(aBot, 16, 22, 38);
                fg = Color.FromRgb(248, 251, 255);
                fgSub = Color.FromRgb(165, 186, 214);
                hoverCol = Color.FromArgb(34, 186, 230, 253);
                acrylicAbgr = ToAbgr((byte)Math.Clamp(aMain * 0.72, 45, 150), 22, 34, 54);
                break;

            default:
                byte clearTop = (byte)Math.Clamp(clampedOpacity * 190 + 20, 26, 150);
                byte clearMid = (byte)Math.Clamp(clampedOpacity * 145 + 12, 18, 125);
                byte clearBot = (byte)Math.Clamp(clampedOpacity * 120 + 8, 14, 110);
                cTop = Color.FromArgb(clearTop, 236, 243, 255);
                cMid = Color.FromArgb(clearMid, 206, 218, 238);
                cBot = Color.FromArgb(clearBot, 178, 194, 218);
                fg = Color.FromRgb(255, 255, 255);
                fgSub = Color.FromRgb(226, 232, 240);
                hoverCol = Color.FromArgb(46, 255, 255, 255);
                acrylicAbgr = ToAbgr((byte)Math.Clamp(clampedOpacity * 90, 20, 95), 220, 230, 246);
                break;
        }

        if (ambientAccent.HasValue && p != "White")
        {
            var ac = ambientAccent.Value;
            cTop = Blend(cTop, ac, 0.16);
            cMid = Blend(cMid, ac, 0.10);
            cBot = Blend(cBot, ac, 0.08);
        }

        var bodyBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        bodyBrush.GradientStops.Add(new GradientStop(cTop, 0.0));
        bodyBrush.GradientStops.Add(new GradientStop(cMid, 0.48));
        bodyBrush.GradientStops.Add(new GradientStop(cBot, 1.0));
        bodyBrush.Freeze();

        var rimBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        if (ambientAccent.HasValue && p != "White")
        {
            var ac = ambientAccent.Value;
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(165 * spec), (byte)Math.Min(255, ac.R + 95), (byte)Math.Min(255, ac.G + 95), (byte)Math.Min(255, ac.B + 95)), 0.0));
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(70 * spec), ac.R, ac.G, ac.B), 0.45));
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(42 * spec), 255, 255, 255), 1.0));
        }
        else if (p == "White")
        {
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(220 * spec), 255, 255, 255), 0.0));
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(90 * spec), 203, 213, 225), 0.6));
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(65 * spec), 148, 163, 184), 1.0));
        }
        else
        {
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(135 * spec), 255, 255, 255), 0.0));
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(48 * spec), 255, 255, 255), 0.42));
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(28 * spec), 255, 255, 255), 1.0));
        }
        rimBrush.Freeze();

        var topGlow = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        topGlow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(42 * spec), 255, 255, 255), 0.0));
        topGlow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(10 * spec), 255, 255, 255), 0.35));
        topGlow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
        topGlow.Freeze();

        var bottomDepth = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        bottomDepth.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.0));
        bottomDepth.GradientStops.Add(new GradientStop(Color.FromArgb(p == "White" ? (byte)14 : (byte)45, 0, 0, 0), 0.72));
        bottomDepth.GradientStops.Add(new GradientStop(Color.FromArgb(p == "White" ? (byte)28 : (byte)80, 0, 0, 0), 1.0));
        bottomDepth.Freeze();

        var fgBrush = new SolidColorBrush(fg); fgBrush.Freeze();
        var fgSubBrush = new SolidColorBrush(fgSub); fgSubBrush.Freeze();
        var hoverBrush = new SolidColorBrush(hoverCol); hoverBrush.Freeze();

        return new GlassVisualPalette(
            bodyBrush,
            rimBrush,
            topGlow,
            bottomDepth,
            fgBrush,
            fgSubBrush,
            hoverBrush,
            acrylicAbgr
        );
    }

    public static void ApplyGpuBlurBehind(IntPtr hwnd, uint tintAbgr, bool enable)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var policy = new Win32.AccentPolicy
            {
                AccentState = enable ? Win32.AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND : Win32.AccentState.ACCENT_DISABLED,
                AccentFlags = enable ? 2u : 0u,
                GradientColor = tintAbgr,
                AnimationId = 0
            };

            int size = Marshal.SizeOf<Win32.AccentPolicy>();
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(policy, ptr, false);
                var data = new Win32.WindowCompositionAttributeData
                {
                    Attribute = Win32.WCA_ACCENT_POLICY,
                    SizeOfData = size,
                    Data = ptr
                };
                Win32.SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        catch { }
    }

    private static uint ToAbgr(byte a, byte r, byte g, byte b)
        => ((uint)a << 24) | ((uint)b << 16) | ((uint)g << 8) | r;

    private static Color Blend(Color baseCol, Color tint, double amount)
    {
        double inv = 1.0 - amount;
        return Color.FromArgb(
            baseCol.A,
            (byte)Math.Clamp(baseCol.R * inv + tint.R * amount, 0, 255),
            (byte)Math.Clamp(baseCol.G * inv + tint.G * amount, 0, 255),
            (byte)Math.Clamp(baseCol.B * inv + tint.B * amount, 0, 255)
        );
    }
}
