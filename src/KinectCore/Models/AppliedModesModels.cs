using System;
using System.Collections.Generic;

namespace KinectCore.Models
{
    /// <summary>
    /// Active applied mini-app mode inside Workspace 7 (Ideas C, D, E, F1, F2).
    /// </summary>
    public enum AppliedModeKind
    {
        DeskCompanion,
        WorkshopDisplay,
        SpatialSentry,
        RehabKinetics,
        InteractiveArt
    }

    public enum RehabDrillKind
    {
        SquatDepth,
        ShoulderAbduction,
        ElbowFlexion,
        PostureSymmetry
    }

    /// <summary>Idea C — Smart Desk Companion state.</summary>
    public sealed class DeskCompanionState
    {
        public bool IsCalibrated { get; set; }
        public double PostureScore { get; set; } = 100.0;
        public bool SlouchAlertActive { get; set; }
        public bool TooNearLeaningIn { get; set; }
        public double DistanceMeters { get; set; }
        public double EyeStrainMinutes { get; set; }
        public double SessionSeconds { get; set; }
        public double AbsenceSeconds { get; set; }
        public bool AutoTiltEnabled { get; set; } = true;
        public bool AutoLockArmed { get; set; }
        public bool AutoLockTriggered { get; set; }
        public string StatusMessage { get; set; } = "Calibrate while sitting upright to lock 10-joint posture baseline.";
    }

    public sealed class WorkshopChecklistItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public bool IsChecked { get; set; }
    }

    /// <summary>Idea D — Hands-Free Workshop / Lab / Kitchen Command Display state.</summary>
    public sealed class WorkshopState
    {
        public string ActiveTimerName { get; set; } = "5m Epoxy Cure";
        public double RemainingSeconds { get; set; } = 300.0;
        public double TotalSeconds { get; set; } = 300.0;
        public bool IsTimerRunning { get; set; }
        public AdaptiveZoneState AdaptiveZone { get; set; } = AdaptiveZoneState.MidGesture;
        public double UiScaleFactor { get; set; } = 1.25;
        public bool VoiceOnlyFallback { get; set; }
        public List<WorkshopChecklistItem> Checklist { get; set; } = new List<WorkshopChecklistItem>();
        public string StatusMessage { get; set; } = "Workshop ready — say or tap timer preset.";
    }

    public sealed class SentryBlob
    {
        public double NormX { get; set; }
        public double NormY { get; set; }
        public double DepthMeters { get; set; }
        public double AngleDeg { get; set; }
        public double HeightMeters { get; set; }
        public double WidthMeters { get; set; }
    }

    public sealed class SentryEventEntry
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string Summary { get; set; }
        public double DepthMeters { get; set; }
        public double AngleDeg { get; set; }
        public bool AudioCorroborated { get; set; }
        public string SnapshotPath { get; set; }

        public override string ToString()
        {
            string audioTag = this.AudioCorroborated ? " +AUDIO" : string.Empty;
            return string.Format("[{0:HH:mm:ss}] {1} ({2:0.00}m, {3:+0;-0;0}°{4})",
                this.Timestamp, this.Summary, this.DepthMeters, this.AngleDeg, audioTag);
        }
    }

    /// <summary>Idea E — Spatial Night-Vision Sentry & 3D Motion Monitor state.</summary>
    public sealed class SpatialSentryState
    {
        public bool IsArmed { get; set; }
        public double MinDepthMeters { get; set; } = 0.8;
        public double MaxDepthMeters { get; set; } = 3.5;
        public double MinHeightMeters { get; set; } = 0.65;
        public double AudioSourceAngleDeg { get; set; }
        public double AudioConfidence { get; set; }
        public List<SentryBlob> ActiveBlobs { get; set; } = new List<SentryBlob>();
        public List<SentryEventEntry> RecentEvents { get; set; } = new List<SentryEventEntry>();
        public int TotalAlerts { get; set; }
        public string StatusMessage { get; set; } = "Disarmed — configure 3D tripwire zone (indoor 1–4 m).";
    }

    /// <summary>Idea F1 — Rehab & Fitness Form Kinetics (non-medical wellness reference).</summary>
    public sealed class RehabKineticsState
    {
        public RehabDrillKind SelectedDrill { get; set; } = RehabDrillKind.ShoulderAbduction;
        public int RepCount { get; set; }
        public double LeftCurrentDeg { get; set; }
        public double RightCurrentDeg { get; set; }
        public double LeftPeakRomDeg { get; set; }
        public double RightPeakRomDeg { get; set; }
        public double SymmetryPercent { get; set; } = 100.0;
        public bool InferredFrameSkipped { get; set; }
        public int InferredSkippedCount { get; set; }
        public string PhaseLabel { get; set; } = "READY";
        public string StatusMessage { get; set; } = "Non-medical wellness reference — face sensor squarely or ~30° oblique.";
    }

    /// <summary>Idea F2 — Interactive Art & 6-User Spatial Instrument state.</summary>
    public sealed class InteractiveArtState
    {
        public int ActivePlayerCount { get; set; }
        public double MotionEnergy { get; set; }
        public double CentroidNormX { get; set; } = 0.5;
        public double CentroidNormY { get; set; } = 0.5;
        public int MidiNote { get; set; } = 60;
        public string MidiNoteName { get; set; } = "C4";
        public int MidiVelocity { get; set; }
        public bool[] ActivePlayerSlots { get; set; } = new bool[6];
        public string StatusMessage { get; set; } = "6-user PlayerIndex spatial instrument ready.";
    }

    /// <summary>Aggregated snapshot of all Workspace 7 applied modes.</summary>
    public sealed class AppliedModesSnapshot
    {
        public AppliedModeKind ActiveMode { get; set; } = AppliedModeKind.DeskCompanion;
        public DeskCompanionState Desk { get; set; } = new DeskCompanionState();
        public WorkshopState Workshop { get; set; } = new WorkshopState();
        public SpatialSentryState Sentry { get; set; } = new SpatialSentryState();
        public RehabKineticsState Rehab { get; set; } = new RehabKineticsState();
        public InteractiveArtState Art { get; set; } = new InteractiveArtState();
    }
}
