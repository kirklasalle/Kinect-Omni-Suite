using System;
using System.Threading;
using KinectCore.Models;
using Microsoft.Kinect;

namespace KinectCore.Services
{
    /// <summary>
    /// Synthetic 30 Hz test-pattern generator so every Phase 1 cockpit workspace,
    /// hover 3D depth ruler, split/PiP/overlay view, IR night-vision tint, bubble level,
    /// and snapshot workflow can be used interactively without a physical sensor attached.
    /// </summary>
    public sealed class SyntheticSensorSource : IDisposable
    {
        private readonly object syncLock = new object();
        private Timer timer;
        private int frameNumber;
        private bool running;
        private double phase;

        private byte[] colorBuffer;
        private byte[] ir16Buffer;
        private DepthImagePixel[] depthRawBuffer;
        private byte[] depthBgraBuffer;

        public event Action<VideoFrameBuffer, DepthFrameBuffer> FrameGenerated;

        public ColorVisualMode ColorMode { get; set; } = ColorVisualMode.Rgb640x480Fps30;
        public DepthResolutionMode DepthResolution { get; set; } = DepthResolutionMode.Res640x480Fps30;
        public DepthRenderMode DepthRenderMode { get; set; } = DepthRenderMode.Colorized;
        public bool NearModeEnabled { get; set; } = true;
        public bool IrEmitterOff { get; set; }
        public bool TacticalCyanIrTint { get; set; } = true;
        public int ElevationAngle { get; set; }

        public void Start()
        {
            lock (this.syncLock)
            {
                if (this.running) return;
                this.running = true;
                this.timer = new Timer(this.OnTick, null, 0, 33);
            }
        }

        public void Stop()
        {
            lock (this.syncLock)
            {
                this.running = false;
                if (this.timer != null)
                {
                    this.timer.Dispose();
                    this.timer = null;
                }
            }
        }

        private void OnTick(object state)
        {
            lock (this.syncLock)
            {
                if (!this.running) return;

                this.frameNumber++;
                this.phase += 0.045;
                long ts = Environment.TickCount;

                int dw = this.DepthResolution == DepthResolutionMode.Res320x240Fps30 ? 320 : 640;
                int dh = this.DepthResolution == DepthResolutionMode.Res320x240Fps30 ? 240 : 480;
                int minMm = this.NearModeEnabled ? 400 : 800;
                int maxMm = this.NearModeEnabled ? 3000 : 4000;

                EnsureDepthBuffers(dw, dh);
                GenerateDepthScene(dw, dh, minMm, maxMm, this.phase, this.IrEmitterOff, this.depthRawBuffer);

                DepthHealthMetrics health = DepthProcessor.AnalyzeDepthHealth(this.depthRawBuffer, minMm, maxMm);
                DepthProcessor.RenderDepthToBgra32(this.depthRawBuffer, dw, dh, minMm, maxMm, this.DepthRenderMode, this.depthBgraBuffer);

                var depthFrame = new DepthFrameBuffer
                {
                    Width = dw,
                    Height = dh,
                    RawPixels = this.depthRawBuffer,
                    Bgra32Pixels = this.depthBgraBuffer,
                    MinDepthMm = minMm,
                    MaxDepthMm = maxMm,
                    TimestampMs = ts,
                    FrameNumber = this.frameNumber,
                    TooNearRatio = health.TooNearRatio,
                    InvalidRatio = health.InvalidRatio,
                    ActivePlayerCount = health.ActivePlayerCount,
                    PrimaryUserDistanceMeters = health.PrimaryUserDistanceMeters
                };

                VideoFrameBuffer colorFrame = null;
                if (this.ColorMode != ColorVisualMode.Off)
                {
                    int cw = this.ColorMode == ColorVisualMode.Rgb1280x960Fps12 ? 1280 : 640;
                    int ch = this.ColorMode == ColorVisualMode.Rgb1280x960Fps12 ? 960 : 480;
                    EnsureColorBuffers(cw, ch);

                    if (this.ColorMode == ColorVisualMode.Infrared640x480Fps30)
                    {
                        GenerateInfraredScene(cw, ch, this.phase, this.IrEmitterOff, this.ir16Buffer);
                        DepthProcessor.ConvertInfraredToBgra32(this.ir16Buffer, cw, ch, this.colorBuffer, this.TacticalCyanIrTint);
                    }
                    else
                    {
                        GenerateRgbScene(cw, ch, this.phase, this.ElevationAngle, this.colorBuffer);
                    }

                    colorFrame = new VideoFrameBuffer
                    {
                        Width = cw,
                        Height = ch,
                        Bgra32Pixels = this.colorBuffer,
                        TimestampMs = ts,
                        IsInfrared = this.ColorMode == ColorVisualMode.Infrared640x480Fps30,
                        FrameNumber = this.frameNumber
                    };
                }

                this.FrameGenerated?.Invoke(colorFrame, depthFrame);
            }
        }

        private void EnsureDepthBuffers(int w, int h)
        {
            int count = w * h;
            if (this.depthRawBuffer == null || this.depthRawBuffer.Length != count)
            {
                this.depthRawBuffer = new DepthImagePixel[count];
                this.depthBgraBuffer = new byte[count * 4];
            }
        }

        private void EnsureColorBuffers(int w, int h)
        {
            int bytes = w * h * 4;
            if (this.colorBuffer == null || this.colorBuffer.Length != bytes)
            {
                this.colorBuffer = new byte[bytes];
            }
            int irBytes = w * h * 2;
            if (this.ir16Buffer == null || this.ir16Buffer.Length != irBytes)
            {
                this.ir16Buffer = new byte[irBytes];
            }
        }

        private static void GenerateDepthScene(
            int width,
            int height,
            int minMm,
            int maxMm,
            double phase,
            bool irEmitterOff,
            DepthImagePixel[] dest)
        {
            float cx = width * (0.5f + 0.14f * (float)Math.Sin(phase * 0.7));
            float headCy = height * 0.30f;
            float torsoCy = height * 0.62f;
            float scale = width / 640.0f;
            float headR = 46f * scale;
            float torsoRx = 78f * scale;
            float torsoRy = 115f * scale;
            short personDepth = (short)(minMm + (int)((maxMm - minMm) * (0.28 + 0.12 * Math.Sin(phase * 0.45))));

            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                float floorNorm = (float)y / height;
                short wallDepth = (short)(maxMm - (int)(floorNorm * 550f));

                for (int x = 0; x < width; x++)
                {
                    if (irEmitterOff)
                    {
                        dest[row + x] = new DepthImagePixel { Depth = 0, PlayerIndex = 0 };
                        continue;
                    }

                    float dxHead = x - cx;
                    float dyHead = y - headCy;
                    bool inHead = (dxHead * dxHead + dyHead * dyHead) <= (headR * headR);

                    float dxTorso = (x - cx) / torsoRx;
                    float dyTorso = (y - torsoCy) / torsoRy;
                    bool inTorso = (dxTorso * dxTorso + dyTorso * dyTorso) <= 1.0f;

                    if (inHead || inTorso)
                    {
                        // Slight rounded depth curvature on the synthetic silhouette
                        int bulge = inHead
                            ? (int)(Math.Max(0f, 1f - (dxHead * dxHead) / (headR * headR)) * 90f)
                            : (int)(Math.Max(0f, 1f - (dxTorso * dxTorso)) * 130f);

                        dest[row + x] = new DepthImagePixel
                        {
                            Depth = (short)Math.Max(minMm + 20, personDepth - bulge),
                            PlayerIndex = 1
                        };
                    }
                    else
                    {
                        dest[row + x] = new DepthImagePixel
                        {
                            Depth = wallDepth,
                            PlayerIndex = 0
                        };
                    }
                }
            }
        }

        private static void GenerateRgbScene(int width, int height, double phase, int tiltDeg, byte[] dest)
        {
            float cx = width * (0.5f + 0.14f * (float)Math.Sin(phase * 0.7));
            float headCy = height * 0.30f;
            float torsoCy = height * 0.62f;
            float scale = width / 640.0f;
            float headR = 46f * scale;
            float torsoRx = 78f * scale;
            float torsoRy = 115f * scale;
            int grid = Math.Max(32, (int)(40 * scale));
            int horizonY = (int)(height * (0.5 + tiltDeg * 0.008));

            for (int y = 0; y < height; y++)
            {
                int row = y * width * 4;
                bool isHorizon = Math.Abs(y - horizonY) <= 1;
                bool yGrid = (y % grid) == 0;

                for (int x = 0; x < width; x++)
                {
                    int o = row + x * 4;
                    float dxHead = x - cx;
                    float dyHead = y - headCy;
                    bool inHead = (dxHead * dxHead + dyHead * dyHead) <= (headR * headR);

                    float dxTorso = (x - cx) / torsoRx;
                    float dyTorso = (y - torsoCy) / torsoRy;
                    bool inTorso = (dxTorso * dxTorso + dyTorso * dyTorso) <= 1.0f;

                    if (inHead || inTorso)
                    {
                        byte shade = (byte)(inHead ? 92 : 68);
                        dest[o] = (byte)(shade + 55);
                        dest[o + 1] = (byte)(shade + 35);
                        dest[o + 2] = shade;
                        dest[o + 3] = 0xFF;
                    }
                    else if (isHorizon)
                    {
                        dest[o] = 0x90;
                        dest[o + 1] = 0x7A;
                        dest[o + 2] = 0x15;
                        dest[o + 3] = 0xFF;
                    }
                    else if (yGrid || (x % grid) == 0)
                    {
                        dest[o] = 0x3D;
                        dest[o + 1] = 0x2F;
                        dest[o + 2] = 0x22;
                        dest[o + 3] = 0xFF;
                    }
                    else
                    {
                        byte grad = (byte)(18 + (y * 22 / height));
                        dest[o] = (byte)(grad + 8);
                        dest[o + 1] = (byte)(grad + 2);
                        dest[o + 2] = grad;
                        dest[o + 3] = 0xFF;
                    }
                }
            }
        }

        private static void GenerateInfraredScene(int width, int height, double phase, bool irEmitterOff, byte[] dest16)
        {
            float cx = width * (0.5f + 0.14f * (float)Math.Sin(phase * 0.7));
            float headCy = height * 0.30f;
            float torsoCy = height * 0.62f;
            float scale = width / 640.0f;
            float headR = 46f * scale;
            float torsoRx = 78f * scale;
            float torsoRy = 115f * scale;

            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int o = (row + x) * 2;
                    if (irEmitterOff)
                    {
                        dest16[o] = 0;
                        dest16[o + 1] = 6;
                        continue;
                    }

                    float dxHead = x - cx;
                    float dyHead = y - headCy;
                    bool inHead = (dxHead * dxHead + dyHead * dyHead) <= (headR * headR);
                    float dxTorso = (x - cx) / torsoRx;
                    float dyTorso = (y - torsoCy) / torsoRy;
                    bool inTorso = (dxTorso * dxTorso + dyTorso * dyTorso) <= 1.0f;

                    // Realistic Kinect v1 structured-light dot speckles
                    int hash = ((x * 73856093) ^ (y * 19349663)) & 0xFF;
                    int speckle = hash > 238 ? 65 : 0;

                    int intensity = (inHead || inTorso) ? 140 + (speckle / 2) : 28 + speckle;
                    if (intensity > 255) intensity = 255;

                    ushort val = (ushort)(intensity << 8);
                    dest16[o] = (byte)(val & 0xFF);
                    dest16[o + 1] = (byte)((val >> 8) & 0xFF);
                }
            }
        }

        public void Dispose()
        {
            this.Stop();
        }
    }
}
