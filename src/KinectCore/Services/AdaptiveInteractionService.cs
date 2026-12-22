using System;
using KinectCore.Models;
using Microsoft.Kinect;
using Microsoft.Kinect.Toolkit.Interaction;

namespace KinectCore.Services
{
    /// <summary>
    /// Workspace 6 backend (Idea D prototype): hysteresis-smoothed 3-zone AdaptiveUi state machine,
    /// InteractionStream hand-grip / press cursor tracking, 2-point Sensor-to-Screen calibration,
    /// and automatic Voice-Only Sunlight Washout fallback (Risk Register #14).
    /// </summary>
    public sealed class AdaptiveInteractionService : IDisposable, IInteractionClient
    {
        public const double NearThresholdMeters = 1.10;
        public const double FarThresholdMeters = 2.40;
        public const double HysteresisMeters = 0.15;

        private InteractionStream interactionStream;
        private UserInfo[] userInfos = new UserInfo[InteractionFrame.UserInfoArrayLength];
        private AdaptiveZoneState currentZone = AdaptiveZoneState.MidGesture;
        private double simPhase;

        public event EventHandler<InteractionTelemetryData> TelemetryUpdated;

        public double CalibrationOffsetX { get; set; }
        public double CalibrationOffsetY { get; set; }
        public string LastAction { get; set; } = "Ready";

        public void Attach(KinectSensor sensor)
        {
            this.Detach();
            if (sensor == null) return;
            try
            {
                this.interactionStream = new InteractionStream(sensor, this);
                this.interactionStream.InteractionFrameReady += this.OnInteractionFrameReady;
            }
            catch
            {
                this.interactionStream = null;
            }
        }

        public void Detach()
        {
            if (this.interactionStream != null)
            {
                this.interactionStream.InteractionFrameReady -= this.OnInteractionFrameReady;
                this.interactionStream.Dispose();
                this.interactionStream = null;
            }
        }

        public void ProcessLive(DepthImageFrame depthFrame, Skeleton[] skeletons, Vector4 accelerometer, double primaryDistanceM, bool irWashout)
        {
            this.currentZone = EvaluateZone(this.currentZone, primaryDistanceM);

            if (this.interactionStream != null && depthFrame != null && skeletons != null)
            {
                try
                {
                    this.interactionStream.ProcessDepth(depthFrame.GetRawPixelData(), depthFrame.Timestamp);
                    this.interactionStream.ProcessSkeleton(skeletons, accelerometer, depthFrame.Timestamp);
                }
                catch { }
            }

            if (irWashout)
            {
                this.TelemetryUpdated?.Invoke(this, new InteractionTelemetryData
                {
                    Zone = this.currentZone,
                    PrimaryDistanceMeters = primaryDistanceM,
                    VoiceOnlySunlightFallback = true,
                    CalibrationOffsetX = this.CalibrationOffsetX,
                    CalibrationOffsetY = this.CalibrationOffsetY,
                    LastAction = "IR Washout — Voice-Only Fallback Active"
                });
            }
        }

        public InteractionTelemetryData PollSynthetic(double dtSeconds, bool irWashout)
        {
            this.simPhase += dtSeconds;
            double dist = 1.75 + 0.95 * Math.Sin(this.simPhase * 0.35);
            this.currentZone = EvaluateZone(this.currentZone, dist);

            var data = new InteractionTelemetryData
            {
                Zone = this.currentZone,
                PrimaryDistanceMeters = dist,
                HasHandPointer = !irWashout,
                HandX = Math.Max(0, Math.Min(1, 0.5 + 0.28 * Math.Sin(this.simPhase * 0.8) + this.CalibrationOffsetX)),
                HandY = Math.Max(0, Math.Min(1, 0.5 + 0.22 * Math.Cos(this.simPhase * 0.6) + this.CalibrationOffsetY)),
                PressExtent = Math.Max(0, Math.Sin(this.simPhase * 1.1)),
                IsGripped = Math.Sin(this.simPhase * 0.9) > 0.65,
                VoiceOnlySunlightFallback = irWashout,
                CalibrationOffsetX = this.CalibrationOffsetX,
                CalibrationOffsetY = this.CalibrationOffsetY,
                LastAction = irWashout ? "IR Washout — Voice-Only Fallback Active" : this.LastAction
            };

            this.TelemetryUpdated?.Invoke(this, data);
            return data;
        }

        /// <summary>
        /// Pure hysteresis zone evaluator (unit-testable).
        /// </summary>
        public static AdaptiveZoneState EvaluateZone(AdaptiveZoneState current, double distanceMeters)
        {
            if (distanceMeters <= 0.01) return current;

            switch (current)
            {
                case AdaptiveZoneState.NearTouch:
                    if (distanceMeters > FarThresholdMeters + HysteresisMeters) return AdaptiveZoneState.FarAttract;
                    if (distanceMeters > NearThresholdMeters + HysteresisMeters) return AdaptiveZoneState.MidGesture;
                    return AdaptiveZoneState.NearTouch;

                case AdaptiveZoneState.FarAttract:
                    if (distanceMeters < NearThresholdMeters - HysteresisMeters) return AdaptiveZoneState.NearTouch;
                    if (distanceMeters < FarThresholdMeters - HysteresisMeters) return AdaptiveZoneState.MidGesture;
                    return AdaptiveZoneState.FarAttract;

                default:
                    if (distanceMeters < NearThresholdMeters - HysteresisMeters) return AdaptiveZoneState.NearTouch;
                    if (distanceMeters > FarThresholdMeters + HysteresisMeters) return AdaptiveZoneState.FarAttract;
                    return AdaptiveZoneState.MidGesture;
            }
        }

        private void OnInteractionFrameReady(object sender, InteractionFrameReadyEventArgs e)
        {
            using (InteractionFrame frame = e.OpenInteractionFrame())
            {
                if (frame == null) return;
                frame.CopyInteractionDataTo(this.userInfos);

                foreach (UserInfo ui in this.userInfos)
                {
                    if (ui.SkeletonTrackingId == 0) continue;
                    foreach (InteractionHandPointer hp in ui.HandPointers)
                    {
                        if (!hp.IsPrimaryForUser) continue;
                        var data = new InteractionTelemetryData
                        {
                            Zone = this.currentZone,
                            HandX = Math.Max(0, Math.Min(1, hp.X + this.CalibrationOffsetX)),
                            HandY = Math.Max(0, Math.Min(1, hp.Y + this.CalibrationOffsetY)),
                            PressExtent = hp.PressExtent,
                            IsGripped = hp.HandEventType == InteractionHandEventType.Grip,
                            HasHandPointer = true,
                            CalibrationOffsetX = this.CalibrationOffsetX,
                            CalibrationOffsetY = this.CalibrationOffsetY,
                            LastAction = this.LastAction
                        };
                        this.TelemetryUpdated?.Invoke(this, data);
                        return;
                    }
                }
            }
        }

        public InteractionInfo GetInteractionInfoAtLocation(int skeletonTrackingId, InteractionHandType handType, double x, double y)
        {
            return new InteractionInfo
            {
                IsGripTarget = true,
                IsPressTarget = true,
                PressAttractionPointX = x,
                PressAttractionPointY = y,
                PressTargetControlId = 1
            };
        }

        public void Dispose()
        {
            this.Detach();
        }
    }
}
