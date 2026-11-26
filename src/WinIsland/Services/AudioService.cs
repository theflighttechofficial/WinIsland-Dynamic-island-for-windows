using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using WinIsland.Core;

namespace WinIsland.Services
{
    #region Core Audio COM interop

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        [PreserveSig] int GetVolumeStepInfo(out uint step, out uint stepCount);
        [PreserveSig] int VolumeStepUp(ref Guid context);
        [PreserveSig] int VolumeStepDown(ref Guid context);
        [PreserveSig] int QueryHardwareSupport(out uint mask);
        [PreserveSig] int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
        [PreserveSig] int GetMeteringChannelCount(out int count);
        [PreserveSig] int GetChannelsPeakValues(int count, IntPtr peaks);
        [PreserveSig] int QueryHardwareSupport(out int mask);
    }

    // Callback interfaces are implemented by managed objects, so they are not [ComImport].
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr notifyData);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey
    {
        public Guid fmtid;
        public int pid;
    }

    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMNotificationClient
    {
        void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int newState);
        void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        void OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string defaultDeviceId);
        void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AudioVolumeNotificationData
    {
        public Guid EventContext;
        public int Muted;
        public float MasterVolume;
        public uint Channels;
        public float FirstChannel;
    }

    #endregion

    /// <summary>Master volume, mute and output peak level of the default playback device.</summary>
    public sealed class AudioService : IDisposable
    {
        private const int CLSCTX_ALL = 0x17;
        private const int eRender = 0;
        private const int eMultimedia = 1;

        private static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        private static readonly Guid IID_IAudioMeterInformation = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");

        private readonly Dispatcher _ui;
        private readonly VolumeCallback _volumeCallback;
        private readonly DeviceCallback _deviceCallback;
        private Guid _context = Guid.NewGuid();
        private IMMDeviceEnumerator _enumerator;
        private IAudioEndpointVolume _volume;
        private IAudioMeterInformation _meter;
        private IAudioEndpointVolume _capVolume;
        private IAudioMeterInformation _capMeter;
        private const int eCapture = 1;
        private const int eCommunications = 2;
        private bool _lastMuted;
        private float _lastVolume = -1;

        /// <summary>(volume 0..1, muted). Raised on the UI thread for every change, including our own.</summary>
        public event Action<float, bool> VolumeChanged;
        /// <summary>Raised when the mute state flips.</summary>
        public event Action<bool> MuteChanged;

        public bool IsAvailable => _volume != null;

        public AudioService(Dispatcher ui)
        {
            _ui = ui;
            _volumeCallback = new VolumeCallback(this);
            _deviceCallback = new DeviceCallback(this);
        }

        public void Init()
        {
            try
            {
                _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                _enumerator.RegisterEndpointNotificationCallback(_deviceCallback);
                BindDefaultDevice();
                BindCaptureDevice();
            }
            catch (Exception ex)
            {
                AppPaths.Log("Core Audio unavailable: " + ex.Message);
            }
        }

        private void BindDefaultDevice()
        {
            try
            {
                if (_volume != null)
                {
                    try { _volume.UnregisterControlChangeNotify(_volumeCallback); } catch { }
                    Marshal.ReleaseComObject(_volume);
                    _volume = null;
                }
                if (_meter != null)
                {
                    Marshal.ReleaseComObject(_meter);
                    _meter = null;
                }

                if (_enumerator == null) return;
                if (_enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var device) != 0 || device == null) return;

                var iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var vol) == 0)
                {
                    _volume = (IAudioEndpointVolume)vol;
                    _volume.RegisterControlChangeNotify(_volumeCallback);
                    _volume.GetMute(out _lastMuted);
                    _volume.GetMasterVolumeLevelScalar(out _lastVolume);
                }

                var iidMeter = IID_IAudioMeterInformation;
                if (device.Activate(ref iidMeter, CLSCTX_ALL, IntPtr.Zero, out var meter) == 0)
                    _meter = (IAudioMeterInformation)meter;

                Marshal.ReleaseComObject(device);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Binding audio device failed: " + ex.Message);
            }
        }

        /// <summary>Default communications microphone (what calls use).</summary>
        private void BindCaptureDevice()
        {
            try
            {
                if (_capVolume != null) { Marshal.ReleaseComObject(_capVolume); _capVolume = null; }
                if (_capMeter != null) { Marshal.ReleaseComObject(_capMeter); _capMeter = null; }
                if (_enumerator == null) return;
                if (_enumerator.GetDefaultAudioEndpoint(eCapture, eCommunications, out var device) != 0 || device == null) return;

                var iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var vol) == 0) _capVolume = (IAudioEndpointVolume)vol;
                var iidMeter = IID_IAudioMeterInformation;
                if (device.Activate(ref iidMeter, CLSCTX_ALL, IntPtr.Zero, out var meter) == 0) _capMeter = (IAudioMeterInformation)meter;
                Marshal.ReleaseComObject(device);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Binding microphone failed: " + ex.Message);
            }
        }

        public bool CaptureAvailable => _capVolume != null;

        public bool CaptureMuted
        {
            get
            {
                try { if (_capVolume != null && _capVolume.GetMute(out var m) == 0) return m; } catch { }
                return false;
            }
            set
            {
                try { _capVolume?.SetMute(value, ref _context); } catch { }
            }
        }

        /// <summary>Microphone peak 0..1, or -1 when unavailable.</summary>
        public double CapturePeak
        {
            get
            {
                try { if (_capMeter != null && _capMeter.GetPeakValue(out var p) == 0) return p; } catch { }
                return -1;
            }
        }

        public float Volume
        {
            get
            {
                try { if (_volume != null && _volume.GetMasterVolumeLevelScalar(out var v) == 0) return v; } catch { }
                return 0;
            }
            set
            {
                try
                {
                    if (_volume == null) return;
                    float v = Math.Max(0f, Math.Min(1f, value));
                    _volume.SetMasterVolumeLevelScalar(v, ref _context);
                    if (v > 0 && Muted) _volume.SetMute(false, ref _context); // like phones: raising volume unmutes
                }
                catch { }
            }
        }

        public bool Muted
        {
            get
            {
                try { if (_volume != null && _volume.GetMute(out var m) == 0) return m; } catch { }
                return false;
            }
            set
            {
                try { _volume?.SetMute(value, ref _context); } catch { }
            }
        }

        /// <summary>Current output peak 0..1, or -1 when metering is unavailable.</summary>
        public double Peak
        {
            get
            {
                try { if (_meter != null && _meter.GetPeakValue(out var p) == 0) return p; } catch { }
                return -1;
            }
        }

        private void OnVolumeNotify(float volume, bool muted)
        {
            _ui.InvokeAsync(() =>
            {
                bool muteFlipped = muted != _lastMuted;
                bool volumeMoved = Math.Abs(volume - _lastVolume) > 0.0001f;
                _lastMuted = muted;
                _lastVolume = volume;
                if (muteFlipped) MuteChanged?.Invoke(muted);
                if (volumeMoved || muteFlipped) VolumeChanged?.Invoke(volume, muted);
            });
        }

        public void Dispose()
        {
            try
            {
                if (_volume != null) _volume.UnregisterControlChangeNotify(_volumeCallback);
                if (_enumerator != null) _enumerator.UnregisterEndpointNotificationCallback(_deviceCallback);
            }
            catch { }
        }

        [ComVisible(true)]
        private sealed class VolumeCallback : IAudioEndpointVolumeCallback
        {
            private readonly AudioService _owner;
            public VolumeCallback(AudioService owner) { _owner = owner; }

            public int OnNotify(IntPtr notifyData)
            {
                try
                {
                    var data = Marshal.PtrToStructure<AudioVolumeNotificationData>(notifyData);
                    _owner.OnVolumeNotify(data.MasterVolume, data.Muted != 0);
                }
                catch { }
                return 0;
            }
        }

        [ComVisible(true)]
        private sealed class DeviceCallback : IMMNotificationClient
        {
            private readonly AudioService _owner;
            public DeviceCallback(AudioService owner) { _owner = owner; }

            public void OnDeviceStateChanged(string deviceId, int newState) { }
            public void OnDeviceAdded(string deviceId) { }
            public void OnDeviceRemoved(string deviceId) { }
            public void OnPropertyValueChanged(string deviceId, PropertyKey key) { }

            public void OnDefaultDeviceChanged(int flow, int role, string defaultDeviceId)
            {
                if (flow == eRender && role == eMultimedia)
                    _owner._ui.InvokeAsync(() => _owner.BindDefaultDevice());
                else if (flow == eCapture && role == eCommunications)
                    _owner._ui.InvokeAsync(() => _owner.BindCaptureDevice());
            }
        }
    }
}
