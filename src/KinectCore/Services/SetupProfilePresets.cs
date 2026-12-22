using KinectCore.Models;
using Microsoft.Kinect;

namespace KinectCore.Services
{
    public sealed class ProfileConfiguration
    {
        public PhysicalSetupProfile Profile { get; set; }
        public string DisplayName { get; set; }
        public string Summary { get; set; }
        public bool NearModeEnabled { get; set; }
        public bool SeatedModeEnabled { get; set; }
        public bool SkeletonEnabled { get; set; }
        public ColorVisualMode ColorMode { get; set; }
        public DepthResolutionMode DepthResolution { get; set; }
        public SkeletonSmoothingPreset SmoothingPreset { get; set; }
        public int RecommendedTiltAngle { get; set; }
    }

    public static class SetupProfilePresets
    {
        public static ProfileConfiguration Get(PhysicalSetupProfile profile)
        {
            switch (profile)
            {
                case PhysicalSetupProfile.Desk:
                    return new ProfileConfiguration
                    {
                        Profile = PhysicalSetupProfile.Desk,
                        DisplayName = "DESK",
                        Summary = "Near Mode (~0.4m) · Seated 10-Joint · Face/Audio Priority",
                        NearModeEnabled = true,
                        SeatedModeEnabled = true,
                        SkeletonEnabled = true,
                        ColorMode = ColorVisualMode.Rgb640x480Fps30,
                        DepthResolution = DepthResolutionMode.Res640x480Fps30,
                        SmoothingPreset = SkeletonSmoothingPreset.Balanced,
                        RecommendedTiltAngle = -10
                    };

                case PhysicalSetupProfile.Handheld3DScan:
                    return new ProfileConfiguration
                    {
                        Profile = PhysicalSetupProfile.Handheld3DScan,
                        DisplayName = "3D SCAN",
                        Summary = "Near/Default Toggle · Skeleton Paused for GPU Fusion Headroom",
                        NearModeEnabled = true,
                        SeatedModeEnabled = false,
                        SkeletonEnabled = false,
                        ColorMode = ColorVisualMode.Rgb640x480Fps30,
                        DepthResolution = DepthResolutionMode.Res640x480Fps30,
                        SmoothingPreset = SkeletonSmoothingPreset.Responsive,
                        RecommendedTiltAngle = 0
                    };

                default:
                    return new ProfileConfiguration
                    {
                        Profile = PhysicalSetupProfile.FullRoom,
                        DisplayName = "FULL-ROOM",
                        Summary = "Default Range (0.8-4.0m) · Standing 20-Joint · Adaptive/Gesture",
                        NearModeEnabled = false,
                        SeatedModeEnabled = false,
                        SkeletonEnabled = true,
                        ColorMode = ColorVisualMode.Rgb640x480Fps30,
                        DepthResolution = DepthResolutionMode.Res640x480Fps30,
                        SmoothingPreset = SkeletonSmoothingPreset.Balanced,
                        RecommendedTiltAngle = 0
                    };
            }
        }

        public static TransformSmoothParameters GetSmoothingParameters(SkeletonSmoothingPreset preset)
        {
            switch (preset)
            {
                case SkeletonSmoothingPreset.Responsive:
                    return new TransformSmoothParameters
                    {
                        Smoothing = 0.25f,
                        Correction = 0.7f,
                        Prediction = 0.3f,
                        JitterRadius = 0.04f,
                        MaxDeviationRadius = 0.04f
                    };

                case SkeletonSmoothingPreset.SilkySmooth:
                    return new TransformSmoothParameters
                    {
                        Smoothing = 0.7f,
                        Correction = 0.3f,
                        Prediction = 0.4f,
                        JitterRadius = 0.10f,
                        MaxDeviationRadius = 0.10f
                    };

                default:
                    return new TransformSmoothParameters
                    {
                        Smoothing = 0.5f,
                        Correction = 0.5f,
                        Prediction = 0.5f,
                        JitterRadius = 0.05f,
                        MaxDeviationRadius = 0.04f
                    };
            }
        }
    }
}
