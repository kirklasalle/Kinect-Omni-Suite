using System;
using System.Collections.Generic;
using System.Linq;
using KinectCore.Models;
using Microsoft.Kinect;

namespace KinectCore.Services
{
    /// <summary>
    /// Idea C — Smart Desk Companion engine.
    /// Uses calibrated Seated 10-joint baseline (Head + ShoulderCenter), guards against TooNear (&lt;40 cm)
    /// false absence locks, and issues discrete sit↔stand tilt adjustments with 3 s hold &amp; 20 s cooldown.
    /// </summary>
    public sealed class DeskCompanionEngine
    {
        private readonly object lockObj = new object();
        private double baselineHeadShoulderDeltaY = 0.22;
        private double baselineHeadZ = 0.95;
        private double baselineHeadY = 0.05;
        private bool isCalibrated;

        private bool slouchAlertActive;
        private bool tooNearLeaningIn;
        private double postureScore = 100.0;
        private double distanceMeters = 0.95;
        private double eyeStrainMinutes;
        private double sessionSeconds;
        private double absenceSeconds;
        private bool autoTiltEnabled = true;
        private bool autoLockArmed;
        private bool autoLockTriggered;
        private double sitStandHoldSeconds;
        private double tiltCooldownSeconds;
        private int lastPendingTiltDirection; // -1 sit, +1 stand, 0 none
        private string statusMessage = "Calibrate while sitting upright to lock 10-joint posture baseline.";

        public event Action<int> DiscreteTiltRequested;

        public bool AutoTiltEnabled
        {
            get { lock (this.lockObj) { return this.autoTiltEnabled; } }
            set { lock (this.lockObj) { this.autoTiltEnabled = value; } }
        }

        public bool AutoLockArmed
        {
            get { lock (this.lockObj) { return this.autoLockArmed; } }
            set { lock (this.lockObj) { this.autoLockArmed = value; if (!value) this.autoLockTriggered = false; } }
        }

        public void Calibrate(BodyFrameData body)
        {
            if (body == null || !body.HasTrackedSkeleton) return;
            JointPointData head;
            JointPointData shoulder;
            if (!body.Joints.TryGetValue(JointType.Head, out head) ||
                !body.Joints.TryGetValue(JointType.ShoulderCenter, out shoulder))
            {
                return;
            }

            lock (this.lockObj)
            {
                this.baselineHeadShoulderDeltaY = Math.Max(0.10, head.Y - shoulder.Y);
                this.baselineHeadZ = Math.Max(0.45, head.Z);
                this.baselineHeadY = head.Y;
                this.isCalibrated = true;
                this.postureScore = 100.0;
                this.slouchAlertActive = false;
                this.statusMessage = string.Format("Calibrated @ {0:0.00} m (ΔY={1:0.00} m).", this.baselineHeadZ, this.baselineHeadShoulderDeltaY);
            }
        }

        public void ResetSession()
        {
            lock (this.lockObj)
            {
                this.sessionSeconds = 0;
                this.eyeStrainMinutes = 0;
                this.absenceSeconds = 0;
                this.autoLockTriggered = false;
                this.statusMessage = "Desk session timer reset.";
            }
        }

        public DeskCompanionState Tick(BodyFrameData body, bool tooNearWarning, double primaryDistanceMeters, double dtSeconds)
        {
            double dt = Math.Max(0.0, Math.Min(1.0, dtSeconds));
            int? tiltToRequest = null;

            lock (this.lockObj)
            {
                if (this.tiltCooldownSeconds > 0)
                {
                    this.tiltCooldownSeconds = Math.Max(0.0, this.tiltCooldownSeconds - dt);
                }

                this.distanceMeters = primaryDistanceMeters;

                // Critical TooNear (<40 cm) guard: leaning close causes raw depth to drop to 0.
                // NEVER count TooNear as absent or trigger Auto-Lock.
                if (tooNearWarning)
                {
                    this.tooNearLeaningIn = true;
                    this.statusMessage = "TooNear (<40 cm) — Leaned in close (Auto-Lock suppressed)";
                    return this.BuildStateUnsafe();
                }

                this.tooNearLeaningIn = false;

                bool present = body != null && body.HasTrackedSkeleton;
                if (!present)
                {
                    this.absenceSeconds += dt;
                    this.sitStandHoldSeconds = 0;
                    this.lastPendingTiltDirection = 0;
                    if (this.autoLockArmed && this.absenceSeconds >= 30.0)
                    {
                        this.autoLockTriggered = true;
                        this.statusMessage = "User away >30 s — Auto-Lock signal active.";
                    }
                    else
                    {
                        this.statusMessage = string.Format("Away {0:0.0} s (Auto-Lock armed: {1}).", this.absenceSeconds, this.autoLockArmed ? "YES" : "NO");
                    }
                    return this.BuildStateUnsafe();
                }

                this.absenceSeconds = 0;
                this.autoLockTriggered = false;
                this.sessionSeconds += dt;
                this.eyeStrainMinutes = this.sessionSeconds / 60.0;

                JointPointData head;
                JointPointData shoulder;
                if (body.Joints.TryGetValue(JointType.Head, out head) &&
                    body.Joints.TryGetValue(JointType.ShoulderCenter, out shoulder))
                {
                    this.distanceMeters = head.Z > 0.05f ? head.Z : primaryDistanceMeters;
                    double deltaY = head.Y - shoulder.Y;
                    double slouchDrop = Math.Max(0.0, this.baselineHeadShoulderDeltaY - deltaY);
                    double forwardLean = Math.Max(0.0, this.baselineHeadZ - head.Z);

                    double penalty = (slouchDrop * 380.0) + (forwardLean * 110.0);
                    this.postureScore = Math.Max(0.0, Math.Min(100.0, 100.0 - penalty));
                    this.slouchAlertActive = this.postureScore < 70.0;

                    // Discrete sit ↔ stand auto-tilt only when |ΔHead.Y| > 0.22 m held ≥3 s with ≥20 s cooldown
                    if (this.autoTiltEnabled && this.isCalibrated && this.tiltCooldownSeconds <= 0)
                    {
                        double headShiftY = head.Y - this.baselineHeadY;
                        int dir = Math.Abs(headShiftY) > 0.22 ? (headShiftY > 0 ? 1 : -1) : 0;
                        if (dir != 0 && dir == this.lastPendingTiltDirection)
                        {
                            this.sitStandHoldSeconds += dt;
                            if (this.sitStandHoldSeconds >= 3.0)
                            {
                                tiltToRequest = dir > 0 ? 6 : -10;
                                this.sitStandHoldSeconds = 0;
                                this.lastPendingTiltDirection = 0;
                                this.tiltCooldownSeconds = 20.0;
                                this.statusMessage = dir > 0 ? "Standing detected — discrete tilt up (+6°)." : "Seated detected — discrete tilt down (-10°).";
                            }
                        }
                        else
                        {
                            this.lastPendingTiltDirection = dir;
                            this.sitStandHoldSeconds = dir != 0 ? dt : 0;
                        }
                    }

                    if (!tiltToRequest.HasValue)
                    {
                        this.statusMessage = this.slouchAlertActive
                            ? string.Format("Slouch alert ({0:0}/100) — sit upright / pull shoulders back.", this.postureScore)
                            : string.Format("Posture nominal ({0:0}/100) · Distance {1:0.00} m.", this.postureScore, this.distanceMeters);
                    }
                }

                var state = this.BuildStateUnsafe();
                if (tiltToRequest.HasValue)
                {
                    this.DiscreteTiltRequested?.Invoke(tiltToRequest.Value);
                }
                return state;
            }
        }

        public DeskCompanionState GetState()
        {
            lock (this.lockObj) { return this.BuildStateUnsafe(); }
        }

        private DeskCompanionState BuildStateUnsafe()
        {
            return new DeskCompanionState
            {
                IsCalibrated = this.isCalibrated,
                PostureScore = Math.Round(this.postureScore, 1),
                SlouchAlertActive = this.slouchAlertActive,
                TooNearLeaningIn = this.tooNearLeaningIn,
                DistanceMeters = Math.Round(this.distanceMeters, 2),
                EyeStrainMinutes = Math.Round(this.eyeStrainMinutes, 1),
                SessionSeconds = Math.Round(this.sessionSeconds, 1),
                AbsenceSeconds = Math.Round(this.absenceSeconds, 1),
                AutoTiltEnabled = this.autoTiltEnabled,
                AutoLockArmed = this.autoLockArmed,
                AutoLockTriggered = this.autoLockTriggered,
                StatusMessage = this.statusMessage
            };
        }
    }

    /// <summary>
    /// Idea D — Hands-Free Workshop / Lab / Kitchen Command Display engine.
    /// Provides preset timers, touchless checklist items, adaptive distance UI scaling,
    /// and automatic sunlight IR washout Voice-Only fallback.
    /// </summary>
    public sealed class WorkshopDisplayEngine
    {
        private readonly object lockObj = new object();
        private string activeTimerName = "5m Epoxy Cure";
        private double remainingSeconds = 300.0;
        private double totalSeconds = 300.0;
        private bool isTimerRunning;
        private AdaptiveZoneState adaptiveZone = AdaptiveZoneState.MidGesture;
        private double uiScaleFactor = 1.25;
        private bool voiceOnlyFallback;
        private string statusMessage = "Workshop ready — select preset or wave to interact.";
        private readonly List<WorkshopChecklistItem> checklist = new List<WorkshopChecklistItem>
        {
            new WorkshopChecklistItem { Id = "prep", Title = "Clear bench & verify ventilation", IsChecked = false },
            new WorkshopChecklistItem { Id = "ppe", Title = "Safety glasses & nitrile gloves on", IsChecked = false },
            new WorkshopChecklistItem { Id = "mix", Title = "Measure ratio & mix thoroughly", IsChecked = false },
            new WorkshopChecklistItem { Id = "clamp", Title = "Clamp assembly & start cure timer", IsChecked = false }
        };

        public void SelectPreset(string presetName, double seconds)
        {
            lock (this.lockObj)
            {
                this.activeTimerName = string.IsNullOrWhiteSpace(presetName) ? "Shop Timer" : presetName;
                this.totalSeconds = Math.Max(1.0, seconds);
                this.remainingSeconds = this.totalSeconds;
                this.isTimerRunning = false;
                this.statusMessage = string.Format("Loaded {0} ({1:0}s).", this.activeTimerName, this.totalSeconds);
            }
        }

        public void StartPauseTimer()
        {
            lock (this.lockObj)
            {
                if (this.remainingSeconds <= 0) this.remainingSeconds = this.totalSeconds;
                this.isTimerRunning = !this.isTimerRunning;
                this.statusMessage = this.isTimerRunning ? this.activeTimerName + " running." : this.activeTimerName + " paused.";
            }
        }

        public void ResetTimer()
        {
            lock (this.lockObj)
            {
                this.remainingSeconds = this.totalSeconds;
                this.isTimerRunning = false;
                this.statusMessage = this.activeTimerName + " reset.";
            }
        }

        public void ToggleChecklistItem(string id)
        {
            lock (this.lockObj)
            {
                var item = this.checklist.FirstOrDefault(c => c.Id == id);
                if (item != null)
                {
                    item.IsChecked = !item.IsChecked;
                    this.statusMessage = (item.IsChecked ? "Checked: " : "Unchecked: ") + item.Title;
                }
            }
        }

        public WorkshopState Tick(AdaptiveZoneState zone, bool irWashoutWarning, double dtSeconds)
        {
            double dt = Math.Max(0.0, Math.Min(1.0, dtSeconds));
            lock (this.lockObj)
            {
                this.adaptiveZone = zone;
                switch (zone)
                {
                    case AdaptiveZoneState.NearTouch: this.uiScaleFactor = 1.0; break;
                    case AdaptiveZoneState.FarAttract: this.uiScaleFactor = 1.55; break;
                    default: this.uiScaleFactor = 1.25; break;
                }

                this.voiceOnlyFallback = irWashoutWarning;
                if (this.isTimerRunning)
                {
                    this.remainingSeconds = Math.Max(0.0, this.remainingSeconds - dt);
                    if (this.remainingSeconds <= 0.0)
                    {
                        this.isTimerRunning = false;
                        this.statusMessage = this.activeTimerName + " COMPLETE!";
                    }
                }

                if (this.voiceOnlyFallback)
                {
                    this.statusMessage = "Sunlight / IR washout detected — Voice-Only Fallback ACTIVE.";
                }

                return this.BuildStateUnsafe();
            }
        }

        public WorkshopState GetState()
        {
            lock (this.lockObj) { return this.BuildStateUnsafe(); }
        }

        private WorkshopState BuildStateUnsafe()
        {
            return new WorkshopState
            {
                ActiveTimerName = this.activeTimerName,
                RemainingSeconds = Math.Round(this.remainingSeconds, 1),
                TotalSeconds = this.totalSeconds,
                IsTimerRunning = this.isTimerRunning,
                AdaptiveZone = this.adaptiveZone,
                UiScaleFactor = this.uiScaleFactor,
                VoiceOnlyFallback = this.voiceOnlyFallback,
                Checklist = this.checklist.Select(c => new WorkshopChecklistItem { Id = c.Id, Title = c.Title, IsChecked = c.IsChecked }).ToList(),
                StatusMessage = this.statusMessage
            };
        }
    }

    /// <summary>
    /// Idea E — Spatial Night-Vision Sentry & 3D Motion Monitor engine.
    /// Operates over 58.5° horizontal FOV (indoor 1–4 m), applies a vertical height pet filter,
    /// corroborates audio bearing when confidence ≥ 0.45 and |Δangle| ≤ 22°, and enforces a 5 s event cooldown.
    /// </summary>
    public sealed class SpatialSentryEngine
    {
        public const double HorizontalFovDeg = 58.5;
        public const double VerticalFovDeg = 45.6;

        private readonly object lockObj = new object();
        private bool isArmed;
        private double minDepthMeters = 0.8;
        private double maxDepthMeters = 3.5;
        private double minHeightMeters = 0.65;
        private double audioAngleDeg;
        private double audioConfidence;
        private int totalAlerts;
        private DateTime lastAlertUtc = DateTime.MinValue;
        private List<SentryBlob> activeBlobs = new List<SentryBlob>();
        private readonly List<SentryEventEntry> recentEvents = new List<SentryEventEntry>();
        private string statusMessage = "Disarmed — indoor 1–4 m monitoring only (not a life-safety system).";

        public Func<string> SnapshotCallback { get; set; }

        public bool IsArmed
        {
            get { lock (this.lockObj) { return this.isArmed; } }
            set
            {
                lock (this.lockObj)
                {
                    this.isArmed = value;
                    this.statusMessage = value
                        ? string.Format("ARMED ({0:0.0}–{1:0.0} m, min height {2:0.00} m).", this.minDepthMeters, this.maxDepthMeters, this.minHeightMeters)
                        : "Disarmed — monitoring paused.";
                }
            }
        }

        public double MinDepthMeters
        {
            get { lock (this.lockObj) { return this.minDepthMeters; } }
            set { lock (this.lockObj) { this.minDepthMeters = Math.Max(0.4, Math.Min(3.8, value)); } }
        }

        public double MaxDepthMeters
        {
            get { lock (this.lockObj) { return this.maxDepthMeters; } }
            set { lock (this.lockObj) { this.maxDepthMeters = Math.Max(this.minDepthMeters + 0.2, Math.Min(4.5, value)); } }
        }

        public double MinHeightMeters
        {
            get { lock (this.lockObj) { return this.minHeightMeters; } }
            set { lock (this.lockObj) { this.minHeightMeters = Math.Max(0.1, Math.Min(2.0, value)); } }
        }

        public void ClearEvents()
        {
            lock (this.lockObj)
            {
                this.recentEvents.Clear();
                this.totalAlerts = 0;
            }
        }

        /// <summary>
        /// Evaluates a live/synthetic depth frame for 3D tripwire intrusions.
        /// </summary>
        public SpatialSentryState ProcessDepthFrame(DepthFrameBuffer depth, double soundAngleDeg, double soundConfidence)
        {
            var blobs = new List<SentryBlob>();
            double minD, maxD, minH;
            bool armed;
            lock (this.lockObj)
            {
                minD = this.minDepthMeters;
                maxD = this.maxDepthMeters;
                minH = this.minHeightMeters;
                armed = this.isArmed;
                this.audioAngleDeg = soundAngleDeg;
                this.audioConfidence = soundConfidence;
            }

            if (depth != null && depth.RawPixels != null && depth.Width > 0 && depth.Height > 0)
            {
                // Grid downsample (8x6 cells) scanning PlayerIndex first, then depth range density
                const int step = 8;
                var clusterMinY = new Dictionary<int, int>();
                var clusterMaxY = new Dictionary<int, int>();
                var clusterSumX = new Dictionary<int, long>();
                var clusterSumD = new Dictionary<int, double>();
                var clusterCount = new Dictionary<int, int>();

                int minMm = (int)(minD * 1000.0);
                int maxMm = (int)(maxD * 1000.0);

                for (int y = 0; y < depth.Height; y += step)
                {
                    int row = y * depth.Width;
                    for (int x = 0; x < depth.Width; x += step)
                    {
                        DepthImagePixel px = depth.RawPixels[row + x];
                        if (px.PlayerIndex <= 0) continue;
                        if (px.Depth < minMm || px.Depth > maxMm) continue;

                        int key = px.PlayerIndex;
                        if (!clusterCount.ContainsKey(key))
                        {
                            clusterCount[key] = 0;
                            clusterMinY[key] = y;
                            clusterMaxY[key] = y;
                            clusterSumX[key] = 0;
                            clusterSumD[key] = 0;
                        }
                        clusterCount[key]++;
                        if (y < clusterMinY[key]) clusterMinY[key] = y;
                        if (y > clusterMaxY[key]) clusterMaxY[key] = y;
                        clusterSumX[key] += x;
                        clusterSumD[key] += px.Depth * 0.001;
                    }
                }

                double tanHalfV = Math.Tan((VerticalFovDeg * 0.5) * Math.PI / 180.0);
                foreach (var kv in clusterCount)
                {
                    if (kv.Value < 12) continue;
                    int id = kv.Key;
                    double avgD = clusterSumD[id] / kv.Value;
                    double avgX = (clusterSumX[id] / (double)kv.Value) / depth.Width;
                    double spanYNorm = Math.Max(0.0, (clusterMaxY[id] - clusterMinY[id]) / (double)depth.Height);
                    double estHeightMeters = spanYNorm * (2.0 * avgD * tanHalfV);

                    if (estHeightMeters < minH) continue; // Pet / low-object filter

                    double angleDeg = (avgX - 0.5) * HorizontalFovDeg;
                    blobs.Add(new SentryBlob
                    {
                        NormX = Math.Round(avgX, 3),
                        NormY = Math.Round((avgD - 0.4) / 4.0, 3),
                        DepthMeters = Math.Round(avgD, 2),
                        AngleDeg = Math.Round(angleDeg, 1),
                        HeightMeters = Math.Round(estHeightMeters, 2),
                        WidthMeters = Math.Round(Math.Max(0.25, estHeightMeters * 0.35), 2)
                    });
                }
            }

            return this.EvaluateBlobs(blobs, soundAngleDeg, soundConfidence, armed, minD, maxD, minH);
        }

        /// <summary>
        /// Evaluates pre-extracted spatial blobs (also directly unit-testable).
        /// </summary>
        public SpatialSentryState EvaluateBlobs(IList<SentryBlob> candidates, double soundAngleDeg, double soundConfidence, bool forceArmedEvaluation = false)
        {
            double minD, maxD, minH;
            bool armed;
            lock (this.lockObj)
            {
                minD = this.minDepthMeters;
                maxD = this.maxDepthMeters;
                minH = this.minHeightMeters;
                armed = forceArmedEvaluation || this.isArmed;
                this.audioAngleDeg = soundAngleDeg;
                this.audioConfidence = soundConfidence;
            }

            var accepted = new List<SentryBlob>();
            if (candidates != null)
            {
                foreach (var b in candidates)
                {
                    if (b.DepthMeters >= minD && b.DepthMeters <= maxD && b.HeightMeters >= minH)
                    {
                        accepted.Add(b);
                    }
                }
            }

            return this.EvaluateBlobs(accepted, soundAngleDeg, soundConfidence, armed, minD, maxD, minH);
        }

        private SpatialSentryState EvaluateBlobs(List<SentryBlob> filteredBlobs, double soundAngleDeg, double soundConfidence, bool armed, double minD, double maxD, double minH)
        {
            lock (this.lockObj)
            {
                this.activeBlobs = filteredBlobs;
                if (armed && filteredBlobs.Count > 0)
                {
                    var primary = filteredBlobs.OrderBy(b => b.DepthMeters).First();
                    bool audioMatched = soundConfidence >= 0.45 && Math.Abs(soundAngleDeg - primary.AngleDeg) <= 22.0;
                    if ((DateTime.UtcNow - this.lastAlertUtc).TotalSeconds >= 5.0)
                    {
                        this.lastAlertUtc = DateTime.UtcNow;
                        this.totalAlerts++;
                        string snapPath = null;
                        try
                        {
                            if (this.SnapshotCallback != null) snapPath = this.SnapshotCallback();
                        }
                        catch { }

                        var evt = new SentryEventEntry
                        {
                            Timestamp = DateTime.Now,
                            Summary = audioMatched ? "Motion + Audio Alert" : "3D Tripwire Breach",
                            DepthMeters = primary.DepthMeters,
                            AngleDeg = primary.AngleDeg,
                            AudioCorroborated = audioMatched,
                            SnapshotPath = snapPath
                        };
                        this.recentEvents.Insert(0, evt);
                        if (this.recentEvents.Count > 40) this.recentEvents.RemoveAt(this.recentEvents.Count - 1);
                        this.statusMessage = evt.ToString();
                    }
                }
                else if (armed)
                {
                    this.statusMessage = string.Format("ARMED & CLEAR ({0:0.0}–{1:0.0} m · pet filter ≥{2:0.00} m).", minD, maxD, minH);
                }

                return this.BuildStateUnsafe();
            }
        }

        public SpatialSentryState GetState()
        {
            lock (this.lockObj) { return this.BuildStateUnsafe(); }
        }

        private SpatialSentryState BuildStateUnsafe()
        {
            return new SpatialSentryState
            {
                IsArmed = this.isArmed,
                MinDepthMeters = this.minDepthMeters,
                MaxDepthMeters = this.maxDepthMeters,
                MinHeightMeters = this.minHeightMeters,
                AudioSourceAngleDeg = Math.Round(this.audioAngleDeg, 1),
                AudioConfidence = Math.Round(this.audioConfidence, 2),
                ActiveBlobs = new List<SentryBlob>(this.activeBlobs),
                RecentEvents = new List<SentryEventEntry>(this.recentEvents),
                TotalAlerts = this.totalAlerts,
                StatusMessage = this.statusMessage
            };
        }
    }

    /// <summary>
    /// Idea F1 — Rehab & Fitness Form Kinetics engine (non-medical wellness reference only).
    /// Counts reps, tracks Left/Right Peak ROM, computes bilateral symmetry, and STRICTLY skips
    /// frames flagged with HasInferredJoints to avoid polluting rep/ROM metrics.
    /// </summary>
    public sealed class RehabKineticsEngine
    {
        private readonly object lockObj = new object();
        private RehabDrillKind selectedDrill = RehabDrillKind.ShoulderAbduction;
        private int repCount;
        private double leftCurrentDeg;
        private double rightCurrentDeg;
        private double leftPeakRomDeg;
        private double rightPeakRomDeg;
        private double symmetryPercent = 100.0;
        private bool inferredFrameSkipped;
        private int inferredSkippedCount;
        private bool inActiveRepPhase;
        private string phaseLabel = "READY";
        private string statusMessage = "Non-medical wellness reference — face sensor squarely or ~30° oblique.";

        public RehabDrillKind SelectedDrill
        {
            get { lock (this.lockObj) { return this.selectedDrill; } }
            set
            {
                lock (this.lockObj)
                {
                    if (this.selectedDrill != value)
                    {
                        this.selectedDrill = value;
                        this.ResetSessionUnsafe();
                    }
                }
            }
        }

        public void ResetSession()
        {
            lock (this.lockObj) { this.ResetSessionUnsafe(); }
        }

        private void ResetSessionUnsafe()
        {
            this.repCount = 0;
            this.leftCurrentDeg = 0;
            this.rightCurrentDeg = 0;
            this.leftPeakRomDeg = 0;
            this.rightPeakRomDeg = 0;
            this.symmetryPercent = 100.0;
            this.inferredFrameSkipped = false;
            this.inferredSkippedCount = 0;
            this.inActiveRepPhase = false;
            this.phaseLabel = "READY";
            this.statusMessage = "Session reset — drill: " + this.selectedDrill;
        }

        public RehabKineticsState ProcessBodyFrame(BodyFrameData body)
        {
            lock (this.lockObj)
            {
                if (body == null || !body.HasTrackedSkeleton || body.JointAngles == null)
                {
                    this.inferredFrameSkipped = false;
                    return this.BuildStateUnsafe();
                }

                // Mandatory guard: skip inferred joints so ROM & reps stay trustworthy.
                if (body.JointAngles.HasInferredJoints)
                {
                    this.inferredFrameSkipped = true;
                    this.inferredSkippedCount++;
                    this.phaseLabel = "INFERRED SKIP";
                    this.statusMessage = "Frame skipped: inferred joint detected (adjust angle or lighting).";
                    return this.BuildStateUnsafe();
                }

                this.inferredFrameSkipped = false;
                JointAngleSnapshot a = body.JointAngles;
                double leftVal;
                double rightVal;
                double enterThreshold;
                double exitThreshold;

                switch (this.selectedDrill)
                {
                    case RehabDrillKind.SquatDepth:
                        leftVal = 180.0 - a.LeftKneeDeg;
                        rightVal = 180.0 - a.RightKneeDeg;
                        enterThreshold = 60.0;
                        exitThreshold = 25.0;
                        break;
                    case RehabDrillKind.ElbowFlexion:
                        leftVal = 180.0 - a.LeftElbowDeg;
                        rightVal = 180.0 - a.RightElbowDeg;
                        enterThreshold = 85.0;
                        exitThreshold = 35.0;
                        break;
                    case RehabDrillKind.PostureSymmetry:
                        leftVal = Math.Max(0.0, 90.0 - Math.Abs(a.ShoulderTiltDeg) * 5.0);
                        rightVal = Math.Max(0.0, 90.0 - Math.Abs(a.NeckInclinationDeg) * 2.0);
                        enterThreshold = 999.0; // Continuous posture metric, no rep trigger
                        exitThreshold = 0.0;
                        break;
                    default: // ShoulderAbduction
                        leftVal = a.LeftShoulderDeg;
                        rightVal = a.RightShoulderDeg;
                        enterThreshold = 75.0;
                        exitThreshold = 30.0;
                        break;
                }

                this.leftCurrentDeg = Math.Max(0.0, leftVal);
                this.rightCurrentDeg = Math.Max(0.0, rightVal);
                if (this.leftCurrentDeg > this.leftPeakRomDeg) this.leftPeakRomDeg = this.leftCurrentDeg;
                if (this.rightCurrentDeg > this.rightPeakRomDeg) this.rightPeakRomDeg = this.rightCurrentDeg;

                double maxSide = Math.Max(this.leftCurrentDeg, this.rightCurrentDeg);
                if (maxSide > 10.0)
                {
                    this.symmetryPercent = Math.Max(0.0, Math.Min(100.0, (Math.Min(this.leftCurrentDeg, this.rightCurrentDeg) / maxSide) * 100.0));
                }

                double avg = (this.leftCurrentDeg + this.rightCurrentDeg) * 0.5;
                if (this.selectedDrill != RehabDrillKind.PostureSymmetry)
                {
                    if (!this.inActiveRepPhase && avg >= enterThreshold)
                    {
                        this.inActiveRepPhase = true;
                        this.phaseLabel = "HOLD / PEAK";
                    }
                    else if (this.inActiveRepPhase && avg <= exitThreshold)
                    {
                        this.inActiveRepPhase = false;
                        this.repCount++;
                        this.phaseLabel = "REP COMPLETE";
                    }
                    else if (!this.inActiveRepPhase)
                    {
                        this.phaseLabel = "READY";
                    }
                }
                else
                {
                    this.phaseLabel = "LIVE SYMMETRY";
                }

                this.statusMessage = string.Format("Drill {0} · Reps: {1} · Symmetry: {2:0}%", this.selectedDrill, this.repCount, this.symmetryPercent);
                return this.BuildStateUnsafe();
            }
        }

        public RehabKineticsState GetState()
        {
            lock (this.lockObj) { return this.BuildStateUnsafe(); }
        }

        private RehabKineticsState BuildStateUnsafe()
        {
            return new RehabKineticsState
            {
                SelectedDrill = this.selectedDrill,
                RepCount = this.repCount,
                LeftCurrentDeg = Math.Round(this.leftCurrentDeg, 1),
                RightCurrentDeg = Math.Round(this.rightCurrentDeg, 1),
                LeftPeakRomDeg = Math.Round(this.leftPeakRomDeg, 1),
                RightPeakRomDeg = Math.Round(this.rightPeakRomDeg, 1),
                SymmetryPercent = Math.Round(this.symmetryPercent, 1),
                InferredFrameSkipped = this.inferredFrameSkipped,
                InferredSkippedCount = this.inferredSkippedCount,
                PhaseLabel = this.phaseLabel,
                StatusMessage = this.statusMessage
            };
        }
    }

    /// <summary>
    /// Idea F2 — Interactive Art & 6-User Spatial Instrument engine.
    /// Uses raw PlayerIndex (1..6) so all 6 silhouettes contribute concurrently (bypassing the
    /// 1-user limit of BackgroundRemovedColorStream) and maps centroid/energy to pentatonic MIDI notes.
    /// </summary>
    public sealed class InteractiveArtEngine
    {
        private static readonly int[] PentatonicScaleOffsets = { 0, 2, 4, 7, 9, 12, 14, 16, 19, 21, 24, 26, 28, 31, 33, 36 };
        private static readonly string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

        private readonly object lockObj = new object();
        private double prevCentroidX = 0.5;
        private double prevCentroidY = 0.5;
        private double smoothedEnergy;
        private int activePlayerCount;
        private bool[] activeSlots = new bool[6];
        private double centroidNormX = 0.5;
        private double centroidNormY = 0.5;
        private int midiNote = 60;
        private string midiNoteName = "C4";
        private int midiVelocity;
        private string statusMessage = "6-user PlayerIndex spatial instrument ready.";

        public InteractiveArtState ProcessDepthFrame(DepthFrameBuffer depth)
        {
            var slots = new bool[6];
            long sumX = 0;
            long sumY = 0;
            long pixelHits = 0;

            if (depth != null && depth.RawPixels != null && depth.Width > 0 && depth.Height > 0)
            {
                const int step = 8;
                for (int y = 0; y < depth.Height; y += step)
                {
                    int row = y * depth.Width;
                    for (int x = 0; x < depth.Width; x += step)
                    {
                        int p = depth.RawPixels[row + x].PlayerIndex;
                        if (p >= 1 && p <= 6)
                        {
                            slots[p - 1] = true;
                            sumX += x;
                            sumY += y;
                            pixelHits++;
                        }
                    }
                }
            }

            int players = slots.Count(s => s);
            double cx = pixelHits > 0 ? (sumX / (double)pixelHits) / Math.Max(1, depth.Width) : 0.5;
            double cy = pixelHits > 0 ? (sumY / (double)pixelHits) / Math.Max(1, depth.Height) : 0.5;

            return this.UpdateFromMetrics(players, slots, cx, cy, pixelHits > 0);
        }

        public InteractiveArtState UpdateFromMetrics(int playerCount, bool[] slots, double cx, double cy, bool hasMotion)
        {
            lock (this.lockObj)
            {
                this.activePlayerCount = Math.Max(0, Math.Min(6, playerCount));
                this.activeSlots = slots != null && slots.Length == 6 ? (bool[])slots.Clone() : new bool[6];

                double dx = cx - this.prevCentroidX;
                double dy = cy - this.prevCentroidY;
                double instEnergy = hasMotion ? Math.Min(1.0, Math.Sqrt(dx * dx + dy * dy) * 8.5 + (this.activePlayerCount * 0.08)) : 0.0;
                this.smoothedEnergy = (this.smoothedEnergy * 0.72) + (instEnergy * 0.28);

                this.prevCentroidX = cx;
                this.prevCentroidY = cy;
                this.centroidNormX = Math.Max(0.0, Math.Min(1.0, cx));
                this.centroidNormY = Math.Max(0.0, Math.Min(1.0, cy));

                // Horizontal position selects pentatonic pitch (C3=48 .. C6=84)
                int scaleIdx = (int)Math.Round(this.centroidNormX * (PentatonicScaleOffsets.Length - 1));
                scaleIdx = Math.Max(0, Math.Min(PentatonicScaleOffsets.Length - 1, scaleIdx));
                this.midiNote = 48 + PentatonicScaleOffsets[scaleIdx];
                this.midiNoteName = FormatMidiNoteName(this.midiNote);

                // Vertical position (higher hand = louder) + motion energy → velocity 0..127
                double heightFactor = 1.0 - this.centroidNormY;
                this.midiVelocity = hasMotion
                    ? Math.Max(0, Math.Min(127, (int)Math.Round((this.smoothedEnergy * 0.7 + heightFactor * 0.3) * 127.0)))
                    : 0;

                this.statusMessage = this.activePlayerCount > 0
                    ? string.Format("{0}/6 players · {1} (MIDI {2}) vel {3}", this.activePlayerCount, this.midiNoteName, this.midiNote, this.midiVelocity)
                    : "Wave in view to trigger pentatonic OSC /kinect/art/note.";

                return this.BuildStateUnsafe();
            }
        }

        public InteractiveArtState GetState()
        {
            lock (this.lockObj) { return this.BuildStateUnsafe(); }
        }

        private InteractiveArtState BuildStateUnsafe()
        {
            return new InteractiveArtState
            {
                ActivePlayerCount = this.activePlayerCount,
                MotionEnergy = Math.Round(this.smoothedEnergy, 3),
                CentroidNormX = Math.Round(this.centroidNormX, 3),
                CentroidNormY = Math.Round(this.centroidNormY, 3),
                MidiNote = this.midiNote,
                MidiNoteName = this.midiNoteName,
                MidiVelocity = this.midiVelocity,
                ActivePlayerSlots = (bool[])this.activeSlots.Clone(),
                StatusMessage = this.statusMessage
            };
        }

        public static string FormatMidiNoteName(int midiNote)
        {
            int note = midiNote % 12;
            int octave = (midiNote / 12) - 1;
            return NoteNames[note] + octave;
        }
    }

    /// <summary>
    /// Coordinates all 5 Phase 4 Applied Modes (Ideas C, D, E, F1, F2) inside Workspace 7.
    /// </summary>
    public sealed class AppliedModesService
    {
        private readonly object lockObj = new object();
        private AppliedModeKind activeMode = AppliedModeKind.DeskCompanion;
        private DateTime lastEmitUtc = DateTime.MinValue;

        public DeskCompanionEngine Desk { get; } = new DeskCompanionEngine();
        public WorkshopDisplayEngine Workshop { get; } = new WorkshopDisplayEngine();
        public SpatialSentryEngine Sentry { get; } = new SpatialSentryEngine();
        public RehabKineticsEngine Rehab { get; } = new RehabKineticsEngine();
        public InteractiveArtEngine Art { get; } = new InteractiveArtEngine();

        public event EventHandler<AppliedModesSnapshot> SnapshotUpdated;

        public AppliedModeKind ActiveMode
        {
            get { lock (this.lockObj) { return this.activeMode; } }
            set
            {
                lock (this.lockObj) { this.activeMode = value; }
                this.EmitSnapshot(force: true);
            }
        }

        public void Tick(
            DepthFrameBuffer depth,
            BodyFrameData body,
            AudioTelemetryData audio,
            AdaptiveZoneState adaptiveZone,
            bool tooNearWarning,
            bool irWashoutWarning,
            double primaryDistanceMeters,
            double dtSeconds)
        {
            double soundAngle = audio != null ? audio.SourceAngleDeg : 0.0;
            double soundConf = audio != null ? audio.SourceConfidence : 0.0;

            AppliedModeKind mode;
            lock (this.lockObj) { mode = this.activeMode; }

            if (mode == AppliedModeKind.DeskCompanion)
            {
                this.Desk.Tick(body, tooNearWarning, primaryDistanceMeters, dtSeconds);
            }
            else if (mode == AppliedModeKind.WorkshopDisplay)
            {
                this.Workshop.Tick(adaptiveZone, irWashoutWarning, dtSeconds);
            }
            else if (mode == AppliedModeKind.RehabKinetics)
            {
                this.Rehab.ProcessBodyFrame(body);
            }
            else if (mode == AppliedModeKind.InteractiveArt)
            {
                this.Art.ProcessDepthFrame(depth);
            }

            // Spatial Sentry always evaluates when armed OR when the user is viewing its tab.
            if (this.Sentry.IsArmed || mode == AppliedModeKind.SpatialSentry)
            {
                this.Sentry.ProcessDepthFrame(depth, soundAngle, soundConf);
            }

            this.EmitSnapshot(force: false);
        }

        public AppliedModesSnapshot BuildSnapshot()
        {
            AppliedModeKind mode;
            lock (this.lockObj) { mode = this.activeMode; }
            return new AppliedModesSnapshot
            {
                ActiveMode = mode,
                Desk = this.Desk.GetState(),
                Workshop = this.Workshop.GetState(),
                Sentry = this.Sentry.GetState(),
                Rehab = this.Rehab.GetState(),
                Art = this.Art.GetState()
            };
        }

        private void EmitSnapshot(bool force)
        {
            DateTime now = DateTime.UtcNow;
            if (!force && (now - this.lastEmitUtc).TotalMilliseconds < 65) return;
            this.lastEmitUtc = now;
            this.SnapshotUpdated?.Invoke(this, this.BuildSnapshot());
        }
    }
}
