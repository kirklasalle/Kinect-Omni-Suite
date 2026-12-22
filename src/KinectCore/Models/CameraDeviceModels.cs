using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace KinectCore.Models
{
    public enum CameraDeviceKind
    {
        KinectV1Commercial,
        KinectV1Xbox360,
        StandardRgbWebcam,
        VirtualCamera,
        PhoneCameraBridge,
        SyntheticDemo
    }

    public enum WorkspaceReadinessLevel
    {
        /// <summary>Runs natively with full hardware support on this device.</summary>
        Native,
        /// <summary>Runs on RGB via optional DirectML AI or standard PC mic fallback.</summary>
        AiAugmented,
        /// <summary>Requires proprietary depth / IR / tilt / 4-mic hardware.</summary>
        HardwareRequired
    }

    [DataContract]
    public sealed class CameraFormatCapability
    {
        [DataMember] public int Width { get; set; }
        [DataMember] public int Height { get; set; }
        [DataMember] public double MaxFps { get; set; }
        [DataMember] public string PixelFormat { get; set; } = "RGB24";
        [DataMember] public string AspectRatioLabel { get; set; } = "4:3";
        [DataMember] public double Megapixels { get; set; }
        [DataMember] public double EstimatedBandwidthMbps { get; set; }

        public string DisplaySummary => string.Format("{0}×{1} @ {2:0.#} fps  [{3}]  {4}  ({5:0.1} Mbps)",
            this.Width, this.Height, this.MaxFps, this.PixelFormat, this.AspectRatioLabel, this.EstimatedBandwidthMbps);
    }

    [DataContract]
    public sealed class CameraControlCapability
    {
        [DataMember] public string Name { get; set; } = string.Empty;
        [DataMember] public bool Supported { get; set; }
        [DataMember] public int Min { get; set; }
        [DataMember] public int Max { get; set; }
        [DataMember] public int Step { get; set; }
        [DataMember] public int DefaultValue { get; set; }
        [DataMember] public bool SupportsAuto { get; set; }

        public string DisplaySummary => this.Supported
            ? string.Format("{0}: {1}..{2} (step {3}{4})", this.Name, this.Min, this.Max, this.Step, this.SupportsAuto ? ", Auto" : string.Empty)
            : this.Name + ": N/A";
    }

    [DataContract]
    public sealed class DeviceAssetMatrix
    {
        [DataMember] public bool HasRgb { get; set; }
        [DataMember] public bool HasMetricDepth { get; set; }
        [DataMember] public bool HasActiveInfrared { get; set; }
        [DataMember] public bool HasHardwareSkeleton { get; set; }
        [DataMember] public bool HasMotorizedTilt { get; set; }
        [DataMember] public bool HasAccelerometer { get; set; }
        [DataMember] public bool HasBeamformingMicArray { get; set; }
        [DataMember] public bool SupportsNearMode { get; set; }
        [DataMember] public bool SupportsManualCameraControls { get; set; }
        [DataMember] public bool CanUseAiMonocularDepth { get; set; } = true;
        [DataMember] public bool CanUseAiRgbPose { get; set; } = true;
    }

    [DataContract]
    public sealed class WorkspaceUtilizationEntry
    {
        [DataMember] public int WorkspaceIndex { get; set; }
        [DataMember] public string WorkspaceName { get; set; } = string.Empty;
        [DataMember] public WorkspaceReadinessLevel Readiness { get; set; }
        [DataMember] public string Reason { get; set; } = string.Empty;

        public string ReadinessBadge => this.Readiness == WorkspaceReadinessLevel.Native
            ? "NATIVE"
            : this.Readiness == WorkspaceReadinessLevel.AiAugmented ? "AI-AUGMENTED" : "HW REQUIRED";
    }

    [DataContract]
    public sealed class CameraDeviceProfile
    {
        [DataMember] public string DeviceId { get; set; } = string.Empty;
        [DataMember] public string FriendlyName { get; set; } = string.Empty;
        [DataMember] public string VendorName { get; set; } = "Unknown";
        [DataMember] public string UsbVid { get; set; } = string.Empty;
        [DataMember] public string UsbPid { get; set; } = string.Empty;
        [DataMember] public string BusType { get; set; } = "USB";
        [DataMember] public string DevicePath { get; set; } = string.Empty;
        [DataMember] public CameraDeviceKind Kind { get; set; }
        [DataMember] public bool IsAvailable { get; set; } = true;

        [DataMember] public string MaxResolutionLabel { get; set; } = "640×480";
        [DataMember] public double MaxFps { get; set; } = 30.0;
        [DataMember] public double PeakMegapixels { get; set; } = 0.31;

        [DataMember] public List<CameraFormatCapability> SupportedFormats { get; set; } = new List<CameraFormatCapability>();
        [DataMember] public List<CameraControlCapability> HardwareControls { get; set; } = new List<CameraControlCapability>();
        [DataMember] public DeviceAssetMatrix Assets { get; set; } = new DeviceAssetMatrix();
        [DataMember] public List<WorkspaceUtilizationEntry> WorkspaceMatrix { get; set; } = new List<WorkspaceUtilizationEntry>();
        [DataMember] public string TopRecommendation { get; set; } = string.Empty;

        public string ShortBadge => this.Kind == CameraDeviceKind.KinectV1Commercial ? "KINECT v1 (PRO)"
            : this.Kind == CameraDeviceKind.KinectV1Xbox360 ? "KINECT v1 (360)"
            : this.Kind == CameraDeviceKind.VirtualCamera ? "VIRTUAL CAM"
            : this.Kind == CameraDeviceKind.PhoneCameraBridge ? "PHONE BRIDGE"
            : this.Kind == CameraDeviceKind.SyntheticDemo ? "DEMO SIM"
            : "RGB WEBCAM";

        public override string ToString()
        {
            return this.FriendlyName;
        }
    }

    [DataContract]
    public sealed class AudioInputDeviceInfo
    {
        [DataMember] public int DeviceIndex { get; set; }
        [DataMember] public string Name { get; set; } = string.Empty;
        [DataMember] public int Channels { get; set; } = 1;
    }

    [DataContract]
    public sealed class CameraSystemAuditReport
    {
        [DataMember] public string InspectedAtUtc { get; set; } = DateTime.UtcNow.ToString("o");
        [DataMember] public List<CameraDeviceProfile> Devices { get; set; } = new List<CameraDeviceProfile>();
        [DataMember] public List<AudioInputDeviceInfo> AudioInputs { get; set; } = new List<AudioInputDeviceInfo>();
        [DataMember] public string ActiveDeviceId { get; set; } = string.Empty;
        [DataMember] public string Summary { get; set; } = string.Empty;
    }
}
