using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows.Media;
using Taskpa.Models;
using Taskpa.Native;
using Taskpa.Services;
using Taskpa.UI;
using Xunit;

namespace Taskpa.Tests;

public class CoreTests
{
    [Fact]
    public void SpringPhysics_IsFrameRateIndependent_60Hz_vs_240Hz()
    {
        double val60 = 0.0;
        for (int i = 0; i < 6; i++)
            val60 = SpringPhysicsEngine.StepExponential(val60, 100.0, 18.0, 1.0 / 60.0);

        double val240 = 0.0;
        for (int i = 0; i < 24; i++)
            val240 = SpringPhysicsEngine.StepExponential(val240, 100.0, 18.0, 1.0 / 240.0);

        Assert.InRange(Math.Abs(val60 - val240), 0.0, 0.01);
        Assert.True(val60 > 80.0 && val60 < 90.0);

        double c60 = 0.0, v60 = 0.0;
        for (int i = 0; i < 18; i++)
            SpringPhysicsEngine.StepCriticallyDampedSpring(ref c60, ref v60, 100.0, 20.0, 0.96, 1.0 / 60.0);

        double c240 = 0.0, v240 = 0.0;
        for (int i = 0; i < 72; i++)
            SpringPhysicsEngine.StepCriticallyDampedSpring(ref c240, ref v240, 100.0, 20.0, 0.96, 1.0 / 240.0);

        Assert.InRange(Math.Abs(c60 - c240), 0.0, 1.5);
        Assert.InRange(c240, 95.0, 102.0);
        Assert.Equal("Ctrl + Alt + H", AppSettings.FormatHotkey(Win32.MOD_CONTROL | Win32.MOD_ALT, 0x48));
    }

    [Fact]
    public void ParabolicMagnification_PeaksAtZeroAndSettlesOutsideRadius()
    {
        var (peakScale, peakLift) = SpringPhysicsEngine.ComputeParabolicMagnification(0, 98, 0.30, -10.0);
        Assert.Equal(1.30, peakScale, 4);
        Assert.Equal(-10.0, peakLift, 4);

        var (midScale, midLift) = SpringPhysicsEngine.ComputeParabolicMagnification(49, 98, 0.30, -10.0);
        Assert.Equal(1.15, midScale, 3);
        Assert.Equal(-5.0, midLift, 3);

        var (edgeScale, edgeLift) = SpringPhysicsEngine.ComputeParabolicMagnification(98, 98, 0.30, -10.0);
        Assert.Equal(1.0, edgeScale, 4);
        Assert.Equal(0.0, edgeLift, 4);
    }

    [Fact]
    public void TaskbarManager_IsRectCoveringMonitor_HandlesHighDpiAndMultiMonitor()
    {
        var secondaryMon = new Win32.RECT { Left = 1920, Top = 0, Right = 4480, Bottom = 1440 };
        var fullscreenWin = new Win32.RECT { Left = 1920, Top = 0, Right = 4480, Bottom = 1440 };
        var normalWin = new Win32.RECT { Left = 2000, Top = 100, Right = 3200, Bottom = 900 };

        Assert.True(TaskbarManager.IsRectCoveringMonitor(fullscreenWin, secondaryMon));
        Assert.False(TaskbarManager.IsRectCoveringMonitor(normalWin, secondaryMon));
    }

    [Fact]
    public void WindowTracker_GroupsByProcessAndPromotesFocusedWindow()
    {
        var windows = new List<RunningWindowInfo>
        {
            new() { Hwnd = new IntPtr(1), Title = "Tab 1 - Chrome", ProcessPath = @"C:\Program Files\Google\Chrome\chrome.exe", IsFocused = false },
            new() { Hwnd = new IntPtr(2), Title = "Tab 2 - Chrome", ProcessPath = @"C:\Program Files\Google\Chrome\chrome.exe", IsFocused = true },
            new() { Hwnd = new IntPtr(3), Title = "Code", ProcessPath = @"C:\Users\Admin\VSCode\Code.exe", IsMinimized = true }
        };

        var groups = WindowTrackerService.GroupWindows(windows);
        Assert.Equal(2, groups.Count);
        Assert.Equal(2, groups[0].Windows.Count);
        Assert.True(groups[0].IsActive);
        Assert.Equal(new IntPtr(2), groups[0].PrimaryHwnd);
        Assert.True(groups[1].AllMinimized);
    }

    [Theory]
    [InlineData("Glass")]
    [InlineData("iOSGlass")]
    [InlineData("Midnight")]
    [InlineData("Black")]
    [InlineData("White")]
    [InlineData("Tahoe")]
    [InlineData("DarkGlass")]
    [InlineData("LightGlass")]
    public void LiquidGlassBackdrop_AllPresetsProduceFrozenBrushes(string preset)
    {
        var palette = LiquidGlassBackdrop.BuildPalette(preset, 0.56, 0.88, Color.FromRgb(56, 189, 248));
        Assert.True(palette.BodyBrush.IsFrozen);
        Assert.True(palette.RimBrush.IsFrozen);
        Assert.True(palette.TopInnerGlowBrush.IsFrozen);
        Assert.True(palette.BottomInnerDepthBrush.IsFrozen);
        Assert.True(palette.ForegroundBrush.IsFrozen);
    }

    [Fact]
    public void AppSettings_RoundTripSerializationPreservesPinnedApps()
    {
        var cfg = new AppSettings { ThemeName = "Tahoe", TaskbarStyle = "FullWidthBar", HoverMagnification = 1.35 };
        string json = JsonSerializer.Serialize(cfg);
        var parsed = JsonSerializer.Deserialize<AppSettings>(json);

        Assert.NotNull(parsed);
        Assert.Equal("Tahoe", parsed!.ThemeName);
        Assert.Equal("FullWidthBar", parsed.TaskbarStyle);
        Assert.Equal(1.35, parsed.HoverMagnification, 2);
        Assert.NotEmpty(parsed.PinnedApps);
    }

    [Fact]
    public void AntigravityUsageService_CollectsModelPercentLeftAndResetCountdown()
    {
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "agy_test_" + Guid.NewGuid().ToString("N"));
        string quotaFile = System.IO.Path.Combine(tempRoot, "quota.json");
        try
        {
            System.IO.Directory.CreateDirectory(tempRoot);
            var overrideData = new QuotaOverrideFile
            {
                Models = new List<ModelQuotaEntry>
                {
                    new() { Name = "Gemini Pro", PercentLeft = 74, ResetAtUtc = DateTime.UtcNow.AddHours(2).AddMinutes(30) },
                    new() { Name = "Gemini Flash", PercentLeft = 92, ResetAtUtc = DateTime.UtcNow.AddHours(4) }
                }
            };
            System.IO.File.WriteAllText(quotaFile, JsonSerializer.Serialize(overrideData));

            var snap = AntigravityUsageService.CollectSnapshot(tempRoot, quotaFile);
            Assert.True(snap.IsSyncedFile);
            Assert.Equal(2, snap.Models.Count);
            Assert.Equal(74, snap.PrimaryPercentLeft);
            Assert.Contains("Resets in", snap.PrimaryResetLabel);

            var parsedText = AntigravityUsageService.ParseQuotaLines("Gemini 4 Pro - 68% left Resets in 2h 15m\nClaude Sonnet - 90% left Resets in 4h 00m");
            Assert.Equal(2, parsedText.Count);
            Assert.Equal(68, parsedText[0].PercentLeft);
            Assert.Equal("Gemini 4 Pro", parsedText[0].Name);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
                System.IO.Directory.Delete(tempRoot, true);
        }
    }
}
