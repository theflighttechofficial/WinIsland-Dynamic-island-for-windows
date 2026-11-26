using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using WinIsland.Core;

namespace WinIsland.Services
{
    /// <summary>
    /// "Mirror": a live webcam preview in the island (check your hair before a call).
    /// Uses MediaCapture + MediaFrameReader; frames are copied into a WriteableBitmap on the UI thread.
    /// </summary>
    public sealed class CameraService
    {
        private readonly Dispatcher _ui;
        private MediaCapture _capture;
        private MediaFrameReader _reader;
        private WriteableBitmap _bitmap;
        private byte[] _buffer;
        private volatile bool _busy;

        public bool Running { get; private set; }
        public ImageSource Frame => _bitmap;
        public event Action FrameSourceChanged;
        public event Action<string> Failed;

        public CameraService(Dispatcher ui) { _ui = ui; }

        public async Task StartAsync()
        {
            if (Running) return;
            Running = true;
            try
            {
                _capture = new MediaCapture();
                await _capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    StreamingCaptureMode = StreamingCaptureMode.Video,
                    MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                    SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                });
                var source = _capture.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color);
                if (source == null) throw new InvalidOperationException("No colour camera found");
                _reader = await _capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
                _reader.FrameArrived += OnFrameArrived;
                await _reader.StartAsync();
            }
            catch (Exception ex)
            {
                AppPaths.Log("Camera failed: " + ex.Message);
                await StopAsync();
                Failed?.Invoke(ex is UnauthorizedAccessException
                    ? "Allow camera access for desktop apps in Windows Settings"
                    : "Camera unavailable");
            }
        }

        public async Task StopAsync()
        {
            Running = false;
            try
            {
                if (_reader != null)
                {
                    _reader.FrameArrived -= OnFrameArrived;
                    await _reader.StopAsync();
                    _reader.Dispose();
                }
            }
            catch { }
            try { _capture?.Dispose(); } catch { }
            _reader = null;
            _capture = null;
        }

        private void OnFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
        {
            if (_busy || !Running) return;
            _busy = true;
            try
            {
                using (var frame = sender.TryAcquireLatestFrame())
                {
                    var sb = frame?.VideoMediaFrame?.SoftwareBitmap;
                    if (sb == null) { _busy = false; return; }
                    using (var bgra = SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied))
                    {
                        int w = bgra.PixelWidth, h = bgra.PixelHeight;
                        int size = w * h * 4;
                        if (_buffer == null || _buffer.Length != size) _buffer = new byte[size];
                        bgra.CopyToBuffer(_buffer.AsBuffer());
                        var copy = _buffer;
                        _ui.InvokeAsync(() =>
                        {
                            try
                            {
                                bool fresh = _bitmap == null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h;
                                if (fresh) _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                                _bitmap.WritePixels(new System.Windows.Int32Rect(0, 0, w, h), copy, w * 4, 0);
                                if (fresh) FrameSourceChanged?.Invoke();
                            }
                            finally
                            {
                                _busy = false;
                            }
                        });
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("Camera frame failed: " + ex.Message);
            }
            _busy = false;
        }
    }
}
