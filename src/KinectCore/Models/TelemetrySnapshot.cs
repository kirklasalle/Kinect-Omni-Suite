using System.Runtime.Serialization;

namespace KinectCore.Models
{
    /// <summary>
    /// Unified telemetry snapshot DTO shared by the WPF HUD and future Phase 3 REST/MCP endpoints.
    /// </summary>
    [DataContract]
    public sealed class TelemetrySnapshot
    {
        [DataMember] public SensorConnectionState ConnectionState { get; set; }
        [DataMember] public PhysicalSetupProfile ActiveProfile { get; set; }
        [DataMember] public ColorVisualMode ColorMode { get; set; }
        [DataMember] public DepthResolutionMode DepthResolution { get; set; }
        [DataMember] public DepthRenderMode DepthRenderMode { get; set; }

        [DataMember] public double ColorFps { get; set; }
        [DataMember] public double DepthFps { get; set; }
        [DataMember] public double SkeletonFps { get; set; }

        [DataMember] public int ActiveUsers { get; set; }
        [DataMember] public double PrimaryUserDistanceMeters { get; set; }

        [DataMember] public int ElevationAngle { get; set; }
        [DataMember] public int TargetElevationAngle { get; set; }
        [DataMember] public bool IsTiltCoolingDown { get; set; }
        [DataMember] public int TiltCooldownRemainingMs { get; set; }

        [DataMember] public float AccelX { get; set; }
        [DataMember] public float AccelY { get; set; }
        [DataMember] public float AccelZ { get; set; }
        [DataMember] public double PitchDegrees { get; set; }
        [DataMember] public double RollDegrees { get; set; }

        [DataMember] public bool NearModeEnabled { get; set; }
        [DataMember] public bool SeatedModeEnabled { get; set; }
        [DataMember] public bool SkeletonEnabled { get; set; }
        [DataMember] public bool IrEmitterOff { get; set; }

        [DataMember] public bool IrWashoutWarning { get; set; }
        [DataMember] public bool TooNearWarning { get; set; }

        [DataMember] public UsbHealthLevel UsbHealthLevel { get; set; }
        [DataMember] public string UsbHealthMessage { get; set; }

        [DataMember] public double MemoryMb { get; set; }
        [DataMember] public string StatusMessage { get; set; }
    }
}
