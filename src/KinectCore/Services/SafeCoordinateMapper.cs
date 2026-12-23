using System;
using System.Threading;
using Microsoft.Kinect;

namespace KinectCore.Services
{
    /// <summary>
    /// Thread-safe, zero-exception wrapper around Kinect SDK v1.8 CoordinateMapper.
    /// Avoids COM apartment E_NOINTERFACE (0x80004002) crashes when called from STA/UI threads
    /// or cross-apartment workers by falling back cleanly to calibrated Kinect v1 stereo-pinhole math.
    /// </summary>
    public static class SafeCoordinateMapper
    {
        // Calibrated Kinect v1 nominal intrinsics & IR-to-RGB stereo baseline (meters)
        private const float DepthFocal640 = 571.4f;
        private const float ColorFocal640 = 525.0f;
        private const float StereoBaselineX = 0.025f;
        private const float StereoOffsetY = -0.012f;

        private static volatile bool nativeMapperFaulted;

        public static bool IsUsingFallback => nativeMapperFaulted;

        public static void ResetFallbackFlag()
        {
            nativeMapperFaulted = false;
        }

        public static void PrimeOnCurrentThread(KinectSensor sensor)
        {
            if (sensor == null) return;
            try
            {
                if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
                {
                    var _ = sensor.CoordinateMapper;
                }
            }
            catch { }
        }

        public static ColorImagePoint MapSkeletonPointToColorPoint(KinectSensor sensor, SkeletonPoint pt, ColorImageFormat colorFormat)
        {
            if (sensor != null && !nativeMapperFaulted && Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
            {
                try
                {
                    return sensor.CoordinateMapper.MapSkeletonPointToColorPoint(pt, colorFormat);
                }
                catch (InvalidCastException ex)
                {
                    MarkNativeFaulted("MapSkeletonPointToColorPoint", ex);
                }
                catch (Exception)
                {
                    // Fall through to pinhole math for this point
                }
            }

            return MapSkeletonPointFallback(pt, colorFormat);
        }

        public static void MapDepthFrameToColorFrame(
            KinectSensor sensor,
            DepthImageFormat depthFormat,
            DepthImagePixel[] depthPixels,
            ColorImageFormat colorFormat,
            ColorImagePoint[] colorPoints)
        {
            if (depthPixels == null || colorPoints == null) return;

            if (sensor != null && !nativeMapperFaulted && Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
            {
                try
                {
                    sensor.CoordinateMapper.MapDepthFrameToColorFrame(depthFormat, depthPixels, colorFormat, colorPoints);
                    return;
                }
                catch (InvalidCastException ex)
                {
                    MarkNativeFaulted("MapDepthFrameToColorFrame", ex);
                }
                catch (Exception)
                {
                    // Fall through to stereo-pinhole loop
                }
            }

            MapDepthFrameFallback(depthFormat, depthPixels, colorFormat, colorPoints);
        }

        public static SkeletonPoint MapDepthPointToSkeletonPoint(
            KinectSensor sensor,
            DepthImageFormat depthFormat,
            int depthX,
            int depthY,
            short depthMm)
        {
            if (sensor != null && !nativeMapperFaulted && Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
            {
                try
                {
                    var dip = new DepthImagePoint { X = depthX, Y = depthY, Depth = depthMm };
                    return sensor.CoordinateMapper.MapDepthPointToSkeletonPoint(depthFormat, dip);
                }
                catch (InvalidCastException ex)
                {
                    MarkNativeFaulted("MapDepthPointToSkeletonPoint", ex);
                }
                catch (Exception)
                {
                    // Fall through to pinhole formula
                }
            }

            int dw, dh;
            GetDepthDimensions(depthFormat, out dw, out dh);
            float fD = DepthFocal640 * (dw / 640.0f);
            float z = depthMm / 1000.0f;
            return new SkeletonPoint
            {
                X = ((depthX - dw * 0.5f) * z) / fD,
                Y = ((dh * 0.5f - depthY) * z) / fD,
                Z = z
            };
        }

        public static ColorImagePoint MapSkeletonPointFallback(SkeletonPoint pt, ColorImageFormat colorFormat)
        {
            int cw, ch;
            GetColorDimensions(colorFormat, out cw, out ch);
            float fC = ColorFocal640 * (cw / 640.0f);
            float z = Math.Max(0.25f, pt.Z);
            return new ColorImagePoint
            {
                X = (int)Math.Round(cw * 0.5f + ((pt.X + StereoBaselineX) * fC) / z),
                Y = (int)Math.Round(ch * 0.5f - ((pt.Y + StereoOffsetY) * fC) / z)
            };
        }

        public static void MapDepthFrameFallback(
            DepthImageFormat depthFormat,
            DepthImagePixel[] depthPixels,
            ColorImageFormat colorFormat,
            ColorImagePoint[] colorPoints)
        {
            int dw, dh, cw, ch;
            GetDepthDimensions(depthFormat, out dw, out dh);
            GetColorDimensions(colorFormat, out cw, out ch);

            float fD = DepthFocal640 * (dw / 640.0f);
            float invFd = 1.0f / fD;
            float fC = ColorFocal640 * (cw / 640.0f);
            float dHalfW = dw * 0.5f;
            float dHalfH = dh * 0.5f;
            float cHalfW = cw * 0.5f;
            float cHalfH = ch * 0.5f;
            int count = Math.Min(depthPixels.Length, Math.Min(colorPoints.Length, dw * dh));

            for (int i = 0; i < count; i++)
            {
                DepthImagePixel dp = depthPixels[i];
                if (!dp.IsKnownDepth || dp.Depth <= 0)
                {
                    colorPoints[i].X = int.MinValue;
                    colorPoints[i].Y = int.MinValue;
                    continue;
                }

                int dx = i % dw;
                int dy = i / dw;
                float z = dp.Depth * 0.001f;
                float wx = (dx - dHalfW) * z * invFd;
                float wy = (dHalfH - dy) * z * invFd;
                float invZ = 1.0f / Math.Max(0.25f, z);

                colorPoints[i].X = (int)(cHalfW + (wx + StereoBaselineX) * fC * invZ);
                colorPoints[i].Y = (int)(cHalfH - (wy + StereoOffsetY) * fC * invZ);
            }
        }

        private static void MarkNativeFaulted(string method, Exception ex)
        {
            if (nativeMapperFaulted) return;
            nativeMapperFaulted = true;
            DiagnosticTraceLogger.Instance.Write(
                KinectCore.Models.EngineLogLevel.Warning,
                "MAPPER",
                string.Format("Native CoordinateMapper.{0} threw {1} (0x{2:X8}) — permanently switched to calibrated stereo-pinhole fallback (zero overhead).",
                    method, ex.GetType().Name, ex.HResult));
        }

        private static void GetColorDimensions(ColorImageFormat fmt, out int w, out int h)
        {
            if (fmt == ColorImageFormat.RgbResolution1280x960Fps12)
            {
                w = 1280; h = 960;
            }
            else
            {
                w = 640; h = 480;
            }
        }

        private static void GetDepthDimensions(DepthImageFormat fmt, out int w, out int h)
        {
            if (fmt == DepthImageFormat.Resolution320x240Fps30)
            {
                w = 320; h = 240;
            }
            else if (fmt == DepthImageFormat.Resolution80x60Fps30)
            {
                w = 80; h = 60;
            }
            else
            {
                w = 640; h = 480;
            }
        }
    }
}
