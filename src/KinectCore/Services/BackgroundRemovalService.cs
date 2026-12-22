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
    /// with optional alpha-feather edge smoothing (Risk Register #17) and backdrop compositing.
    /// </summary>
    public sealed class BackgroundRemovalService : IDisposable
    {
        private readonly object syncLock = new object();
        private BackgroundRemovedColorStream bgStream;
        private KinectSensor attachedSensor;
        private int trackedSkeletonId;
        private byte[] matteBuffer;
        private byte[] compositedBuffer;
        private Skeleton[] skeletons;

        public event EventHandler<MatteFrameData> MatteFrameReady;

        public GreenScreenBackdrop Backdrop { get; set; } = GreenScreenBackdrop.ChromaGreen;
        public double EdgeFeatherStrength { get; set; } = 0.35;
        public bool IsEnabled { get; private set; }

        public void Attach(KinectSensor sensor)
        {
            this.Detach();
            if (sensor == null) return;

            try
            {
                this.attachedSensor = sensor;
                this.bgStream = new BackgroundRemovedColorStream(sensor);
                this.bgStream.Enable(ColorImageFormat.RgbResolution640x480Fps30, DepthImageFormat.Resolution320x240Fps30);
                this.bgStream.BackgroundRemovedFrameReady += this.OnBackgroundRemovedFrameReady;
                this.IsEnabled = true;
            }
            catch
            {
                this.IsEnabled = false;
            }
        }

        public void Detach()
        {
            lock (this.syncLock)
            {
                if (this.bgStream != null)
                {
                    this.bgStream.BackgroundRemovedFrameReady -= this.OnBackgroundRemovedFrameReady;
                    this.bgStream.Dispose();
                    this.bgStream = null;
                }
                this.attachedSensor = null;
                this.trackedSkeletonId = 0;
                this.IsEnabled = false;
            }
        }

        public void ProcessLive(DepthImageFrame depthFrame, ColorImageFrame colorFrame, SkeletonFrame skeletonFrame)
        {
            if (this.bgStream == null || !this.IsEnabled) return;

            try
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

                    // Sticky single-user player selection (Risk Register #17).
                    int nearestId = 0;
                    float nearestZ = float.MaxValue;
                    bool currentVisible = false;
                    foreach (Skeleton sk in this.skeletons)
                    {
                        if (sk == null || sk.TrackingState != SkeletonTrackingState.Tracked) continue;
                        if (sk.TrackingId == this.trackedSkeletonId)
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

                    if (!currentVisible && nearestId != 0)
                    {
                        this.bgStream.SetTrackedPlayer(nearestId);
                        this.trackedSkeletonId = nearestId;
                    }
                }
            }
            catch
            {
                // Ignore transient stream-restart exceptions.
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
                    StatusMessage = this.trackedSkeletonId > 0
                        ? "LIVE MATTE — Locked Player ID " + this.trackedSkeletonId
                        : "WAITING — Step in front of sensor to lock foreground"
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
