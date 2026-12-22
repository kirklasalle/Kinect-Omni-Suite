using System;
using KinectCore.Models;
using Microsoft.Kinect;

namespace KinectCore.Services
{
    public struct DepthHealthMetrics
    {
        public double TooNearRatio;
        public double InvalidRatio;
        public int ActivePlayerCount;
        public double PrimaryUserDistanceMeters;
        public bool IrWashoutWarning;
        public bool TooNearWarning;
    }

    /// <summary>
    /// High-performance pre-allocated rendering and 3D spatial calculation utilities for Depth and IR frames.
    /// </summary>
    public static class DepthProcessor
    {
        // Nominal Kinect v1 depth focal length based on 320x240 from NuiImageCamera.h.
        private const float NominalFocalLengthAt320 = 285.63f;

        // Distinct dark-cockpit player silhouette colors (B, G, R).
        private static readonly byte[][] PlayerColorsBgr = new byte[][]
        {
            new byte[] { 0xFF, 0xE5, 0x00 }, // P1: Cyan (#00E5FF)
            new byte[] { 0x76, 0xE6, 0x00 }, // P2: Emerald (#00E676)
            new byte[] { 0x00, 0xB3, 0xFF }, // P3: Amber (#FFB300)
            new byte[] { 0xFF, 0x6E, 0xB4 }, // P4: Magenta/Violet
            new byte[] { 0x52, 0x52, 0xFF }, // P5: Coral Red
            new byte[] { 0x40, 0xFF, 0xF0 }  // P6: Lime-Gold
        };

        public static void RenderDepthToBgra32(
            DepthImagePixel[] pixels,
            int width,
            int height,
            int minDepthMm,
            int maxDepthMm,
            DepthRenderMode mode,
            byte[] destBgra32)
        {
            if (pixels == null || destBgra32 == null) return;

            int count = Math.Min(pixels.Length, width * height);
            int minMm = Math.Max(1, minDepthMm);
            int rangeMm = Math.Max(1, maxDepthMm - minMm);

            for (int i = 0; i < count; i++)
            {
                DepthImagePixel px = pixels[i];
                int o = i * 4;

                if (!px.IsKnownDepth)
                {
                    if (px.Depth == 0 && mode == DepthRenderMode.Colorized)
                    {
                        // Unknown / no return -> deep obsidian canvas
                        destBgra32[o] = 0x12;
                        destBgra32[o + 1] = 0x0E;
                        destBgra32[o + 2] = 0x0B;
                        destBgra32[o + 3] = 0xFF;
                    }
                    else
                    {
                        destBgra32[o] = 0x12;
                        destBgra32[o + 1] = 0x0E;
                        destBgra32[o + 2] = 0x0B;
                        destBgra32[o + 3] = 0xFF;
                    }
                    continue;
                }

                // Too-near highlight (below 400mm near-mode or 800mm default)
                bool isTooNear = px.Depth < minMm;
                float norm = (px.Depth - minMm) / (float)rangeMm;
                if (norm < 0f) norm = 0f;
                if (norm > 1f) norm = 1f;

                if (mode == DepthRenderMode.GrayscaleRawMm)
                {
                    byte v = (byte)(255 - (int)(norm * 235f));
                    destBgra32[o] = v;
                    destBgra32[o + 1] = v;
                    destBgra32[o + 2] = v;
                    destBgra32[o + 3] = 0xFF;
                }
                else if (mode == DepthRenderMode.PlayerIndex)
                {
                    int player = px.PlayerIndex;
                    if (player >= 1 && player <= 6)
                    {
                        byte[] c = PlayerColorsBgr[player - 1];
                        float shade = 1.0f - (norm * 0.4f);
                        destBgra32[o] = (byte)(c[0] * shade);
                        destBgra32[o + 1] = (byte)(c[1] * shade);
                        destBgra32[o + 2] = (byte)(c[2] * shade);
                        destBgra32[o + 3] = 0xFF;
                    }
                    else
                    {
                        byte bg = (byte)(52 - (int)(norm * 36f));
                        destBgra32[o] = (byte)(bg + 10);
                        destBgra32[o + 1] = (byte)(bg + 4);
                        destBgra32[o + 2] = bg;
                        destBgra32[o + 3] = 0xFF;
                    }
                }
                else
                {
                    if (isTooNear)
                    {
                        // Amber warning tint for TooNear blind cliff (<400mm)
                        destBgra32[o] = 0x00;
                        destBgra32[o + 1] = 0xB3;
                        destBgra32[o + 2] = 0xFF;
                        destBgra32[o + 3] = 0xFF;
                    }
                    else
                    {
                        // High-contrast cockpit depth ramp: bright cyan (near) -> teal -> deep slate blue (far)
                        float inv = 1.0f - norm;
                        if (inv > 0.65f)
                        {
                            float t = (inv - 0.65f) / 0.35f;
                            destBgra32[o] = (byte)(210 + (45 * t));
                            destBgra32[o + 1] = (byte)(190 + (55 * t));
                            destBgra32[o + 2] = (byte)(30 + (170 * t));
                        }
                        else if (inv > 0.30f)
                        {
                            float t = (inv - 0.30f) / 0.35f;
                            destBgra32[o] = (byte)(110 + (100 * t));
                            destBgra32[o + 1] = (byte)(75 + (115 * t));
                            destBgra32[o + 2] = (byte)(12 + (18 * t));
                        }
                        else
                        {
                            float t = inv / 0.30f;
                            destBgra32[o] = (byte)(32 + (78 * t));
                            destBgra32[o + 1] = (byte)(22 + (53 * t));
                            destBgra32[o + 2] = (byte)(10 + (2 * t));
                        }
                        destBgra32[o + 3] = 0xFF;
                    }
                }
            }
        }

        public static void RenderCoordinateOverlay(
            byte[] colorBgra32,
            int colorWidth,
            int colorHeight,
            DepthImagePixel[] depthPixels,
            int depthWidth,
            int depthHeight,
            ColorImagePoint[] mappedColorPoints,
            int minDepthMm,
            int maxDepthMm,
            byte[] destBgra32)
        {
            if (colorBgra32 == null || destBgra32 == null) return;
            Buffer.BlockCopy(colorBgra32, 0, destBgra32, 0, Math.Min(colorBgra32.Length, destBgra32.Length));
            if (depthPixels == null) return;

            int rangeMm = Math.Max(1, maxDepthMm - Math.Max(1, minDepthMm));
            int depthCount = Math.Min(depthPixels.Length, depthWidth * depthHeight);

            for (int i = 0; i < depthCount; i++)
            {
                DepthImagePixel px = depthPixels[i];
                if (!px.IsKnownDepth) continue;

                int cx;
                int cy;
                if (mappedColorPoints != null && i < mappedColorPoints.Length)
                {
                    cx = mappedColorPoints[i].X;
                    cy = mappedColorPoints[i].Y;
                }
                else
                {
                    int dx = i % depthWidth;
                    int dy = i / depthWidth;
                    cx = dx * colorWidth / depthWidth;
                    cy = dy * colorHeight / depthHeight;
                }

                if ((uint)cx >= (uint)colorWidth || (uint)cy >= (uint)colorHeight) continue;

                int co = (cy * colorWidth + cx) * 4;
                if (px.PlayerIndex >= 1 && px.PlayerIndex <= 6)
                {
                    // Crisp cyan/player tint directly over tracked user silhouette
                    byte[] pc = PlayerColorsBgr[px.PlayerIndex - 1];
                    destBgra32[co] = (byte)((destBgra32[co] * 45 + pc[0] * 55) / 100);
                    destBgra32[co + 1] = (byte)((destBgra32[co + 1] * 45 + pc[1] * 55) / 100);
                    destBgra32[co + 2] = (byte)((destBgra32[co + 2] * 45 + pc[2] * 55) / 100);
                }
                else
                {
                    // Subtle contour depth wash on environment
                    float inv = 1.0f - Math.Max(0f, Math.Min(1f, (px.Depth - minDepthMm) / (float)rangeMm));
                    if (inv > 0.35f)
                    {
                        byte boost = (byte)(inv * 65f);
                        destBgra32[co] = (byte)Math.Min(255, destBgra32[co] + boost);
                        destBgra32[co + 1] = (byte)Math.Min(255, destBgra32[co + 1] + (boost / 2));
                    }
                }
            }
        }

        public static void ConvertInfraredToBgra32(byte[] ir16Bytes, int width, int height, byte[] destBgra32, bool tacticalCyanTint)
        {
            if (ir16Bytes == null || destBgra32 == null) return;

            int pixelCount = Math.Min(width * height, ir16Bytes.Length / 2);
            for (int i = 0; i < pixelCount; i++)
            {
                int src = i * 2;
                ushort raw = (ushort)(ir16Bytes[src] | (ir16Bytes[src + 1] << 8));
                // Kinect v1 16-bit IR values concentrate in upper bits (scaled nicely by >> 8, boosted slightly for legibility)
                int scaled = (raw >> 8) * 3 / 2;
                if (scaled > 255) scaled = 255;
                byte v = (byte)scaled;

                int o = i * 4;
                if (tacticalCyanTint)
                {
                    destBgra32[o] = v;
                    destBgra32[o + 1] = (byte)((v * 230) / 255);
                    destBgra32[o + 2] = (byte)((v * 45) / 255);
                }
                else
                {
                    destBgra32[o] = v;
                    destBgra32[o + 1] = v;
                    destBgra32[o + 2] = v;
                }
                destBgra32[o + 3] = 0xFF;
            }
        }

        public static DepthHealthMetrics AnalyzeDepthHealth(DepthImagePixel[] pixels, int minDepthMm, int maxDepthMm)
        {
            var metrics = new DepthHealthMetrics();
            if (pixels == null || pixels.Length == 0)
            {
                metrics.InvalidRatio = 1.0;
                metrics.IrWashoutWarning = true;
                return metrics;
            }

            int invalidCount = 0;
            int tooNearCount = 0;
            int[] playerCounts = new int[7];
            long[] playerDepthSums = new long[7];

            // Stride by 4 for fast low-overhead diagnostics at 30 Hz
            int samples = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                samples++;
                DepthImagePixel px = pixels[i];
                if (!px.IsKnownDepth)
                {
                    invalidCount++;
                    continue;
                }

                if (px.Depth > 0 && px.Depth < minDepthMm)
                {
                    tooNearCount++;
                }

                int p = px.PlayerIndex;
                if (p >= 1 && p <= 6 && px.Depth >= minDepthMm && px.Depth <= maxDepthMm)
                {
                    playerCounts[p]++;
                    playerDepthSums[p] += px.Depth;
                }
            }

            metrics.InvalidRatio = samples > 0 ? invalidCount / (double)samples : 1.0;
            metrics.TooNearRatio = samples > 0 ? tooNearCount / (double)samples : 0.0;
            metrics.IrWashoutWarning = metrics.InvalidRatio > 0.85;
            metrics.TooNearWarning = metrics.TooNearRatio > 0.12;

            int activePlayers = 0;
            double nearestMeters = 0.0;
            for (int p = 1; p <= 6; p++)
            {
                if (playerCounts[p] >= 25)
                {
                    activePlayers++;
                    double meanMeters = (playerDepthSums[p] / (double)playerCounts[p]) / 1000.0;
                    if (nearestMeters == 0.0 || meanMeters < nearestMeters)
                    {
                        nearestMeters = meanMeters;
                    }
                }
            }

            metrics.ActivePlayerCount = activePlayers;
            metrics.PrimaryUserDistanceMeters = nearestMeters;
            return metrics;
        }

        public static DepthRulerReading ComputeDepthRuler(
            DepthFrameBuffer depth,
            int x,
            int y,
            KinectSensor liveSensor,
            DepthImageFormat depthFormat)
        {
            if (depth == null || depth.RawPixels == null || depth.Width <= 0 || depth.Height <= 0)
            {
                return null;
            }

            int px = Math.Max(0, Math.Min(depth.Width - 1, x));
            int py = Math.Max(0, Math.Min(depth.Height - 1, y));
            int index = py * depth.Width + px;
            if (index < 0 || index >= depth.RawPixels.Length)
            {
                return null;
            }

            DepthImagePixel sample = depth.RawPixels[index];
            var reading = new DepthRulerReading
            {
                PixelX = px,
                PixelY = py,
                DepthMm = sample.Depth,
                IsKnownDepth = sample.IsKnownDepth,
                IsTooNear = sample.IsKnownDepth && sample.Depth > 0 && sample.Depth < depth.MinDepthMm,
                IsTooFar = sample.IsKnownDepth && sample.Depth > depth.MaxDepthMm,
                PlayerIndex = sample.PlayerIndex
            };

            if (sample.IsKnownDepth && sample.Depth > 0)
            {
                if (liveSensor != null && liveSensor.IsRunning)
                {
                    try
                    {
                        var dip = new DepthImagePoint
                        {
                            X = px,
                            Y = py,
                            Depth = sample.Depth
                        };
                        SkeletonPoint sp = liveSensor.CoordinateMapper.MapDepthPointToSkeletonPoint(depthFormat, dip);
                        reading.CameraX = sp.X;
                        reading.CameraY = sp.Y;
                        reading.CameraZ = sp.Z;
                        return reading;
                    }
                    catch
                    {
                        // Fall through to nominal pinhole formula below.
                    }
                }

                float scale = depth.Width / 320.0f;
                float focal = NominalFocalLengthAt320 * scale;
                float zMeters = sample.Depth / 1000.0f;
                reading.CameraZ = zMeters;
                reading.CameraX = ((px - (depth.Width * 0.5f)) * zMeters) / focal;
                reading.CameraY = (((depth.Height * 0.5f) - py) * zMeters) / focal;
            }

            return reading;
        }
    }
}
