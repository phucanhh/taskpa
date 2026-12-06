using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;
using Taskpa.Native;

namespace Taskpa.Services;

public sealed class ModelQuotaEntry
{
    public string Name { get; set; } = "";
    public int PercentLeft { get; set; } = 100;
    public DateTime ResetAtUtc { get; set; } = DateTime.UtcNow.AddHours(5);
    public string AccentHex { get; set; } = "#4ADE80";

    public string ResetCountdown => AntigravityUsageService.FormatResetCountdown(ResetAtUtc);
}

public sealed class QuotaOverrideFile
{
    public string Source { get; set; } = "Manual";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<ModelQuotaEntry> Models { get; set; } = new();
}

public sealed class AntigravityUsageSnapshot
{
    public bool IsSyncedFile { get; init; }
    public bool IsIdeRunning { get; init; }
    public int ActiveSessions { get; init; }
    public string SourceLabel { get; init; } = "5h Window Est.";
    public List<ModelQuotaEntry> Models { get; init; } = new();

    public int PrimaryPercentLeft => Models.Count > 0 ? Models[0].PercentLeft : 100;
    public string PrimaryResetLabel => Models.Count > 0 ? Models[0].ResetCountdown : "Full";
    public string SourceBadge => SourceLabel;
}

public sealed class AntigravityUsageService : IDisposable
{
    public static readonly string QuotaFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Taskpa", "antigravity_quota.json");

    private static readonly Regex PercentLeftRegex = new(
        @"(?<pct>\d{1,3})\s*%\s*(?:left|remaining|còn lại)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ResetTimeRegex = new(
        @"(?:reset(?:s)?\s*(?:in)?|sau)\s*(?:(?<d>\d+)\s*d)?\s*(?:(?<h>\d+)\s*h)?\s*(?:(?<m>\d+)\s*m)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly string _agyRoot;
    private readonly string _quotaPath;
    private readonly DispatcherTimer _timer;
    private bool _disposed;

    public AntigravityUsageSnapshot Current { get; private set; } = new();
    public event Action<AntigravityUsageSnapshot>? UsageUpdated;

    public AntigravityUsageService(string? customAgyRoot = null, string? customQuotaPath = null)
    {
        _agyRoot = customAgyRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity");
        _quotaPath = customQuotaPath ?? QuotaFilePath;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(15)
        };
        _timer.Tick += (s, e) => _ = RefreshAsync();
    }

    public void Start()
    {
        _ = RefreshAsync();
        _timer.Start();
    }

    public async Task RefreshAsync()
    {
        if (_disposed) return;
        try
        {
            var snap = await Task.Run(() => CollectSnapshot(_agyRoot, _quotaPath));
            Current = snap;
            UsageUpdated?.Invoke(snap);
        }
        catch { }
    }

    public bool TryImportFromText(string rawText)
    {
        var parsed = ParseQuotaLines(rawText);
        if (parsed.Count == 0) return false;

        SaveSyncedQuota(parsed, "Antigravity IDE");
        _ = RefreshAsync();
        return true;
    }

    public static List<ModelQuotaEntry> ParseQuotaLines(string rawText)
    {
        var results = new List<ModelQuotaEntry>();
        if (string.IsNullOrWhiteSpace(rawText)) return results;

        string[] accents = { "#4ADE80", "#38BDF8", "#A78BFA" };
        var lines = rawText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            var pctMatch = PercentLeftRegex.Match(line);
            if (!pctMatch.Success) continue;

            if (!int.TryParse(pctMatch.Groups["pct"].Value, out int pct)) continue;
            pct = Math.Clamp(pct, 0, 100);

            DateTime resetUtc = DateTime.UtcNow.AddHours(5);
            var resetMatch = ResetTimeRegex.Match(line);
            if (resetMatch.Success)
            {
                int d = int.TryParse(resetMatch.Groups["d"].Value, out int dv) ? dv : 0;
                int h = int.TryParse(resetMatch.Groups["h"].Value, out int hv) ? hv : 0;
                int m = int.TryParse(resetMatch.Groups["m"].Value, out int mv) ? mv : 0;
                if (d + h + m > 0)
                    resetUtc = DateTime.UtcNow.AddDays(d).AddHours(h).AddMinutes(m);
            }

            string name = line[..pctMatch.Index].Trim(' ', '-', ':', '|', '·', '•');
            if (string.IsNullOrWhiteSpace(name))
                name = $"Antigravity Model {results.Count + 1}";

            results.Add(new ModelQuotaEntry
            {
                Name = name,
                PercentLeft = pct,
                ResetAtUtc = resetUtc,
                AccentHex = accents[results.Count % accents.Length]
            });

            if (results.Count >= 3) break;
        }

        return results;
    }

    private void SaveSyncedQuota(List<ModelQuotaEntry> models, string source)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_quotaPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var payload = new QuotaOverrideFile
            {
                Source = source,
                UpdatedAtUtc = DateTime.UtcNow,
                Models = models
            };
            File.WriteAllText(_quotaPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void EnsureTemplateQuotaFile()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_quotaPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            if (!File.Exists(_quotaPath))
            {
                SaveSyncedQuota(
                    Current.Models.Count > 0 ? Current.Models : CreateDefaultModels(0, 0, DateTime.UtcNow.AddHours(5)),
                    "Synced Quota");
            }
        }
        catch { }
    }

    public static AntigravityUsageSnapshot CollectSnapshot(string agyRoot, string? quotaFilePath = null)
    {
        bool ideRunning = IsAntigravityIdeRunning();
        if (!ideRunning && string.IsNullOrWhiteSpace(quotaFilePath))
        {
            return new AntigravityUsageSnapshot
            {
                IsIdeRunning = false,
                IsSyncedFile = false,
                ActiveSessions = 0,
                SourceLabel = "IDE Closed",
                Models = new List<ModelQuotaEntry>()
            };
        }

        int activeLocks = CountActivePresenceLocks(agyRoot);

        if (!string.IsNullOrWhiteSpace(quotaFilePath) && File.Exists(quotaFilePath))
        {
            try
            {
                string json = File.ReadAllText(quotaFilePath);
                var parsed = JsonSerializer.Deserialize<QuotaOverrideFile>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (parsed?.Models != null && parsed.Models.Count > 0)
                {
                    foreach (var m in parsed.Models)
                    {
                        m.PercentLeft = Math.Clamp(m.PercentLeft, 0, 100);
                        if (m.ResetAtUtc <= DateTime.UtcNow)
                        {
                            m.PercentLeft = 100;
                            m.ResetAtUtc = DateTime.UtcNow.AddHours(5);
                        }
                    }
                    return new AntigravityUsageSnapshot
                    {
                        IsSyncedFile = true,
                        IsIdeRunning = ideRunning,
                        ActiveSessions = activeLocks,
                        SourceLabel = string.IsNullOrWhiteSpace(parsed.Source) ? "Synced Quota" : parsed.Source,
                        Models = parsed.Models.Take(3).ToList()
                    };
                }
            }
            catch { }
        }

        DateTime nowUtc = DateTime.UtcNow;
        DateTime windowStartUtc = nowUtc.AddHours(-5);
        DateTime earliestInWindowUtc = nowUtc;
        int recentEvents = 0;
        long recentBytes = 0;

        string brainDir = Path.Combine(agyRoot, "brain");
        if (Directory.Exists(brainDir))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(brainDir))
                {
                    string transcript = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                    if (!File.Exists(transcript)) continue;

                    var info = new FileInfo(transcript);
                    if (info.LastWriteTimeUtc >= windowStartUtc)
                    {
                        if (info.CreationTimeUtc >= windowStartUtc && info.CreationTimeUtc < earliestInWindowUtc)
                            earliestInWindowUtc = info.CreationTimeUtc;
                        else if (info.LastWriteTimeUtc < earliestInWindowUtc)
                            earliestInWindowUtc = info.LastWriteTimeUtc;

                        recentBytes += info.Length;
                        recentEvents += CountLinesFast(transcript);
                    }
                }
            }
            catch { }
        }

        DateTime resetUtc = recentEvents > 0
            ? earliestInWindowUtc.AddHours(5)
            : nowUtc.AddHours(5);
        if (resetUtc <= nowUtc) resetUtc = nowUtc.AddHours(5);

        return new AntigravityUsageSnapshot
        {
            IsSyncedFile = false,
            IsIdeRunning = ideRunning,
            ActiveSessions = activeLocks,
            SourceLabel = ideRunning ? "IDE Active · 5h Est." : "5h Window Est.",
            Models = CreateDefaultModels(recentEvents, recentBytes, resetUtc)
        };
    }

    public static bool IsAntigravityIdeRunning()
    {
        try
        {

            foreach (var proc in System.Diagnostics.Process.GetProcesses())
            {
                try
                {
                    if (proc.ProcessName.Contains("Antigravity", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch { }
                finally { proc.Dispose(); }
            }

            bool found = false;
            Win32.EnumWindows((hwnd, _) =>
            {
                if (!Win32.IsWindowVisible(hwnd)) return true;
                int len = Win32.GetWindowTextLength(hwnd);
                if (len <= 0 || len > 256) return true;
                var sb = new StringBuilder(len + 1);
                Win32.GetWindowText(hwnd, sb, sb.Capacity);
                if (sb.ToString().Contains("Antigravity", StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }
        catch { return false; }
    }

    private static List<ModelQuotaEntry> CreateDefaultModels(int recentEvents, long recentBytes, DateTime resetUtc)
    {
        double activityUnits = (recentEvents / 2.2) + (recentBytes / (1024.0 * 180.0));
        int proLeft = Math.Clamp(100 - (int)Math.Round(activityUnits * 0.42), 5, 100);
        int flashLeft = Math.Clamp(100 - (int)Math.Round(activityUnits * 0.18), 10, 100);
        int claudeLeft = Math.Clamp(100 - (int)Math.Round(activityUnits * 0.28), 5, 100);

        return new List<ModelQuotaEntry>
        {
            new() { Name = "Gemini Pro / Hydrogen", PercentLeft = proLeft, ResetAtUtc = resetUtc, AccentHex = "#4ADE80" },
            new() { Name = "Gemini Flash / Neon", PercentLeft = flashLeft, ResetAtUtc = resetUtc, AccentHex = "#38BDF8" },
            new() { Name = "Claude Sonnet / Opus", PercentLeft = claudeLeft, ResetAtUtc = resetUtc.AddMinutes(40), AccentHex = "#A78BFA" }
        };
    }

    private static int CountActivePresenceLocks(string agyRoot)
    {
        int count = 0;
        string presenceDir = Path.Combine(agyRoot, "presence");
        if (!Directory.Exists(presenceDir)) return 0;
        try
        {
            DateTime cutoff = DateTime.Now.AddMinutes(-30);
            foreach (var f in Directory.EnumerateFiles(presenceDir, "*.lock"))
            {
                if (new FileInfo(f).LastWriteTime > cutoff) count++;
            }
        }
        catch { }
        return count;
    }

    private static int CountLinesFast(string filePath)
    {
        try
        {
            int count = 0;
            using var sr = new StreamReader(filePath);
            while (sr.ReadLine() != null)
            {
                count++;
                if (count >= 4000) break;
            }
            return count;
        }
        catch { return 0; }
    }

    public static string FormatResetCountdown(DateTime resetAtUtc)
    {
        TimeSpan rem = resetAtUtc - DateTime.UtcNow;
        if (rem <= TimeSpan.Zero) return "Resetting now";
        if (rem.TotalHours >= 24) return $"Resets in {(int)rem.TotalDays}d {rem.Hours}h";
        if (rem.TotalHours >= 1) return $"Resets in {(int)rem.TotalHours}h {rem.Minutes:00}m";
        return $"Resets in {Math.Max(1, rem.Minutes)}m";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
    }
}
