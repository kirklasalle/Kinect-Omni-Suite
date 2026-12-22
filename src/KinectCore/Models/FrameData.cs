using Microsoft.Kinect;

namespace KinectCore.Models
{
    /// <summary>
    /// Normalized BGRA32 color or Active Infrared frame ready for WPF rendering or snapshot export.
    /// </summary>
    public sealed class VideoFrameBuffer
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public byte[] Bgra32Pixels { get; set; }
        public long TimestampMs { get; set; }
        public bool IsInfrared { get; set; }
        public int FrameNumber { get; set; }
    }

    /// <summary>
    /// Depth frame containing raw millimeter/player pixels plus rendered BGRA32 preview and health metrics.
    /// </summary>
    public sealed class DepthFrameBuffer
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public DepthImagePixel[] RawPixels { get; set; }
        public byte[] Bgra32Pixels { get; set; }
        public int MinDepthMm { get; set; } = 800;
        public int MaxDepthMm { get; set; } = 4000;
        public long TimestampMs { get; set; }
        public int FrameNumber { get; set; }

        public double TooNearRatio { get; set; }
        public double InvalidRatio { get; set; }
        public int ActivePlayerCount { get; set; }
        public double PrimaryUserDistanceMeters { get; set; }
    }

    /// <summary>
    /// Exact 3D spatial reading under the interactive depth ruler crosshair.
    /// </summary>
    public sealed class DepthRulerReading
    {
        public int PixelX { get; set; }
        public int PixelY { get; set; }
        public int DepthMm { get; set; }
        public bool IsKnownDepth { get; set; }
        public bool IsTooNear { get; set; }
        public bool IsTooFar { get; set; }
        public int PlayerIndex { get; set; }
        public float CameraX { get; set; }
        public float CameraY { get; set; }
        public float CameraZ { get; set; }

        public string StatusText
        {
            get
            {
                if (this.IsTooNear) return "TOO NEAR (<0.4m)";
                if (this.IsTooFar) return "TOO FAR (>max)";
                if (!this.IsKnownDepth) return "UNKNOWN / NO RETURN";
                return "LOCKED";
            }
        }
    }

    /// <summary>
    /// Result of capturing an RGB/IR + Depth snapshot bundle.
    /// </summary>
    public sealed class SnapshotResult
    {
        public bool Succeeded { get; set; }
        public string ColorPath { get; set; }
        public string DepthPath { get; set; }
        public string TelemetryPath { get; set; }
        public string Message { get; set; }
    }
}
