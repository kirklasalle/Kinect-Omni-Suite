using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KinectCore.Models;
using Microsoft.Kinect;
using Microsoft.Kinect.Toolkit.BackgroundRemoval;

namespace KinectCore.Services
{
    /// <summary>
    /// Workspace 4 backend: depth-keyed Green-Screen Studio wrapping BackgroundRemovedColorStream
    /// with dynamic Color/Depth format matching (fixes 640x480 vs 320x240 silent crash),
    /// instant Live Depth-Range Foreground Fallback when no skeleton is locked yet,
    /// alpha-feather edge smoothing (Risk Register #17), and backdrop compositing.
    /// </summary>
    public sealed class BackgroundRemovalService : IDisposable
    {
        private readonly object syncLock = new object();
        private BackgroundRemovedColorStream bgStream;
        private KinectSensor attachedSensor;
        private ColorImageFormat enabledColorFormat = ColorImageFormat.Undefined;
        private DepthImageFormat enabledDepthFormat = DepthImageFormat.Undefined;
        private bool bgStreamUsable;
        private int trackedSkeletonId;
        private byte[] matteBuffer;
        private byte[] compositedBuffer;
        private byte[] fallbackColorBuffer;
        private DepthImagePixel[] fallbackDepthPixels;
        private ColorImagePoint[] fallbackMappedPoints;
        private Skeleton[] skeletons;
        private long lastErrorLogUtcTicks;
        private bool fallbackActiveLogged;

        public event EventHandler<MatteFrameData> MatteFrameReady;

        public GreenScreenBackdrop Backdrop { get; set; } = GreenScreenBackdrop.ChromaGreen;
        public double EdgeFeatherStrength { get; set; } = 0.35;
        public int FallbackMaxDepthMm { get; set; } = 2200;
        public bool IsEnabled { get; private set; }
        public ColorImageFormat EnabledColorFormat => this.enabledColorFormat;
        public DepthImageFormat EnabledDepthFormat => this.enabledDepthFormat;

        public void Attach(KinectSensor sensor)
        {
            this.Detach();
            if (sensor == null) return;

            lock (this.syncLock)
            {
                this.attachedSensor = sensor;
                this.IsEnabled = true;
                this.fallbackActiveLogged = false;
                this.TryEnableBgStreamUnsafe(sensor, sensor.ColorStream.Format, sensor.DepthStream.Format);
            }
        }

        private void TryEnableBgStreamUnsafe(KinectSensor sensor, ColorImageFormat colorFmt, DepthImageFormat depthFmt)
        {
            if (sensor == null) return;

            // Active IR is incompatible with RGB BackgroundRemovedColorStream — use fallback cleanly.
            if (colorFmt == ColorImageFormat.Undefined || depthFmt == DepthImageFormat.Undefined ||
                colorFmt == ColorImageFormat.InfraredResolution640x480Fps30)
            {
                this.bgStreamUsable = false;
                return;
            }

            if (this.bgStream != null && this.bgStreamUsable &&
                this.enabledColorFormat == colorFmt && this.enabledDepthFormat == depthFmt)
            {
                return;
            }

            if (this.bgStream != null)
            {
                try
                {
                    this.bgStream.BackgroundRemovedFrameReady -= this.OnBackgroundRemovedFrameReady;
                    this.bgStream.Dispose();
                }
                catch { }
                this.bgStream = null;
            }

            try
            {
                this.bgStream = new BackgroundRemovedColorStream(sensor);
                this.bgStream.Enable(colorFmt, depthFmt);
                this.bgStream.BackgroundRemovedFrameReady += this.OnBackgroundRemovedFrameReady;
                this.enabledColorFormat = colorFmt;
                this.enabledDepthFormat = depthFmt;
                this.bgStreamUsable = true;
                this.trackedSkeletonId = 0;
                DiagnosticTraceLogger.Instance.WriteStateTransition("MATTE", "OFF", "BGSTREAM",
                    string.Format("Enabled BackgroundRemovedColorStream ({0} + {1})", colorFmt, depthFmt));
            }
            catch (Exception ex)
            {
                this.bgStreamUsable = false;
                this.enabledColorFormat = ColorImageFormat.Undefined;
                this.enabledDepthFormat = DepthImageFormat.Undefined;
                DiagnosticTraceLogger.Instance.LogException("MATTE",
                    string.Format("BackgroundRemovedColorStream.Enable({0}, {1}) rejected — routing to live depth-range fallback", colorFmt, depthFmt), ex);
            }
        }

        public void Detach()
        {
            lock (this.syncLock)
            {
                if (this.bgStream != null)
                {
                    try
                    {
                        this.bgStream.BackgroundRemovedFrameReady -= this.OnBackgroundRemovedFrameReady;
                        this.bgStream.Dispose();
                    }
                    catch { }
                    this.bgStream = null;
                }
                this.attachedSensor = null;
                this.trackedSkeletonId = 0;
                this.bgStreamUsable = false;
                this.enabledColorFormat = ColorImageFormat.Undefined;
                this.enabledDepthFormat = DepthImageFormat.Undefined;
                this.fallbackActiveLogged = false;
                this.IsEnabled = false;
            }
        }

        public void ProcessLive(KinectSensor sensor, DepthImageFrame depthFrame, ColorImageFrame colorFrame, SkeletonFrame skeletonFrame)
        {
            if (sensor == null || !this.IsEnabled) return;

            bool useFallback = false;
            int currentTrackedId = 0;

            lock (this.syncLock)
            {
                ColorImageFormat cFmt = colorFrame != null ? colorFrame.Format : sensor.ColorStream.Format;
                DepthImageFormat dFmt = depthFrame != null ? depthFrame.Format : sensor.DepthStream.Format;

                if (cFmt != this.enabledColorFormat || dFmt != this.enabledDepthFormat)
                {
                    this.TryEnableBgStreamUnsafe(sensor, cFmt, dFmt);
                }

                try
                {
                    if (this.bgStreamUsable && this.bgStream != null)
                    {
                        if (depthFrame != null)
                        {
                            this.bgStream.ProcessDepth(depthFrame.GetRawPixelData(), depthFrame.Timestamp);
                        }
                        if (colorFrame != null && colorFrame.Format != ColorImageFormat.InfraredResolution640x480Fps30)
                        {
                            this.bgStream.ProcessColor(colorFrame.GetRawPixelData(), colorFrame.Timestamp);
                        }
                        if (skeletonFrame != null)
                        {
                            if (this.skeletons == null || this.skeletons.Length != skeletonFrame.SkeletonArrayLength)
                            {
                                this.skeletons = new Skeleton[skeletonFrame.SkeletonArrayLength];
                            }
                            skeletonFrame.CopySkeletonDataTo(this.skeletons);
                            this.bgStream.ProcessSkeleton(this.skeletons, skeletonFrame.Timestamp);

                            // Sticky single-user player selection (Risk Register #17), properly reset when user leaves!
                            int nearestId = 0;
                            float nearestZ = float.MaxValue;
                            bool currentVisible = false;
                            foreach (Skeleton sk in this.skeletons)
                            {
                                if (sk == null || sk.TrackingState != SkeletonTrackingState.Tracked) continue;
                                if (sk.TrackingId == this.trackedSkeletonId && this.trackedSkeletonId != 0)
                                {
                                    currentVisible = true;
                                    break;
                                }
                                if (sk.Position.Z < nearestZ)
                                {
                                    nearestZ = sk.Position.Z;
                                    nearestId = sk.TrackingId;
                                }
                            }

                            if (!currentVisible)
                            {
                                if (nearestId != 0)
                                {
                                    this.bgStream.SetTrackedPlayer(nearestId);
                                    this.trackedSkeletonId = nearestId;
                                    this.fallbackActiveLogged = false;
                                    DiagnosticTraceLogger.Instance.WriteStateTransition("MATTE", "SEARCHING", "PLAYER #" + nearestId);
                                }
                                else if (this.trackedSkeletonId != 0)
                                {
                                    DiagnosticTraceLogger.Instance.WriteStateTransition("MATTE", "PLAYER #" + this.trackedSkeletonId, "LOST");
                                    this.trackedSkeletonId = 0;
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    this.LogRateLimitedException("ProcessLive BackgroundRemoval error", ex);
                    this.bgStreamUsable = false;
                }

                currentTrackedId = this.trackedSkeletonId;
                useFallback = !this.bgStreamUsable || currentTrackedId == 0;
            }

            // Instant Live Depth-Range Foreground Cutout whenever no skeleton is locked yet (or IR / fallback active)
            if (useFallback && colorFrame != null && depthFrame != null)
            {
                this.EmitLiveDepthRangeFallback(sensor, colorFrame, depthFrame);
            }
        }

        private void EmitLiveDepthRangeFallback(KinectSensor sensor, ColorImageFrame colorFrame, DepthImageFrame depthFrame)
        {
            if (colorFrame.Format == ColorImageFormat.InfraredResolution640x480Fps30) return;

            try
            {
                int cw = colorFrame.Width;
                int ch = colorFrame.Height;
                int dw = depthFrame.Width;
                int dh = depthFrame.Height;
                int dCount = dw * dh;

                this.EnsureBuffers(cw, ch);
                if (this.fallbackColorBuffer == null || this.fallbackColorBuffer.Length != colorFrame.PixelDataLength)
                {
                    this.fallbackColorBuffer = new byte[colorFrame.PixelDataLength];
                }
                if (this.fallbackDepthPixels == null || this.fallbackDepthPixels.Length != dCount)
                {
                    this.fallbackDepthPixels = new DepthImagePixel[dCount];
                    this.fallbackMappedPoints = new ColorImagePoint[dCount];
                }

                colorFrame.CopyPixelDataTo(this.fallbackColorBuffer);
                depthFrame.CopyDepthImagePixelDataTo(this.fallbackDepthPixels);

                SafeCoordinateMapper.MapDepthFrameToColorFrame(
                    sensor, depthFrame.Format, this.fallbackDepthPixels, colorFrame.Format, this.fallbackMappedPoints);

                // Clear alpha to 0 (transparent background), keep RGB
                Buffer.BlockCopy(this.fallbackColorBuffer, 0, this.matteBuffer, 0, Math.Min(this.fallbackColorBuffer.Length, this.matteBuffer.Length));
                for (int i = 3; i < this.matteBuffer.Length; i += 4)
                {
                    this.matteBuffer[i] = 0;
                }

                int minMm = Math.Max(400, depthFrame.MinDepth);
                int maxMm = this.FallbackMaxDepthMm;
                for (int di = 0; di < dCount; di++)
                {
                    DepthImagePixel dp = this.fallbackDepthPixels[di];
                    bool isFg = dp.PlayerIndex > 0 || (dp.IsKnownDepth && dp.Depth >= minMm && dp.Depth <= maxMm);
                    if (!isFg) continue;

                    ColorImagePoint cp = this.fallbackMappedPoints[di];
                    int x = cp.X;
                    int y = cp.Y;
                    if (x < 0 || x >= cw || y < 0 || y >= ch) continue;

                    int o = (y * cw + x) * 4 + 3;
                    this.matteBuffer[o] = 255;
                }

                if (this.EdgeFeatherStrength > 0.05)
                {
                    ApplyAlphaFeatherInPlace(this.matteBuffer, cw, ch, Math.Max(0.35, this.EdgeFeatherStrength));
                }

                CompositeBackdrop(this.matteBuffer, cw, ch, this.Backdrop, this.compositedBuffer);
                if (!this.fallbackActiveLogged)
                {
                    this.fallbackActiveLogged = true;
                    DiagnosticTraceLogger.Instance.WriteStateTransition("MATTE", "STANDBY", "DEPTH-FALLBACK",
                        string.Format("Foreground window {0}-{1} mm ({2}x{3})", minMm, maxMm, cw, ch));
                }

                this.MatteFrameReady?.Invoke(this, new MatteFrameData
                {
                    Width = cw,
                    Height = ch,
                    Bgra32Pixels = this.compositedBuffer,
                    TrackedUserId = 0,
                    IsActive = true,
                    StatusMessage = string.Format("LIVE DEPTH-RANGE MATTE ({0:0.0}–{1:0.0} m foreground · step back to lock Player ID)", minMm / 1000.0, maxMm / 1000.0)
                });
            }
            catch (Exception ex)
            {
                this.LogRateLimitedException("Depth-range matte fallback error", ex);
            }
        }

        private void LogRateLimitedException(string context, Exception ex)
        {
            long now = DateTime.UtcNow.Ticks;
            if (now - this.lastErrorLogUtcTicks > TimeSpan.FromSeconds(5).Ticks)
            {
                this.lastErrorLogUtcTicks = now;
                DiagnosticTraceLogger.Instance.LogException("MATTE", context, ex);
            }
        }

        public void ProcessSynthetic(VideoFrameBuffer colorFrame, DepthFrameBuffer depthFrame)
        {
            if (colorFrame == null || depthFrame == null || colorFrame.Bgra32Pixels == null || depthFrame.RawPixels == null)
            {
                return;
            }

            int w = colorFrame.Width;
            int h = colorFrame.Height;
            EnsureBuffers(w, h);

            int dw = depthFrame.Width;
            int dh = depthFrame.Height;
            for (int y = 0; y < h; y++)
            {
                int dy = y * dh / h;
                for (int x = 0; x < w; x++)
                {
                    int dx = x * dw / w;
                    int o = (y * w + x) * 4;
                    bool fg = depthFrame.RawPixels[dy * dw + dx].PlayerIndex > 0;
                    this.matteBuffer[o] = colorFrame.Bgra32Pixels[o];
                    this.matteBuffer[o + 1] = colorFrame.Bgra32Pixels[o + 1];
                    this.matteBuffer[o + 2] = colorFrame.Bgra32Pixels[o + 2];
                    this.matteBuffer[o + 3] = fg ? (byte)255 : (byte)0;
                }
            }

            if (this.EdgeFeatherStrength > 0.05)
            {
                ApplyAlphaFeatherInPlace(this.matteBuffer, w, h, this.EdgeFeatherStrength);
            }

            CompositeBackdrop(this.matteBuffer, w, h, this.Backdrop, this.compositedBuffer);
            this.MatteFrameReady?.Invoke(this, new MatteFrameData
            {
                Width = w,
                Height = h,
                Bgra32Pixels = this.compositedBuffer,
                TrackedUserId = 101,
                IsActive = true,
                StatusMessage = "DEMO SIM — Depth-keyed foreground matte"
            });
        }

        private void OnBackgroundRemovedFrameReady(object sender, BackgroundRemovedColorFrameReadyEventArgs e)
        {
            using (BackgroundRemovedColorFrame frame = e.OpenBackgroundRemovedColorFrame())
            {
                if (frame == null) return;
                if (this.trackedSkeletonId == 0) return;

                int w = frame.Width;
                int h = frame.Height;
                EnsureBuffers(w, h);

                frame.CopyPixelDataTo(this.matteBuffer);
                if (this.EdgeFeatherStrength > 0.05)
                {
                    ApplyAlphaFeatherInPlace(this.matteBuffer, w, h, this.EdgeFeatherStrength);
                }

                CompositeBackdrop(this.matteBuffer, w, h, this.Backdrop, this.compositedBuffer);
                this.MatteFrameReady?.Invoke(this, new MatteFrameData
                {
                    Width = w,
                    Height = h,
                    Bgra32Pixels = this.compositedBuffer,
                    TrackedUserId = this.trackedSkeletonId,
                    IsActive = true,
                    StatusMessage = "LIVE SKELETON MATTE — Locked Player ID #" + this.trackedSkeletonId
                });
            }
        }

        public static void ApplyAlphaFeatherInPlace(byte[] bgra32, int width, int height, double strength)
        {
            if (bgra32 == null || width < 3 || height < 3 || strength <= 0.0) return;

            byte[] alphaSrc = new byte[width * height];
            for (int i = 0; i < alphaSrc.Length; i++)
            {
                alphaSrc[i] = bgra32[i * 4 + 3];
            }

            double blend = Math.Max(0.0, Math.Min(1.0, strength));
            for (int y = 1; y < height - 1; y++)
            {
                int row = y * width;
                for (int x = 1; x < width - 1; x++)
                {
                    int idx = row + x;
                    int sum =
                        alphaSrc[idx - width - 1] + alphaSrc[idx - width] + alphaSrc[idx - width + 1] +
                        alphaSrc[idx - 1] + alphaSrc[idx] + alphaSrc[idx + 1] +
                        alphaSrc[idx + width - 1] + alphaSrc[idx + width] + alphaSrc[idx + width + 1];
                    double avg = sum / 9.0;
                    double outA = alphaSrc[idx] * (1.0 - blend) + avg * blend;
                    bgra32[idx * 4 + 3] = (byte)Math.Max(0, Math.Min(255, (int)outA));
                }
            }
        }

        public static void CompositeBackdrop(byte[] fgBgra, int width, int height, GreenScreenBackdrop backdrop, byte[] destBgra)
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int o = (y * width + x) * 4;
                    byte a = fgBgra[o + 3];

                    byte bgB, bgG, bgR;
                    switch (backdrop)
                    {
                        case GreenScreenBackdrop.ChromaGreen:
                            bgB = 0x00; bgG = 0xFF; bgR = 0x00;
                            break;
                        case GreenScreenBackdrop.ChromaBlue:
                            bgB = 0xFF; bgG = 0x00; bgR = 0x00;
                            break;
                        case GreenScreenBackdrop.DarkStudio:
                            bgB = 0x1E; bgG = 0x17; bgR = 0x12;
                            break;
                        case GreenScreenBackdrop.DeepCyanGrid:
                            bool line = (x % 32 == 0) || (y % 32 == 0);
                            bgB = (byte)(line ? 0x55 : 0x1C);
                            bgG = (byte)(line ? 0x45 : 0x14);
                            bgR = (byte)(line ? 0x0A : 0x0B);
                            break;
                        default:
                            bool light = ((x / 16) + (y / 16)) % 2 == 0;
                            byte c = (byte)(light ? 0x2C : 0x1A);
                            bgB = c; bgG = c; bgR = c;
                            break;
                    }

                    int invA = 255 - a;
                    destBgra[o] = (byte)((fgBgra[o] * a + bgB * invA) / 255);
                    destBgra[o + 1] = (byte)((fgBgra[o + 1] * a + bgG * invA) / 255);
                    destBgra[o + 2] = (byte)((fgBgra[o + 2] * a + bgR * invA) / 255);
                    destBgra[o + 3] = 0xFF;
                }
            }
        }

        public string SaveCutoutPng(string outputDir)
        {
            if (this.matteBuffer == null) return null;
            Directory.CreateDirectory(outputDir);
            string path = Path.Combine(outputDir, string.Format("matte_{0:yyyyMMdd_HHmmss_fff}.png", DateTime.Now));
            var bmp = BitmapSource.Create(640, 480, 96, 96, PixelFormats.Bgra32, null, this.matteBuffer, 640 * 4);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(path))
            {
                enc.Save(fs);
            }
            return path;
        }

        private void EnsureBuffers(int w, int h)
        {
            int bytes = w * h * 4;
            if (this.matteBuffer == null || this.matteBuffer.Length != bytes)
            {
                this.matteBuffer = new byte[bytes];
                this.compositedBuffer = new byte[bytes];
            }
        }

        public void Dispose()
        {
            this.Detach();
        }
    }
}
