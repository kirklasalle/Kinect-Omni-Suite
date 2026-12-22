namespace KinectCore.Models
{
    /// <summary>
    /// Hardware and environment capabilities probed at startup and on sensor connect.
    /// Supports graceful degradation between commercial Kinect for Windows v1 and Xbox 360 Kinect.
    /// </summary>
    public sealed class SensorCapabilities
    {
        public string SensorModelName { get; set; } = "No Live Sensor";
        public string UniqueKinectId { get; set; } = string.Empty;
        public string DeviceConnectionId { get; set; } = string.Empty;

        public bool SupportsNearMode { get; set; }
        public bool SupportsInfraredEmitterToggle { get; set; }
        public bool SupportsCameraSettings { get; set; }

        public int MinElevationAngle { get; set; } = -27;
        public int MaxElevationAngle { get; set; } = 27;

        public bool HasWindowsSystemSpeech { get; set; }
        public string WindowsSpeechRecognizerName { get; set; } = "Not Detected";

        public bool HasKinectSpeechV11 { get; set; }
        public string KinectSpeechV11RecognizerName { get; set; } = "Not Detected";

        public string InstalledSpeechSummary { get; set; } = "Checking...";

        public UsbHealthLevel UsbHealthLevel { get; set; } = UsbHealthLevel.Healthy;
        public string UsbHealthMessage { get; set; } = "USB health check ready";

        public SensorCapabilities Clone()
        {
            return (SensorCapabilities)this.MemberwiseClone();
        }
    }
}
