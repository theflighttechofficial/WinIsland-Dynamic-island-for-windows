using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using WinIsland.Core;

namespace WinIsland.Services
{
    /// <summary>
    /// Now Playing via the Windows System Media Transport Controls (works with Spotify, browsers,
    /// Media Player, VLC 4, etc. — anything that shows in the Windows media flyout).
    /// All public members are used on the UI thread.
    /// </summary>
    public sealed class MediaService : IDisposable
    {
        private readonly Dispatcher _ui;
        private GlobalSystemMediaTransportControlsSessionManager _manager;
        private GlobalSystemMediaTransportControlsSession _session;
        private DateTimeOffset _positionStamp = DateTimeOffset.Now;
        private TimeSpan _position;
        private string _lastTrackKey;
        private int _refreshVersion;

        public event Action Changed;
        public event Action TrackChanged;

        public bool HasSession => _session != null && !string.IsNullOrEmpty(Title);
        public bool IsPlaying { get; private set; }
        public string Title { get; private set; }
        public string Artist { get; private set; }
        public string Album { get; private set; }
        public string SourceApp { get; private set; }
        public BitmapSource Art { get; private set; }
        public Color? ArtColor { get; private set; }
        public Color[] ArtPalette { get; private set; }
        public TimeSpan Duration { get; private set; }
        public DateTime LastActiveUtc { get; private set; } = DateTime.MinValue;
        public bool CanSeek { get; private set; }

        public TimeSpan Position
        {
            get
            {
                var p = _position;
                if (IsPlaying) p += DateTimeOffset.Now - _positionStamp;
                if (Duration > TimeSpan.Zero && p > Duration) p = Duration;
                return p < TimeSpan.Zero ? TimeSpan.Zero : p;
            }
        }

        public MediaService(Dispatcher ui) { _ui = ui; }

        public async Task InitAsync()
        {
            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                _manager.CurrentSessionChanged += (s, e) => _ui.InvokeAsync(() => Bind(_manager.GetCurrentSession()));
                _manager.SessionsChanged += (s, e) => _ui.InvokeAsync(() =>
                {
                    if (_session == null) Bind(_manager.GetCurrentSession());
                });
                Bind(_manager.GetCurrentSession());
            }
            catch (Exception ex)
            {
                AppPaths.Log("Media session manager unavailable: " + ex.Message);
            }
        }

        private void Bind(GlobalSystemMediaTransportControlsSession session)
        {
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnPropsChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }

            _session = session;
            if (_session == null)
            {
                Title = Artist = Album = SourceApp = null;
                Art = null;
                ArtColor = null;
                IsPlaying = false;
                Changed?.Invoke();
                return;
            }

            _session.MediaPropertiesChanged += OnPropsChanged;
            _session.PlaybackInfoChanged += OnPlaybackChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
            SourceApp = PrettyAppName(_session.SourceAppUserModelId);
            ReadPlayback();
            ReadTimeline();
            _ = RefreshPropertiesAsync();
        }

        private void OnPropsChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
            => _ui.InvokeAsync(() => { if (s == _session) _ = RefreshPropertiesAsync(); });

        private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
            => _ui.InvokeAsync(() => { if (s == _session) { ReadPlayback(); Changed?.Invoke(); } });

        private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e)
            => _ui.InvokeAsync(() => { if (s == _session) { ReadTimeline(); Changed?.Invoke(); } });

        private void ReadPlayback()
        {
            try
            {
                var info = _session?.GetPlaybackInfo();
                bool wasPlaying = IsPlaying;
                var keepPosition = Position;
                IsPlaying = info != null && info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                CanSeek = info?.Controls?.IsPlaybackPositionEnabled ?? false;
                if (wasPlaying != IsPlaying)
                {
                    // freeze/unfreeze the interpolated position at the moment the state flips
                    _position = keepPosition;
                    _positionStamp = DateTimeOffset.Now;
                }
                if (IsPlaying || wasPlaying) LastActiveUtc = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                AppPaths.Log("Playback read failed: " + ex.Message);
            }
        }

        private void ReadTimeline()
        {
            try
            {
                var tl = _session?.GetTimelineProperties();
                if (tl == null) return;
                Duration = tl.EndTime - tl.StartTime;
                _position = tl.Position;
                _positionStamp = tl.LastUpdatedTime;
                var now = DateTimeOffset.Now;
                // Some players never update LastUpdatedTime; fall back to "now".
                if (_positionStamp > now || now - _positionStamp > TimeSpan.FromHours(6)) _positionStamp = now;
            }
            catch (Exception ex)
            {
                AppPaths.Log("Timeline read failed: " + ex.Message);
            }
        }

        private async Task RefreshPropertiesAsync()
        {
            var session = _session;
            if (session == null) return;
            int version = ++_refreshVersion;
            try
            {
                var props = await session.TryGetMediaPropertiesAsync();
                if (version != _refreshVersion || session != _session || props == null) return;

                Title = props.Title;
                Artist = string.IsNullOrWhiteSpace(props.Artist) ? props.AlbumArtist : props.Artist;
                Album = props.AlbumTitle;

                BitmapSource art = null;
                if (props.Thumbnail != null)
                {
                    try
                    {
                        using (var ras = await props.Thumbnail.OpenReadAsync())
                        using (var stream = ras.AsStreamForRead())
                        {
                            var ms = new MemoryStream();
                            await stream.CopyToAsync(ms);
                            ms.Position = 0;
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = 240;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                            art = bmp;
                        }
                    }
                    catch (Exception ex)
                    {
                        AppPaths.Log("Album art failed: " + ex.Message);
                    }
                }

                if (version != _refreshVersion) return;
                Art = art;
                ArtColor = art != null ? ColorTools.Dominant(art) : (Color?)null;
                ArtPalette = art != null ? ColorTools.Palette(art) : null;
                ReadPlayback();

                var key = (Title ?? "") + "|" + (Artist ?? "");
                bool newTrack = key != _lastTrackKey && !string.IsNullOrEmpty(Title);
                bool first = _lastTrackKey == null;
                _lastTrackKey = key;
                Changed?.Invoke();
                if (newTrack && !first) TrackChanged?.Invoke();
            }
            catch (Exception ex)
            {
                AppPaths.Log("Media properties failed: " + ex.Message);
            }
        }

        public async void PlayPause()
        {
            try { if (_session != null) await _session.TryTogglePlayPauseAsync(); } catch { }
        }

        public async void Next()
        {
            try { if (_session != null) await _session.TrySkipNextAsync(); } catch { }
        }

        public async void Previous()
        {
            try { if (_session != null) await _session.TrySkipPreviousAsync(); } catch { }
        }

        public async void Seek(TimeSpan position)
        {
            try
            {
                if (_session == null) return;
                _position = position;
                _positionStamp = DateTimeOffset.Now;
                await _session.TryChangePlaybackPositionAsync(position.Ticks);
            }
            catch { }
        }

        private static string PrettyAppName(string aumid)
        {
            if (string.IsNullOrWhiteSpace(aumid)) return "";
            string s = aumid;
            int bang = s.IndexOf('!');
            if (bang > 0) s = s.Substring(bang + 1);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            int us = s.IndexOf('_');
            if (us > 0) s = s.Substring(0, us);
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && dot < s.Length - 1) s = s.Substring(dot + 1);

            switch (s.ToLowerInvariant())
            {
                case "chrome": return "Chrome";
                case "msedge": return "Edge";
                case "firefox": return "Firefox";
                case "spotify": return "Spotify";
                case "zunemusic": return "Media Player";
                case "zunevideo": return "Movies & TV";
                case "vlc": return "VLC";
                case "brave": return "Brave";
                case "opera": return "Opera";
            }
            if (s.Length > 16 && !s.Contains(" ")) return "Media";
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
        }

        public void Dispose()
        {
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnPropsChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }
        }
    }

    internal static class ColorTools
    {
        /// <summary>Up to three vivid, distinct colours from an image (for the music glow).</summary>
        public static Color[] Palette(BitmapSource source)
        {
            try
            {
                var small = new TransformedBitmap(source, new ScaleTransform(32.0 / source.PixelWidth, 32.0 / source.PixelHeight));
                var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight;
                var px = new byte[w * h * 4];
                bgra.CopyPixels(px, w * 4, 0);

                const int buckets = 12;
                var weight = new double[buckets];
                var r = new double[buckets]; var g = new double[buckets]; var b = new double[buckets];
                for (int i = 0; i < px.Length; i += 4)
                {
                    double bb = px[i] / 255.0, gg = px[i + 1] / 255.0, rr = px[i + 2] / 255.0;
                    double max = Math.Max(rr, Math.Max(gg, bb)), min = Math.Min(rr, Math.Min(gg, bb));
                    double d = max - min;
                    if (max < 0.12 || d < 0.08) continue; // skip near-black / grey
                    double hue;
                    if (max == rr) hue = ((gg - bb) / d + 6) % 6;
                    else if (max == gg) hue = (bb - rr) / d + 2;
                    else hue = (rr - gg) / d + 4;
                    int k = Math.Min(buckets - 1, (int)(hue / 6 * buckets));
                    double wgt = (d / max) * max;
                    weight[k] += wgt; r[k] += rr * wgt; g[k] += gg * wgt; b[k] += bb * wgt;
                }

                var order = new int[buckets];
                for (int i = 0; i < buckets; i++) order[i] = i;
                Array.Sort(order, (x, y) => weight[y].CompareTo(weight[x]));
                var colors = new System.Collections.Generic.List<Color>();
                foreach (var k in order)
                {
                    if (weight[k] <= 0 || colors.Count == 3) break;
                    double rr = r[k] / weight[k], gg = g[k] / weight[k], bb = b[k] / weight[k];
                    double m = Math.Max(rr, Math.Max(gg, bb));
                    double lift = m > 0 ? Math.Max(1, 0.95 / m) : 1; // bright, glowing versions
                    colors.Add(Color.FromRgb((byte)Math.Min(255, rr * lift * 255), (byte)Math.Min(255, gg * lift * 255), (byte)Math.Min(255, bb * lift * 255)));
                }
                if (colors.Count == 0) return null;
                while (colors.Count < 3) colors.Add(colors[colors.Count - 1]);
                return colors.ToArray();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Picks a vivid representative color from an image (used to tint the visualizer).</summary>
        public static Color? Dominant(BitmapSource source)
        {
            try
            {
                var small = new TransformedBitmap(source, new ScaleTransform(24.0 / source.PixelWidth, 24.0 / source.PixelHeight));
                var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight;
                var px = new byte[w * h * 4];
                bgra.CopyPixels(px, w * 4, 0);

                double r = 0, g = 0, b = 0, total = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    double bb = px[i] / 255.0, gg = px[i + 1] / 255.0, rr = px[i + 2] / 255.0;
                    double max = Math.Max(rr, Math.Max(gg, bb)), min = Math.Min(rr, Math.Min(gg, bb));
                    double sat = max <= 0 ? 0 : (max - min) / max;
                    double weight = 0.05 + sat * sat * max; // prefer saturated, bright pixels
                    r += rr * weight; g += gg * weight; b += bb * weight; total += weight;
                }
                if (total <= 0) return null;
                r /= total; g /= total; b /= total;

                // lift dark colors so bars stay visible on black
                double m = Math.Max(r, Math.Max(g, b));
                if (m < 0.75 && m > 0.01)
                {
                    double k = 0.75 / m;
                    r = Math.Min(1, r * k); g = Math.Min(1, g * k); b = Math.Min(1, b * k);
                }
                return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
            }
            catch
            {
                return null;
            }
        }
    }
}
