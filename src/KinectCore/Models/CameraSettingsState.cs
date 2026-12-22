using System;

namespace KinectCore.Models
{
    /// <summary>
    /// Pro Color Camera Settings snapshot (available on commercial Kinect for Windows v1).
    /// </summary>
    public sealed class CameraSettingsState
    {
        public bool AutoExposure { get; set; } = true;
        public double ExposureTime { get; set; } = 33.3;
        public double MinExposureTime { get; set; } = 1.0;
        public double MaxExposureTime { get; set; } = 4000.0;

        public double Gain { get; set; } = 1.0;
        public double MinGain { get; set; } = 1.0;
        public double MaxGain { get; set; } = 16.0;

        public bool AutoWhiteBalance { get; set; } = true;
        public int WhiteBalance { get; set; } = 5000;
        public int MinWhiteBalance { get; set; } = 2700;
        public int MaxWhiteBalance { get; set; } = 6500;

        /// <summary>0 = AverageBrightness, 1 = CenterPriority, 2 = LowlightsPriority, 3 = CenterOnly.</summary>
        public int BacklightCompensationMode { get; set; }

        /// <summary>0 = Disabled, 1 = FiftyHertz, 2 = SixtyHertz.</summary>
        public int PowerLineFrequency { get; set; } = 2;

        public double Brightness { get; set; } = 0.215;
        public double MinBrightness { get; set; }
        public double MaxBrightness { get; set; } = 1.0;

        public double Contrast { get; set; } = 1.0;
        public double MinContrast { get; set; } = 0.5;
        public double MaxContrast { get; set; } = 2.0;

        public double Saturation { get; set; } = 1.0;
        public double MinSaturation { get; set; }
        public double MaxSaturation { get; set; } = 2.0;

        public double Sharpness { get; set; } = 0.5;
        public double MinSharpness { get; set; }
        public double MaxSharpness { get; set; } = 1.0;

        public double Gamma { get; set; } = 2.2;
        public double MinGamma { get; set; } = 1.0;
        public double MaxGamma { get; set; } = 2.8;

        public CameraSettingsState Clone()
        {
            return (CameraSettingsState)this.MemberwiseClone();
        }
    }

    public sealed class EngineLogEntry
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public EngineLogLevel Level { get; set; } = EngineLogLevel.Info;
        public string Category { get; set; } = "CORE";
        public string Message { get; set; } = string.Empty;

        public override string ToString()
        {
            return string.Format("[{0:HH:mm:ss}] [{1}] {2}: {3}", this.Timestamp, this.Level.ToString().ToUpperInvariant(), this.Category, this.Message);
        }
    }
}
