using System;
using System.Collections.Generic;

namespace KinectCore.Models
{
    public enum UpscaleTargetResolution
    {
        Hd720p,
        Fhd1080p,
        Qhd2K1440p
    }

    public enum UpscaleFramingMode
    {
        /// <summary>Native 4:3 — 960×720, 1440×1080, 1920×1440 (zero crop, zero stretch).</summary>
        Preserve4x3,
        /// <summary>16:9 Smart-Crop — 1280×720, 1920×1080, 2560×1440 (fills widescreen).</summary>
        SmartCrop16x9,
        /// <summary>16:9 Pillarbox — exact 1280×720, 1920×1080, 2560×1440 with dark sidebars.</summary>
        Pillarbox16x9
    }

    public enum UpscaleFrameKind
    {
        RgbVideo,
        PngSequence,
        ActiveIr,
        DepthEdgePreserving,
        RgbaGreenScreenMatte,
        PairedRgbDepth
    }

    public enum UpscaleQualityTier
    {
        /// <summary>Tier 1: Real-time shader-grade Lanczos + AMD RCAS (~2-15 ms/frame).</summary>
        Tier1_RealtimeShaderRcas,
        /// <summary>Tier 2: Fast neural CNN via DirectML on GTX 1050 Ti (realesr-general-x4v3 / SPAN).</summary>
        Tier2_FastNeuralDirectMl,
        /// <summary>Tier 3: World-class DIS Optical-Flow temporal fusion + tiled FP16 Real-ESRGAN / custom ONNX.</summary>
        Tier3_WorldClassTemporalMaster
    }

    public static class UpscaleGeometry
    {
        public static void ComputeOutputDimensions(
            UpscaleTargetResolution resolution,
            UpscaleFramingMode framing,
            out int width,
            out int height)
        {
            switch (resolution)
            {
                case UpscaleTargetResolution.Hd720p:
                    height = 720;
                    width = framing == UpscaleFramingMode.Preserve4x3 ? 960 : 1280;
                    break;
                case UpscaleTargetResolution.Qhd2K1440p:
                    height = 1440;
                    width = framing == UpscaleFramingMode.Preserve4x3 ? 1920 : 2560;
                    break;
                default: // Fhd1080p
                    height = 1080;
                    width = framing == UpscaleFramingMode.Preserve4x3 ? 1440 : 1920;
                    break;
            }
        }

        public static string FormatDimensions(UpscaleTargetResolution resolution, UpscaleFramingMode framing)
        {
            int w, h;
            ComputeOutputDimensions(resolution, framing, out w, out h);
            return string.Format("{0} × {1}", w, h);
        }
    }

    public sealed class UpscaleJobRequest
    {
        public string InputPath { get; set; } = string.Empty;
        public string OutputPath { get; set; } = string.Empty;
        public UpscaleTargetResolution TargetResolution { get; set; } = UpscaleTargetResolution.Fhd1080p;
        public UpscaleFramingMode FramingMode { get; set; } = UpscaleFramingMode.SmartCrop16x9;
        public UpscaleFrameKind FrameKind { get; set; } = UpscaleFrameKind.RgbVideo;
        public UpscaleQualityTier QualityTier { get; set; } = UpscaleQualityTier.Tier3_WorldClassTemporalMaster;
        public string ModelName { get; set; } = "RealESRGANx4_fp16.onnx";
        public bool EnableTemporalOpticalFlow { get; set; } = true;
        public double TemporalBlendStrength { get; set; } = 0.35;
        public double RcasSharpness { get; set; } = 0.35;
        public int TileSize { get; set; } = 384;
        public int TargetFps { get; set; } = 30;
    }

    public sealed class UpscaleJobStatus
    {
        public string JobId { get; set; } = string.Empty;
        public string State { get; set; } = "Idle";
        public double ProgressPercent { get; set; }
        public int CurrentFrame { get; set; }
        public int TotalFrames { get; set; }
        public double FramesPerSecond { get; set; }
        public double EtaSeconds { get; set; }
        public string OutputPath { get; set; } = string.Empty;
        public string BackendUsed { get; set; } = string.Empty;
        public string Message { get; set; } = "Ready — select input or record live Kinect frames.";
    }

    public sealed class SuperResolutionDaemonStatus
    {
        public bool DaemonConnected { get; set; }
        public bool DirectMlGpuAvailable { get; set; }
        public string ActiveProvider { get; set; } = "offline";
        public List<string> AvailableModels { get; set; } = new List<string>();
        public string StatusMessage { get; set; } = "Daemon offline (127.0.0.1:8183) — click LAUNCH DAEMON.";
    }

    public sealed class FrameRecordingStatus
    {
        public bool IsRecording { get; set; }
        public int FramesCaptured { get; set; }
        public string OutputFolder { get; set; } = string.Empty;
        public UpscaleFrameKind CaptureKind { get; set; } = UpscaleFrameKind.RgbVideo;
        public string StatusMessage { get; set; } = "Recorder idle.";
    }
}
