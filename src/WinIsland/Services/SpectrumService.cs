using System;
using System.Runtime.InteropServices;
using System.Threading;
using WinIsland.Core;

namespace WinIsland.Services
{
    #region WASAPI loopback interop

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    #endregion

    /// <summary>
    /// Real-time spectrum of whatever Windows is playing (WASAPI loopback + FFT). Drives the music visualizer,
    /// the colour "dance" glow and beat detection. Runs on its own MTA thread; results are read lock-free.
    /// </summary>
    public sealed class SpectrumService : IDisposable
    {
        public const int BandCount = 5;
        private const int FftSize = 1024;
        private const int AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        private const int AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
        private static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        private static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

        // band edges in Hz: sub/bass, low-mid, mid, presence, air
        private static readonly double[] Edges = { 30, 140, 400, 1400, 4500, 14000 };

        private Thread _thread;
        private volatile bool _running;
        private readonly float[] _ring = new float[FftSize];
        private int _ringPos;
        private readonly double[] _bands = new double[BandCount];
        private readonly double[] _peaks = { 0.02, 0.02, 0.02, 0.02, 0.02 };
        private double _energy;
        private double _bassAverage;
        private long _lastDataTicks;
        private long _lastBeatTicks;
        private int _beatCounter;

        /// <summary>True when audio arrived in the last half second.</summary>
        public bool HasSignal => DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastDataTicks) < TimeSpan.TicksPerMillisecond * 500;
        /// <summary>Overall loudness 0..1 (auto-gained).</summary>
        public double Energy => Volatile.Read(ref _energy);
        /// <summary>Increments on every detected beat (kick/bass onset).</summary>
        public int BeatCounter => Volatile.Read(ref _beatCounter);

        public void CopyBands(double[] target)
        {
            lock (_bands) Array.Copy(_bands, target, Math.Min(target.Length, BandCount));
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            if (_thread != null && _thread.IsAlive) return; // still winding down: it simply keeps going
            _thread = new Thread(Run) { IsBackground = true, Name = "WinIsland spectrum", Priority = ThreadPriority.AboveNormal };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
        }

        private void Run()
        {
            while (_running)
            {
                try
                {
                    Capture();
                }
                catch (Exception ex)
                {
                    AppPaths.Log("Spectrum capture restarted: " + ex.Message);
                }
                // device changed or failed: wait and re-open the (new) default device
                for (int i = 0; i < 10 && _running; i++) Thread.Sleep(100);
            }
        }

        private void Capture()
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            IMMDevice device = null;
            IAudioClient client = null;
            IAudioCaptureClient capture = null;
            IntPtr format = IntPtr.Zero;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(0 /* render */, 1 /* multimedia */, out device) != 0 || device == null) return;
                var iid = IID_IAudioClient;
                if (device.Activate(ref iid, 0x17, IntPtr.Zero, out var obj) != 0) return;
                client = (IAudioClient)obj;
                if (client.GetMixFormat(out format) != 0) return;
                var wf = Marshal.PtrToStructure<WaveFormatEx>(format);
                int channels = Math.Max(1, (int)wf.nChannels);
                int bits = wf.wBitsPerSample;
                double rate = wf.nSamplesPerSec > 0 ? wf.nSamplesPerSec : 48000;

                Check(client.Initialize(0 /* shared */, AUDCLNT_STREAMFLAGS_LOOPBACK, 200_0000 /* 200 ms */, 0, format, IntPtr.Zero));
                var iidCap = IID_IAudioCaptureClient;
                Check(client.GetService(ref iidCap, out var capObj));
                capture = (IAudioCaptureClient)capObj;
                Check(client.Start());

                var window = new double[FftSize];
                for (int i = 0; i < FftSize; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1)); // Hann
                var re = new double[FftSize];
                var im = new double[FftSize];
                long lastFft = 0;

                while (_running)
                {
                    Thread.Sleep(8);
                    int hr = capture.GetNextPacketSize(out uint packet);
                    if (hr != 0) Check(hr);
                    while (packet > 0)
                    {
                        Check(capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _));
                        bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                        for (int f = 0; f < frames; f++)
                        {
                            double sample = 0;
                            if (!silent)
                            {
                                for (int c = 0; c < channels; c++)
                                {
                                    int index = f * channels + c;
                                    if (bits == 32) sample += BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, index * 4));
                                    else if (bits == 16) sample += Marshal.ReadInt16(data, index * 2) / 32768.0;
                                }
                                sample /= channels;
                            }
                            _ring[_ringPos] = (float)sample;
                            _ringPos = (_ringPos + 1) % FftSize;
                        }
                        capture.ReleaseBuffer(frames);
                        if (!silent && frames > 0) Interlocked.Exchange(ref _lastDataTicks, DateTime.UtcNow.Ticks);
                        Check(capture.GetNextPacketSize(out packet));
                    }

                    long now = DateTime.UtcNow.Ticks;
                    if (now - lastFft < TimeSpan.TicksPerMillisecond * 16) continue;
                    lastFft = now;
                    Analyse(window, re, im, rate);
                }
                client.Stop();
            }
            finally
            {
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                if (capture != null) Marshal.ReleaseComObject(capture);
                if (client != null) Marshal.ReleaseComObject(client);
                if (device != null) Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(enumerator);
            }
        }

        private static void Check(int hr)
        {
            if (hr < 0) throw new COMException("WASAPI call failed", hr);
        }

        private void Analyse(double[] window, double[] re, double[] im, double rate)
        {
            if (!HasSignal)
            {
                lock (_bands) for (int b = 0; b < BandCount; b++) _bands[b] *= 0.85;
                Volatile.Write(ref _energy, _energy * 0.85);
                return;
            }

            int start = _ringPos;
            for (int i = 0; i < FftSize; i++)
            {
                re[i] = _ring[(start + i) % FftSize] * window[i];
                im[i] = 0;
            }
            Fft(re, im);

            double binHz = rate / FftSize;
            double total = 0;
            var raw = new double[BandCount];
            for (int b = 0; b < BandCount; b++)
            {
                int lo = Math.Max(1, (int)(Edges[b] / binHz));
                int hi = Math.Min(FftSize / 2 - 1, Math.Max(lo + 1, (int)(Edges[b + 1] / binHz)));
                double sum = 0;
                for (int k = lo; k <= hi; k++) sum += Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                raw[b] = sum / (hi - lo + 1);
                total += raw[b];
            }

            lock (_bands)
            {
                for (int b = 0; b < BandCount; b++)
                {
                    // automatic gain per band: slow-decaying peak, so quiet and loud songs both fill the bars
                    _peaks[b] = Math.Max(raw[b], Math.Max(0.004, _peaks[b] * 0.996));
                    double v = Math.Pow(raw[b] / _peaks[b], 0.8);
                    double smooth = v > _bands[b] ? 0.6 : 0.18; // fast attack, slow release
                    _bands[b] += (v - _bands[b]) * smooth;
                }
            }

            double e = 0;
            lock (_bands) for (int b = 0; b < BandCount; b++) e += _bands[b] * (b == 0 ? 0.35 : 0.1625);
            Volatile.Write(ref _energy, Math.Min(1, e));

            // Beat: bass onset clearly above its recent average.
            double bass = raw[0];
            _bassAverage = _bassAverage * 0.93 + bass * 0.07;
            long nowTicks = DateTime.UtcNow.Ticks;
            if (bass > _bassAverage * 1.45 && bass > _peaks[0] * 0.35 && nowTicks - _lastBeatTicks > TimeSpan.TicksPerMillisecond * 230)
            {
                _lastBeatTicks = nowTicks;
                Interlocked.Increment(ref _beatCounter);
            }
        }

        /// <summary>In-place iterative radix-2 FFT.</summary>
        private static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double angle = -2 * Math.PI / len;
                double wr = Math.Cos(angle), wi = Math.Sin(angle);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = a + len / 2;
                        double tr = re[b] * cr - im[b] * ci;
                        double ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti;
                        re[a] += tr; im[a] += ti;
                        double ncr = cr * wr - ci * wi;
                        ci = cr * wi + ci * wr;
                        cr = ncr;
                    }
                }
            }
        }

        public void Dispose() => Stop();
    }
}
