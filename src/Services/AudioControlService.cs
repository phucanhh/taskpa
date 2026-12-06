using System;
using System.Runtime.InteropServices;
using Windows.Media.Devices;

namespace Taskpa.Services;

public sealed class AudioOutputDevice
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsDefault { get; init; }
}

public sealed class AudioControlService : IDisposable
{
    private readonly object _sync = new();
    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _device;
    private IAudioEndpointVolume? _endpointVolume;
    private VolumeCallback? _callback;
    private string _attachedDeviceId = "";
    private bool _disposed;

    public int VolumePercent { get; private set; } = 50;
    public bool IsMuted { get; private set; }

    public event Action<int, bool>? VolumeChanged;

    public void Start()
    {
        try
        {
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            MediaDevice.DefaultAudioRenderDeviceChanged += OnDefaultRenderDeviceChanged;
            AttachDefaultEndpoint();
        }
        catch { }
    }

    private void OnDefaultRenderDeviceChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs args)
    {
        if (_disposed || args.Role != AudioDeviceRole.Default) return;
        AttachDefaultEndpoint();
        VolumeChanged?.Invoke(VolumePercent, IsMuted);
    }

    private void AttachDefaultEndpoint()
    {
        lock (_sync)
        {
            try
            {
                DetachEndpointLocked();
                if (_enumerator == null) return;

                int hr = _enumerator.GetDefaultAudioEndpoint(0, 0, out _device);
                if (hr != 0 || _device == null)
                {
                    hr = _enumerator.GetDefaultAudioEndpoint(0, 1, out _device);
                    if (hr != 0 || _device == null) return;
                }

                try { _attachedDeviceId = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default) ?? ""; } catch { }

                Guid iid = typeof(IAudioEndpointVolume).GUID;
                hr = _device.Activate(ref iid, 23, IntPtr.Zero, out object volObj);
                if (hr != 0 || volObj is not IAudioEndpointVolume ep) return;

                _endpointVolume = ep;
                _callback = new VolumeCallback(this);
                _endpointVolume.RegisterControlChangeNotify(_callback);

                ReadCurrentVolumeLocked();
            }
            catch { }
        }
    }

    private void DetachEndpointLocked()
    {
        try
        {
            if (_endpointVolume != null && _callback != null)
            {
                _endpointVolume.UnregisterControlChangeNotify(_callback);
            }
        }
        catch { }
        _callback = null;
        if (_endpointVolume != null) { Marshal.ReleaseComObject(_endpointVolume); _endpointVolume = null; }
        if (_device != null) { Marshal.ReleaseComObject(_device); _device = null; }
    }

    public void ReadCurrentVolume()
    {
        lock (_sync)
        {
            try
            {
                string currentDefaultId = "";
                try { currentDefaultId = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default) ?? ""; } catch { }
                if (_endpointVolume == null || (!string.IsNullOrEmpty(currentDefaultId) && !string.Equals(currentDefaultId, _attachedDeviceId, StringComparison.OrdinalIgnoreCase)))
                {
                    AttachDefaultEndpoint();
                    return;
                }
                ReadCurrentVolumeLocked();
            }
            catch { }
        }
    }

    private void ReadCurrentVolumeLocked()
    {
        if (_endpointVolume == null) return;
        _endpointVolume.GetMasterVolumeLevelScalar(out float scalar);
        _endpointVolume.GetMute(out bool muted);
        VolumePercent = Math.Clamp((int)Math.Round(scalar * 100f), 0, 100);
        IsMuted = muted;
    }

    public void SetVolume(int percent)
    {
        int newVol;
        bool newMute;
        lock (_sync)
        {
            try
            {
                string currentDefaultId = "";
                try { currentDefaultId = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default) ?? ""; } catch { }
                if (_endpointVolume == null || (!string.IsNullOrEmpty(currentDefaultId) && !string.Equals(currentDefaultId, _attachedDeviceId, StringComparison.OrdinalIgnoreCase)))
                {
                    AttachDefaultEndpoint();
                }
                if (_endpointVolume == null) return;

                int clamped = Math.Clamp(percent, 0, 100);
                Guid ctx = Guid.Empty;
                _endpointVolume.SetMasterVolumeLevelScalar(clamped / 100f, ref ctx);
                if (IsMuted && clamped > 0)
                {
                    _endpointVolume.SetMute(false, ref ctx);
                    IsMuted = false;
                }
                VolumePercent = clamped;
                newVol = VolumePercent;
                newMute = IsMuted;
            }
            catch { return; }
        }
        VolumeChanged?.Invoke(newVol, newMute);
    }

    public void AdjustVolume(int delta)
    {
        ReadCurrentVolume();
        SetVolume(VolumePercent + delta);
    }

    public void ToggleMute()
    {
        int newVol;
        bool newMute;
        lock (_sync)
        {
            try
            {
                if (_endpointVolume == null) AttachDefaultEndpoint();
                if (_endpointVolume == null) return;

                ReadCurrentVolumeLocked();
                bool nextMute = !IsMuted;
                Guid ctx = Guid.Empty;
                _endpointVolume.SetMute(nextMute, ref ctx);
                IsMuted = nextMute;
                newVol = VolumePercent;
                newMute = IsMuted;
            }
            catch { return; }
        }
        VolumeChanged?.Invoke(newVol, newMute);
    }

    internal void NotifyFromCom(float scalar, bool muted)
    {
        VolumePercent = Math.Clamp((int)Math.Round(scalar * 100f), 0, 100);
        IsMuted = muted;
        VolumeChanged?.Invoke(VolumePercent, IsMuted);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { MediaDevice.DefaultAudioRenderDeviceChanged -= OnDefaultRenderDeviceChanged; } catch { }
        lock (_sync)
        {
            DetachEndpointLocked();
            if (_enumerator != null)
            {
                Marshal.ReleaseComObject(_enumerator);
                _enumerator = null;
            }
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr pNotifyData);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIO_VOLUME_NOTIFICATION_DATA
    {
        public Guid guidEventContext;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bMuted;
        public float fMasterVolume;
        public uint nChannels;
        public float afChannelVolumes;
    }

    private sealed class VolumeCallback : IAudioEndpointVolumeCallback
    {
        private readonly AudioControlService _owner;
        public VolumeCallback(AudioControlService owner) => _owner = owner;

        public int OnNotify(IntPtr pNotifyData)
        {
            try
            {
                var data = Marshal.PtrToStructure<AUDIO_VOLUME_NOTIFICATION_DATA>(pNotifyData);
                _owner.NotifyFromCom(data.fMasterVolume, data.bMuted);
            }
            catch { }
            return 0;
        }
    }
}
