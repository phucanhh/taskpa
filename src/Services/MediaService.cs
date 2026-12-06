using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Taskpa.Services;

public class MediaTrackInfo
{
    public bool HasSession { get; set; }
    public string Title { get; set; } = "Ready to Play";
    public string Artist { get; set; } = "Dynamic Island";
    public string SourceApp { get; set; } = "";
    public bool IsPlaying { get; set; }
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public double Progress => DurationSeconds > 0.5 ? Math.Clamp(PositionSeconds / DurationSeconds * 100.0, 0, 100) : 0;
    public BitmapSource? AlbumArt { get; set; }
    public Color AccentColor { get; set; } = Color.FromRgb(56, 189, 248);
    public double[] WaveformBars { get; set; } = new double[5] { 0.18, 0.28, 0.35, 0.22, 0.26 };
    public int SessionIndex { get; set; }
    public int SessionCount { get; set; }
}

public class MediaService : IDisposable
{
    private readonly DispatcherTimer _waveTimer;
    private GlobalSystemMediaTransportControlsSessionManager? _smtcManager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private readonly Random _random = new();
    private string _lastArtKey = "";
    private int _preferredSessionIndex;
    private bool _disposed;

    public MediaTrackInfo CurrentTrack { get; private set; } = new();
    public event Action<MediaTrackInfo>? TrackChanged;
    public event Action<double[]>? WaveformUpdated;

    private const byte VK_MEDIA_NEXT_TRACK = 0xB0;
    private const byte VK_MEDIA_PREV_TRACK = 0xB1;
    private const byte VK_MEDIA_PLAY_PAUSE = 0xB3;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    public MediaService()
    {
        _waveTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(95)
        };
        _waveTimer.Tick += (s, e) => AnimateWaveforms();
    }

    public async Task InitializeAsync()
    {
        try
        {
            _smtcManager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_smtcManager != null)
            {
                _smtcManager.CurrentSessionChanged += (sender, args) => _ = RefreshSessionAsync();
                _smtcManager.SessionsChanged += (sender, args) => _ = RefreshSessionAsync();
            }
        }
        catch { }

        await RefreshSessionAsync();
    }

    private void AttachSessionEvents(GlobalSystemMediaTransportControlsSession? next)
    {
        if (ReferenceEquals(_currentSession, next)) return;

        if (_currentSession != null)
        {
            try
            {
                _currentSession.MediaPropertiesChanged -= OnSessionPropsChanged;
                _currentSession.PlaybackInfoChanged -= OnSessionPlaybackChanged;
                _currentSession.TimelinePropertiesChanged -= OnSessionTimelineChanged;
            }
            catch { }
        }

        _currentSession = next;

        if (_currentSession != null)
        {
            try
            {
                _currentSession.MediaPropertiesChanged += OnSessionPropsChanged;
                _currentSession.PlaybackInfoChanged += OnSessionPlaybackChanged;
                _currentSession.TimelinePropertiesChanged += OnSessionTimelineChanged;
            }
            catch { }
        }
    }

    private void OnSessionPropsChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
        => _ = RefreshSessionAsync();

    private void OnSessionPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
        => _ = RefreshSessionAsync();

    private void OnSessionTimelineChanged(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e)
        => _ = RefreshTimelineOnlyAsync();

    public async Task RefreshTimelineOnlyAsync()
    {
        try
        {
            if (_currentSession == null) return;
            var tl = _currentSession.GetTimelineProperties();
            if (tl != null)
            {
                CurrentTrack.PositionSeconds = Math.Max(0, tl.Position.TotalSeconds);
                CurrentTrack.DurationSeconds = Math.Max(0, tl.EndTime.TotalSeconds);
                TrackChanged?.Invoke(CurrentTrack);
            }
        }
        catch { }
        await Task.CompletedTask;
    }

    public async Task RefreshSessionAsync()
    {
        if (_disposed) return;
        try
        {
            if (_smtcManager != null)
            {
                var sessions = _smtcManager.GetSessions();
                CurrentTrack.SessionCount = sessions?.Count ?? 0;

                GlobalSystemMediaTransportControlsSession? target = null;
                if (sessions != null && sessions.Count > 0)
                {
                    if (_preferredSessionIndex >= 0 && _preferredSessionIndex < sessions.Count)
                    {
                        target = sessions[_preferredSessionIndex];
                    }
                    else
                    {
                        target = _smtcManager.GetCurrentSession() ?? sessions[0];
                        _preferredSessionIndex = 0;
                    }
                    CurrentTrack.SessionIndex = _preferredSessionIndex;
                }
                else
                {
                    target = _smtcManager.GetCurrentSession();
                    CurrentTrack.SessionIndex = 0;
                }

                AttachSessionEvents(target);

                if (_currentSession != null)
                {
                    var mediaProperties = await _currentSession.TryGetMediaPropertiesAsync();
                    var playbackInfo = _currentSession.GetPlaybackInfo();
                    var timeline = _currentSession.GetTimelineProperties();

                    bool isPlaying = playbackInfo?.PlaybackStatus ==
                        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

                    CurrentTrack.HasSession = true;
                    CurrentTrack.IsPlaying = isPlaying;
                    CurrentTrack.SourceApp = PrettifySourceApp(_currentSession.SourceAppUserModelId);

                    if (timeline != null)
                    {
                        CurrentTrack.PositionSeconds = Math.Max(0, timeline.Position.TotalSeconds);
                        CurrentTrack.DurationSeconds = Math.Max(0, timeline.EndTime.TotalSeconds);
                    }

                    if (mediaProperties != null)
                    {
                        string title = string.IsNullOrWhiteSpace(mediaProperties.Title) ? "Active Media" : mediaProperties.Title;
                        string artist = string.IsNullOrWhiteSpace(mediaProperties.Artist)
                            ? (string.IsNullOrWhiteSpace(CurrentTrack.SourceApp) ? "Windows Audio" : CurrentTrack.SourceApp)
                            : mediaProperties.Artist;

                        CurrentTrack.Title = title;
                        CurrentTrack.Artist = artist;

                        string artKey = $"{title}|{artist}|{CurrentTrack.SourceApp}";
                        if (artKey != _lastArtKey)
                        {
                            _lastArtKey = artKey;
                            var (bmp, accent) = await DecodeThumbnailAndAccentAsync(mediaProperties.Thumbnail);
                            CurrentTrack.AlbumArt = bmp;
                            CurrentTrack.AccentColor = accent;
                        }
                    }

                    SyncWaveTimerState(isPlaying);
                    TrackChanged?.Invoke(CurrentTrack);
                    return;
                }
            }
        }
        catch { }

        AttachSessionEvents(null);
        CurrentTrack.HasSession = false;
        CurrentTrack.IsPlaying = false;
        CurrentTrack.Title = "Ready to Play";
        CurrentTrack.Artist = "Dynamic Island";
        CurrentTrack.PositionSeconds = 0;
        CurrentTrack.DurationSeconds = 0;
        CurrentTrack.AlbumArt = null;
        CurrentTrack.AccentColor = Color.FromRgb(56, 189, 248);
        SyncWaveTimerState(false);
        TrackChanged?.Invoke(CurrentTrack);
    }

    private void SyncWaveTimerState(bool isPlaying)
    {
        if (isPlaying)
        {
            if (!_waveTimer.IsEnabled) _waveTimer.Start();
        }
        else
        {
            if (_waveTimer.IsEnabled) _waveTimer.Stop();
            for (int i = 0; i < CurrentTrack.WaveformBars.Length; i++)
                CurrentTrack.WaveformBars[i] = 0.16;
            WaveformUpdated?.Invoke(CurrentTrack.WaveformBars);
        }
    }

    private void AnimateWaveforms()
    {
        if (!CurrentTrack.IsPlaying)
        {
            SyncWaveTimerState(false);
            return;
        }

        for (int i = 0; i < CurrentTrack.WaveformBars.Length; i++)
        {
            double target = 0.22 + (_random.NextDouble() * 0.78);
            CurrentTrack.WaveformBars[i] = CurrentTrack.WaveformBars[i] * 0.45 + target * 0.55;
        }

        if (CurrentTrack.DurationSeconds > 0.5)
        {
            CurrentTrack.PositionSeconds = Math.Min(CurrentTrack.DurationSeconds, CurrentTrack.PositionSeconds + 0.095);
        }

        WaveformUpdated?.Invoke(CurrentTrack.WaveformBars);
    }

    private static async Task<(BitmapSource?, Color)> DecodeThumbnailAndAccentAsync(IRandomAccessStreamReference? thumbRef)
    {
        Color defaultAccent = Color.FromRgb(56, 189, 248);
        if (thumbRef == null) return (null, defaultAccent);

        try
        {
            using var stream = await thumbRef.OpenReadAsync();
            if (stream == null || stream.Size == 0 || stream.Size > 8 * 1024 * 1024)
                return (null, defaultAccent);

            using var mem = new MemoryStream((int)stream.Size);
            using (var netStream = stream.AsStreamForRead())
            {
                await netStream.CopyToAsync(mem);
            }
            mem.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 128;
            bmp.StreamSource = mem;
            bmp.EndInit();
            bmp.Freeze();

            Color accent = ExtractVibrantAccent(bmp, defaultAccent);
            return (bmp, accent);
        }
        catch
        {
            return (null, defaultAccent);
        }
    }

    private static Color ExtractVibrantAccent(BitmapSource bmp, Color fallback)
    {
        try
        {
            var formatted = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int w = formatted.PixelWidth;
            int h = formatted.PixelHeight;
            if (w <= 0 || h <= 0) return fallback;

            int stride = w * 4;
            byte[] pixels = new byte[stride * h];
            formatted.CopyPixels(pixels, stride, 0);

            double rSum = 0, gSum = 0, bSum = 0, weightSum = 0;
            int stepY = Math.Max(1, h / 16);
            int stepX = Math.Max(1, w / 16);

            for (int y = 0; y < h; y += stepY)
            {
                int row = y * stride;
                for (int x = 0; x < w; x += stepX)
                {
                    int idx = row + x * 4;
                    byte b = pixels[idx];
                    byte g = pixels[idx + 1];
                    byte r = pixels[idx + 2];
                    byte a = pixels[idx + 3];
                    if (a < 180) continue;

                    int max = Math.Max(r, Math.Max(g, b));
                    int min = Math.Min(r, Math.Min(g, b));
                    if (max < 45) continue;

                    double sat = max > 0 ? (double)(max - min) / max : 0;
                    double weight = 0.15 + sat * sat * 4.0;
                    rSum += r * weight;
                    gSum += g * weight;
                    bSum += b * weight;
                    weightSum += weight;
                }
            }

            if (weightSum > 0.01)
            {
                byte rr = (byte)Math.Clamp(rSum / weightSum, 50, 245);
                byte gg = (byte)Math.Clamp(gSum / weightSum, 50, 245);
                byte bb = (byte)Math.Clamp(bSum / weightSum, 50, 245);
                return Color.FromRgb(rr, gg, bb);
            }
        }
        catch { }

        return fallback;
    }

    private static string PrettifySourceApp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string l = raw.ToLowerInvariant();
        if (l.Contains("spotify")) return "Spotify";
        if (l.Contains("chrome")) return "Chrome";
        if (l.Contains("msedge") || l.Contains("edge")) return "Edge";
        if (l.Contains("firefox")) return "Firefox";
        if (l.Contains("brave")) return "Brave";
        if (l.Contains("coccoc")) return "Cốc Cốc";
        if (l.Contains("vlc")) return "VLC";
        if (l.Contains("applemusic")) return "Apple Music";
        return Path.GetFileNameWithoutExtension(raw);
    }

    public async Task SeekToFractionAsync(double fraction)
    {
        try
        {
            if (_currentSession != null && CurrentTrack.DurationSeconds > 0.5)
            {
                double targetSec = Math.Clamp(fraction, 0.0, 1.0) * CurrentTrack.DurationSeconds;
                long ticks = TimeSpan.FromSeconds(targetSec).Ticks;
                await _currentSession.TryChangePlaybackPositionAsync(ticks);
                CurrentTrack.PositionSeconds = targetSec;
                TrackChanged?.Invoke(CurrentTrack);
            }
        }
        catch { }
    }

    public async Task SwitchSessionAsync(int delta = 1)
    {
        try
        {
            if (_smtcManager == null) return;
            var sessions = _smtcManager.GetSessions();
            if (sessions == null || sessions.Count <= 1) return;
            _preferredSessionIndex = (_preferredSessionIndex + delta + sessions.Count) % sessions.Count;
            await RefreshSessionAsync();
        }
        catch { }
    }

    public async Task PlayPauseAsync()
    {
        try
        {
            if (_currentSession != null)
            {
                await _currentSession.TryTogglePlayPauseAsync();
                await RefreshSessionAsync();
                return;
            }
        }
        catch { }

        keybd_event(VK_MEDIA_PLAY_PAUSE, 0, 0, UIntPtr.Zero);
        keybd_event(VK_MEDIA_PLAY_PAUSE, 0, 2, UIntPtr.Zero);
        CurrentTrack.IsPlaying = !CurrentTrack.IsPlaying;
        SyncWaveTimerState(CurrentTrack.IsPlaying);
        TrackChanged?.Invoke(CurrentTrack);
    }

    public async Task NextAsync()
    {
        try
        {
            if (_currentSession != null)
            {
                await _currentSession.TrySkipNextAsync();
                return;
            }
        }
        catch { }

        keybd_event(VK_MEDIA_NEXT_TRACK, 0, 0, UIntPtr.Zero);
        keybd_event(VK_MEDIA_NEXT_TRACK, 0, 2, UIntPtr.Zero);
    }

    public async Task PreviousAsync()
    {
        try
        {
            if (_currentSession != null)
            {
                await _currentSession.TrySkipPreviousAsync();
                return;
            }
        }
        catch { }

        keybd_event(VK_MEDIA_PREV_TRACK, 0, 0, UIntPtr.Zero);
        keybd_event(VK_MEDIA_PREV_TRACK, 0, 2, UIntPtr.Zero);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _waveTimer.Stop();
        AttachSessionEvents(null);
    }
}
