namespace KinectCore.Models
{
    /// <summary>
    /// One-click physical setup profiles matching real-world Kinect v1 operating modes.
    /// </summary>
    public enum PhysicalSetupProfile
    {
        Desk,
        FullRoom,
        Handheld3DScan
    }

    /// <summary>
    /// Mutually exclusive CMOS imager modes on Kinect v1 (Color RGB vs Active Infrared).
    /// </summary>
    public enum ColorVisualMode
    {
        Rgb640x480Fps30,
        Rgb1280x960Fps12,
        Infrared640x480Fps30,
        Off
    }

    /// <summary>
    /// Depth stream resolution and frame rate options.
    /// </summary>
    public enum DepthResolutionMode
    {
        Res640x480Fps30,
        Res320x240Fps30
    }

    /// <summary>
    /// Depth viewport visualization styles.
    /// </summary>
    public enum DepthRenderMode
    {
        Colorized,
        GrayscaleRawMm,
        PlayerIndex,
        CoordinateMappedOverlay
    }

    /// <summary>
    /// Pre-tuned Kinect skeleton smoothing profiles.
    /// </summary>
    public enum SkeletonSmoothingPreset
    {
        Responsive,
        Balanced,
        SilkySmooth
    }

    /// <summary>
    /// Sensor lifecycle and connection state.
    /// </summary>
    public enum SensorConnectionState
    {
        Disconnected,
        Initializing,
        Connected,
        AppConflict,
        DemoSynthetic,
        Error
    }

    /// <summary>
    /// USB 2.0 bandwidth and frame-rate health rating.
    /// </summary>
    public enum UsbHealthLevel
    {
        Healthy,
        Advisory,
        Degraded
    }

    /// <summary>
    /// Severity level for structured engine event logs.
    /// </summary>
    public enum EngineLogLevel
    {
        Info,
        Warning,
        Fault
    }
}
