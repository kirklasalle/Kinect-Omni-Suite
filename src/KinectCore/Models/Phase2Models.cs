using System;
using System.Collections.Generic;
using System.Windows.Media.Media3D;
using Microsoft.Kinect;

namespace KinectCore.Models
{
    public sealed class AnatomyMeshData
    {
        public string Name { get; set; }
        public string Layer { get; set; }
        public int BoneCount { get; set; } = 1;
        public int VertexCount { get; set; }
        public int TriangleCount { get; set; }
        public float[] Min { get; set; }
        public float[] Size { get; set; }
        public float[] Center { get; set; }
        public float[] AnchorA { get; set; }
        public float[] AnchorB { get; set; }
        public Point3D[] Positions { get; set; }
        public int[] Indices { get; set; }
    }

    public sealed class AnatomyLabel
    {
        public string Title { get; set; }
        public string Layer { get; set; }
        public bool FollowsJaw { get; set; }
        public double AnchorX { get; set; }
        public double AnchorY { get; set; }
        public double AnchorZ { get; set; }
    }

    public sealed class AnatomyAssetPack
    {
        public Dictionary<string, AnatomyMeshData> HeadAndHandMeshes { get; } = new Dictionary<string, AnatomyMeshData>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, AnatomyMeshData> BodySegmentMeshes { get; } = new Dictionary<string, AnatomyMeshData>(StringComparer.OrdinalIgnoreCase);
        public List<AnatomyLabel> Labels { get; } = new List<AnatomyLabel>();
        public Point3D JawPivot { get; set; }
        public int TotalBodyTriangles { get; set; }
        public bool IsLoaded { get; set; }
    }

    public sealed class JointPointData
    {
        public JointType JointType { get; set; }
        public JointTrackingState TrackingState { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float ColorX { get; set; }
        public float ColorY { get; set; }
    }

    public sealed class JointAngleSnapshot
    {
        public double LeftShoulderDeg { get; set; }
        public double RightShoulderDeg { get; set; }
        public double LeftElbowDeg { get; set; }
        public double RightElbowDeg { get; set; }
        public double LeftHipDeg { get; set; }
        public double RightHipDeg { get; set; }
        public double LeftKneeDeg { get; set; }
        public double RightKneeDeg { get; set; }
        public double NeckInclinationDeg { get; set; }
        public double ShoulderTiltDeg { get; set; }
        public bool HasInferredJoints { get; set; }
    }

    public sealed class FaceTelemetryData
    {
        public bool TrackSuccessful { get; set; }
        public double PitchDeg { get; set; }
        public double YawDeg { get; set; }
        public double RollDeg { get; set; }
        public float TranslationX { get; set; }
        public float TranslationY { get; set; }
        public float TranslationZ { get; set; }

        public float JawLower { get; set; }
        public float LipRaiser { get; set; }
        public float LipStretcher { get; set; }
        public float BrowLower { get; set; }
        public float LipCornerDepressor { get; set; }
        public float BrowRaiser { get; set; }

        public int FaceRectX { get; set; }
        public int FaceRectY { get; set; }
        public int FaceRectW { get; set; }
        public int FaceRectH { get; set; }
    }

    public sealed class BodyFrameData
    {
        public bool HasTrackedSkeleton { get; set; }
        public int PrimaryTrackingId { get; set; }
        public int TrackedSkeletonCount { get; set; }
        public int PositionOnlyCount { get; set; }
        public float NearestCandidateMeters { get; set; }
        public string TrackingHint { get; set; }
        public Dictionary<JointType, JointPointData> Joints { get; } = new Dictionary<JointType, JointPointData>();
        public JointAngleSnapshot JointAngles { get; set; } = new JointAngleSnapshot();
        public FaceTelemetryData Face { get; set; } = new FaceTelemetryData();
        public float LeftHandNormX { get; set; } = 0.25f;
        public float LeftHandNormY { get; set; } = 0.55f;
        public float RightHandNormX { get; set; } = 0.75f;
        public float RightHandNormY { get; set; } = 0.55f;
        public bool LeftHandGripped { get; set; }
        public bool RightHandGripped { get; set; }
        public long TimestampMs { get; set; }
        public bool IsRecording { get; set; }
        public int RecordedFrames { get; set; }
    }

    public enum GreenScreenBackdrop
    {
        TransparentCheckerboard,
        ChromaGreen,
        ChromaBlue,
        DarkStudio,
        DeepCyanGrid
    }

    public sealed class MatteFrameData
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public byte[] Bgra32Pixels { get; set; }
        public int TrackedUserId { get; set; }
        public bool IsActive { get; set; }
        public string StatusMessage { get; set; }
    }

    public enum SpeechRuntimeOption
    {
        /// <summary>Option 3 (DEFAULT): Local AI / Whisper 16 kHz / 16-bit / Mono PCM ring-buffer hook.</summary>
        LocalAiWhisperPcm,
        /// <summary>Option 2: Microsoft Speech Platform v11 + Kinect English Acoustic Model.</summary>
        KinectSpeechV11,
        /// <summary>Option 1: Windows Built-in System.Speech.Recognition.</summary>
        WindowsSystemSpeech
    }

    public sealed class SpeechRecognitionEvent
    {
        public string Text { get; set; }
        public string CommandTag { get; set; }
        public double Confidence { get; set; }
        public SpeechRuntimeOption Engine { get; set; }
        public double SoundAngleDeg { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public sealed class AudioTelemetryData
    {
        public double BeamAngleDeg { get; set; }
        public double SourceAngleDeg { get; set; }
        public double SourceConfidence { get; set; }
        public double RmsLevel { get; set; }
        public float[] WaveformSamples { get; set; }
        public int PcmBufferedMs { get; set; }
        public bool VadActive { get; set; }
        public SpeechRuntimeOption ActiveSpeechRuntime { get; set; } = SpeechRuntimeOption.LocalAiWhisperPcm;
        public string ActiveRuntimeStatus { get; set; } = "PCM Ring-Buffer Ready (Default)";
        public int AudioReArmCount { get; set; }
        public bool EchoCancellationEnabled { get; set; } = true;
        public bool NoiseSuppressionEnabled { get; set; } = true;
        public string VoiceResponseHookStatus { get; set; } = "Awaiting Hollywood TTS Selection";
    }

    public enum AdaptiveZoneState
    {
        FarAttract,
        MidGesture,
        NearTouch
    }

    public sealed class InteractionTelemetryData
    {
        public AdaptiveZoneState Zone { get; set; } = AdaptiveZoneState.MidGesture;
        public double PrimaryDistanceMeters { get; set; } = 1.6;
        public double HandX { get; set; } = 0.5;
        public double HandY { get; set; } = 0.5;
        public double PressExtent { get; set; }
        public bool IsGripped { get; set; }
        public bool HasHandPointer { get; set; }
        public bool VoiceOnlySunlightFallback { get; set; }
        public double CalibrationOffsetX { get; set; }
        public double CalibrationOffsetY { get; set; }
        public string LastAction { get; set; } = "Ready";
    }

    public enum FusionPreset
    {
        HandheldOrbitObject,
        ExperimentalTurntable,
        PortraitHeadBust,
        RoomCorner
    }

    public enum FusionRenderMode
    {
        ShadedSurface,
        SurfaceNormals,
        ColorizedVolume
    }

    public enum FusionExportFormat
    {
        PlyColored,
        Obj,
        StlBinary
    }

    public sealed class FusionTelemetryData
    {
        public bool IsScanning { get; set; }
        public bool IsPaused { get; set; }
        public FusionPreset Preset { get; set; } = FusionPreset.HandheldOrbitObject;
        public FusionRenderMode RenderMode { get; set; } = FusionRenderMode.ShadedSurface;
        public float AlignmentEnergy { get; set; }
        public bool TrackingHealthy { get; set; } = true;
        public int FramesIntegrated { get; set; }
        public float MinDepthClip { get; set; } = 0.4f;
        public float MaxDepthClip { get; set; } = 1.8f;
        public float VoxelsPerMeter { get; set; } = 384f;
        public bool PoseFinderEnabled { get; set; } = true;
        public string StatusMessage { get; set; } = "Ready — GTX 1050 Ti AMP Volume";
        public string LastExportPath { get; set; }
    }
}
