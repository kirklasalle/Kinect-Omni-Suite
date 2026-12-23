using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using KinectCore.Models;
using Microsoft.Kinect;
using Microsoft.Kinect.Toolkit.FaceTracking;

namespace KinectCore.Services
{
    /// <summary>
    /// Workspace 2 backend: Skeleton kinematics, real-time joint-angle analytics (Idea F1 foundation),
    /// Kinect FaceTracker 3D (6-DOF pose + 6 Animation Units with Risk Register #4 format-change recreate),
    /// CSV/JSON recording, and rich synthetic full-body Demo Sim motion.
    /// </summary>
    public sealed class BodyKineticsService : IDisposable
    {
        private readonly object syncLock = new object();
        private readonly Dictionary<int, FaceTracker> faceTrackers = new Dictionary<int, FaceTracker>();

        private ColorImageFormat lastColorFormat = ColorImageFormat.Undefined;
        private DepthImageFormat lastDepthFormat = DepthImageFormat.Undefined;
        private byte[] colorBuffer;
        private short[] depthBuffer;
        private Skeleton[] skeletons;

        private bool isRecording;
        private int recordedFrames;
        private int lastTrackedCount;
        private StreamWriter csvWriter;
        private string currentRecordingPath;
        private double simPhase;
        private int faceFrameCounter;
        private FaceTelemetryData cachedFace = new FaceTelemetryData();

        public event EventHandler<BodyFrameData> BodyFrameReady;
        public event Action<string> LogMessage;

        public bool IsRecording
        {
            get { lock (this.syncLock) { return this.isRecording; } }
        }

        public string CurrentRecordingPath
        {
            get { lock (this.syncLock) { return this.currentRecordingPath; } }
        }

        public void ProcessLiveFrames(
            KinectSensor sensor,
            ColorImageFrame colorFrame,
            DepthImageFrame depthFrame,
            SkeletonFrame skeletonFrame,
            bool runFaceTracking)
        {
            if (sensor == null || skeletonFrame == null) return;

            var bodyData = new BodyFrameData { TimestampMs = skeletonFrame.Timestamp };

            if (this.skeletons == null || this.skeletons.Length != skeletonFrame.SkeletonArrayLength)
            {
                this.skeletons = new Skeleton[skeletonFrame.SkeletonArrayLength];
            }
            skeletonFrame.CopySkeletonDataTo(this.skeletons);

            Skeleton primary = null;
            int trackedCount = 0;
            int positionOnlyCount = 0;
            float nearestCandidateZ = float.MaxValue;
            foreach (Skeleton sk in this.skeletons)
            {
                if (sk == null) continue;
                if (sk.TrackingState == SkeletonTrackingState.Tracked)
                {
                    trackedCount++;
                    if (primary == null || sk.Position.Z < primary.Position.Z)
                    {
                        primary = sk;
                    }
                }
                else if (sk.TrackingState == SkeletonTrackingState.PositionOnly)
                {
                    positionOnlyCount++;
                    if (sk.Position.Z > 0.1f && sk.Position.Z < nearestCandidateZ)
                    {
                        nearestCandidateZ = sk.Position.Z;
                    }
                }
            }

            bodyData.TrackedSkeletonCount = trackedCount;
            bodyData.PositionOnlyCount = positionOnlyCount;
            bodyData.NearestCandidateMeters = nearestCandidateZ < float.MaxValue ? nearestCandidateZ : 0f;

            if (trackedCount != this.lastTrackedCount)
            {
                DiagnosticTraceLogger.Instance.WriteStateTransition(
                    "BODY",
                    this.lastTrackedCount + " tracked",
                    trackedCount + " tracked",
                    positionOnlyCount > 0 ? ("PositionOnly=" + positionOnlyCount + " @" + bodyData.NearestCandidateMeters.ToString("0.00") + "m") : "no candidates");
                this.lastTrackedCount = trackedCount;
            }

            if (primary == null)
            {
                bool isDefaultRange = true;
                try { isDefaultRange = sensor.DepthStream.Range == DepthRange.Default; } catch { }
                if (positionOnlyCount > 0 && bodyData.NearestCandidateMeters > 0.1f)
                {
                    bodyData.TrackingHint = string.Format(
                        "USER DETECTED AT {0:0.00} m (POSITION ONLY) — Move torso/arms slightly or step back to 1.0–2.5 m to lock skeleton.",
                        bodyData.NearestCandidateMeters);
                }
                else if (isDefaultRange)
                {
                    bodyData.TrackingHint = "AWAITING SKELETON LOCK — Xbox 360 Kinect requires 0.85–3.5 m distance (keep head & shoulders visible; Tilt 0° recommended).";
                }
                else
                {
                    bodyData.TrackingHint = "AWAITING SKELETON LOCK — Step to 0.5–3.0 m in front of the sensor with head & shoulders visible.";
                }
            }
            if (primary != null)
            {
                bodyData.HasTrackedSkeleton = true;
                bodyData.PrimaryTrackingId = primary.TrackingId;

                ColorImageFormat cFmt = colorFrame != null ? colorFrame.Format : ColorImageFormat.RgbResolution640x480Fps30;
                int cw = colorFrame != null ? colorFrame.Width : 640;
                int ch = colorFrame != null ? colorFrame.Height : 480;

                foreach (Joint joint in primary.Joints)
                {
                    ColorImagePoint cp = SafeCoordinateMapper.MapSkeletonPointToColorPoint(sensor, joint.Position, cFmt);
                    float cx = cp.X / (float)cw;
                    float cy = cp.Y / (float)ch;

                    bodyData.Joints[joint.JointType] = new JointPointData
                    {
                        JointType = joint.JointType,
                        TrackingState = joint.TrackingState,
                        X = joint.Position.X,
                        Y = joint.Position.Y,
                        Z = joint.Position.Z,
                        ColorX = cx,
                        ColorY = cy
                    };
                }

                bodyData.JointAngles = ComputeJointAngles(primary);

                if (bodyData.Joints.TryGetValue(JointType.HandLeft, out var hl))
                {
                    bodyData.LeftHandNormX = hl.ColorX;
                    bodyData.LeftHandNormY = hl.ColorY;
                }
                if (bodyData.Joints.TryGetValue(JointType.HandRight, out var hr))
                {
                    bodyData.RightHandNormX = hr.ColorX;
                    bodyData.RightHandNormY = hr.ColorY;
                }

                // Risk Register #4 mitigation + 15 Hz FaceTracker throttle (halves CPU on i5-4460!)
                if (runFaceTracking && colorFrame != null && depthFrame != null &&
                    colorFrame.Format != ColorImageFormat.InfraredResolution640x480Fps30)
                {
                    if ((this.faceFrameCounter++ & 1) == 0 || !this.cachedFace.TrackSuccessful)
                    {
                        this.UpdateFaceTracking(sensor, colorFrame, depthFrame, primary, bodyData);
                        this.cachedFace = bodyData.Face;
                    }
                    else
                    {
                        bodyData.Face = this.cachedFace;
                    }
                }
            }
            else
            {
                this.cachedFace = new FaceTelemetryData();
            }

            this.RecordIfActive(bodyData);
            bodyData.IsRecording = this.IsRecording;
            bodyData.RecordedFrames = this.recordedFrames;
            this.BodyFrameReady?.Invoke(this, bodyData);
        }

        private void UpdateFaceTracking(
            KinectSensor sensor,
            ColorImageFrame colorFrame,
            DepthImageFrame depthFrame,
            Skeleton primary,
            BodyFrameData bodyData)
        {
            if (colorFrame.Format != this.lastColorFormat || depthFrame.Format != this.lastDepthFormat)
            {
                this.DisposeFaceTrackers();
                this.lastColorFormat = colorFrame.Format;
                this.lastDepthFormat = depthFrame.Format;
                this.colorBuffer = null;
                this.depthBuffer = null;
            }

            if (this.colorBuffer == null || this.colorBuffer.Length != colorFrame.PixelDataLength)
            {
                this.colorBuffer = new byte[colorFrame.PixelDataLength];
            }
            if (this.depthBuffer == null || this.depthBuffer.Length != depthFrame.PixelDataLength)
            {
                this.depthBuffer = new short[depthFrame.PixelDataLength];
            }

            colorFrame.CopyPixelDataTo(this.colorBuffer);
            depthFrame.CopyPixelDataTo(this.depthBuffer);

            FaceTracker tracker;
            if (!this.faceTrackers.TryGetValue(primary.TrackingId, out tracker))
            {
                try
                {
                    tracker = new FaceTracker(sensor);
                    this.faceTrackers[primary.TrackingId] = tracker;
                }
                catch (Exception ex)
                {
                    this.LogMessage?.Invoke("FaceTracker init failed: " + ex.Message);
                    return;
                }
            }

            try
            {
                using (FaceTrackFrame ftFrame = tracker.Track(
                    colorFrame.Format, this.colorBuffer,
                    depthFrame.Format, this.depthBuffer,
                    primary))
                {
                    if (ftFrame != null && ftFrame.TrackSuccessful)
                    {
                        var aus = ftFrame.GetAnimationUnitCoefficients();
                        bodyData.Face = new FaceTelemetryData
                        {
                            TrackSuccessful = true,
                            PitchDeg = ftFrame.Rotation.X,
                            YawDeg = ftFrame.Rotation.Y,
                            RollDeg = ftFrame.Rotation.Z,
                            TranslationX = ftFrame.Translation.X,
                            TranslationY = ftFrame.Translation.Y,
                            TranslationZ = ftFrame.Translation.Z,
                            FaceRectX = ftFrame.FaceRect.Left,
                            FaceRectY = ftFrame.FaceRect.Top,
                            FaceRectW = ftFrame.FaceRect.Width,
                            FaceRectH = ftFrame.FaceRect.Height,
                            LipRaiser = aus[AnimationUnit.LipRaiser],
                            JawLower = Math.Max(0f, aus[AnimationUnit.JawLower]),
                            LipStretcher = aus[AnimationUnit.LipStretcher],
                            BrowLower = aus[AnimationUnit.BrowLower],
                            LipCornerDepressor = aus[AnimationUnit.LipCornerDepressor],
                            BrowRaiser = aus[AnimationUnit.BrowRaiser]
                        };
                    }
                }
            }
            catch
            {
                // Ignore occasional transient frame-sync exceptions from FaceTrackLib.
            }
        }

        public BodyFrameData GenerateSyntheticBodyFrame(double dtSeconds)
        {
            this.simPhase += dtSeconds * 1.4;
            double t = this.simPhase;
            float sway = (float)(Math.Sin(t * 0.65) * 0.08);
            float breath = (float)(Math.Sin(t * 1.1) * 0.015);
            float z = 1.65f;

            var body = new BodyFrameData
            {
                HasTrackedSkeleton = true,
                PrimaryTrackingId = 101,
                TrackedSkeletonCount = 1,
                TimestampMs = Environment.TickCount
            };

            Action<JointType, float, float, float, JointTrackingState> add = (jt, x, y, jz, st) =>
            {
                // Exact Kinect v1 RGB HFOV = 62.0° projection (matches BodyFaceKineticsView!)
                float cx = 0.5f + (x / (2.0f * jz * 0.6008606f));
                float cy = 0.5f - (y / (2.0f * jz * 0.4506455f));
                body.Joints[jt] = new JointPointData
                {
                    JointType = jt,
                    TrackingState = st,
                    X = x,
                    Y = y,
                    Z = jz,
                    ColorX = cx,
                    ColorY = cy
                };
            };

            add(JointType.Head, sway, 0.58f + breath, z, JointTrackingState.Tracked);
            add(JointType.ShoulderCenter, sway * 0.8f, 0.36f + breath, z, JointTrackingState.Tracked);
            add(JointType.Spine, sway * 0.4f, 0.05f, z, JointTrackingState.Tracked);
            add(JointType.HipCenter, 0f, -0.14f, z, JointTrackingState.Tracked);

            float waveR = (float)Math.Sin(t * 1.3) * 0.14f;
            float waveL = (float)Math.Cos(t * 0.9) * 0.08f;

            add(JointType.ShoulderLeft, sway * 0.8f - 0.19f, 0.33f + breath, z, JointTrackingState.Tracked);
            add(JointType.ElbowLeft, sway * 0.8f - 0.31f, 0.08f + waveL, z - 0.04f, JointTrackingState.Tracked);
            add(JointType.WristLeft, sway * 0.8f - 0.36f, -0.11f + waveL * 1.4f, z - 0.14f, JointTrackingState.Tracked);
            add(JointType.HandLeft, sway * 0.8f - 0.37f, -0.18f + waveL * 1.5f, z - 0.18f, JointTrackingState.Tracked);

            add(JointType.ShoulderRight, sway * 0.8f + 0.19f, 0.33f + breath, z, JointTrackingState.Tracked);
            add(JointType.ElbowRight, sway * 0.8f + 0.32f, 0.14f + waveR, z - 0.08f, JointTrackingState.Tracked);
            add(JointType.WristRight, sway * 0.8f + 0.24f, 0.34f + waveR * 1.1f, z - 0.22f, JointTrackingState.Tracked);
            add(JointType.HandRight, sway * 0.8f + 0.20f, 0.42f + waveR * 1.2f, z - 0.26f, JointTrackingState.Tracked);

            add(JointType.HipLeft, -0.11f, -0.16f, z, JointTrackingState.Tracked);
            add(JointType.KneeLeft, -0.13f, -0.53f, z - 0.02f, JointTrackingState.Tracked);
            add(JointType.AnkleLeft, -0.14f, -0.88f, z, JointTrackingState.Inferred);
            add(JointType.FootLeft, -0.15f, -0.94f, z - 0.10f, JointTrackingState.Inferred);

            add(JointType.HipRight, 0.11f, -0.16f, z, JointTrackingState.Tracked);
            add(JointType.KneeRight, 0.13f, -0.53f, z - 0.02f, JointTrackingState.Tracked);
            add(JointType.AnkleRight, 0.14f, -0.88f, z, JointTrackingState.Inferred);
            add(JointType.FootRight, 0.15f, -0.94f, z - 0.10f, JointTrackingState.Inferred);

            body.RightHandNormX = body.Joints[JointType.HandRight].ColorX;
            body.RightHandNormY = body.Joints[JointType.HandRight].ColorY;
            body.LeftHandNormX = body.Joints[JointType.HandLeft].ColorX;
            body.LeftHandNormY = body.Joints[JointType.HandLeft].ColorY;

            body.JointAngles = new JointAngleSnapshot
            {
                LeftShoulderDeg = ComputeAngleDegrees(body.Joints[JointType.HipLeft], body.Joints[JointType.ShoulderLeft], body.Joints[JointType.ElbowLeft]),
                RightShoulderDeg = ComputeAngleDegrees(body.Joints[JointType.HipRight], body.Joints[JointType.ShoulderRight], body.Joints[JointType.ElbowRight]),
                LeftElbowDeg = ComputeAngleDegrees(body.Joints[JointType.ShoulderLeft], body.Joints[JointType.ElbowLeft], body.Joints[JointType.WristLeft]),
                RightElbowDeg = ComputeAngleDegrees(body.Joints[JointType.ShoulderRight], body.Joints[JointType.ElbowRight], body.Joints[JointType.WristRight]),
                LeftHipDeg = ComputeAngleDegrees(body.Joints[JointType.ShoulderLeft], body.Joints[JointType.HipLeft], body.Joints[JointType.KneeLeft]),
                RightHipDeg = ComputeAngleDegrees(body.Joints[JointType.ShoulderRight], body.Joints[JointType.HipRight], body.Joints[JointType.KneeRight]),
                LeftKneeDeg = ComputeAngleDegrees(body.Joints[JointType.HipLeft], body.Joints[JointType.KneeLeft], body.Joints[JointType.AnkleLeft]),
                RightKneeDeg = ComputeAngleDegrees(body.Joints[JointType.HipRight], body.Joints[JointType.KneeRight], body.Joints[JointType.AnkleRight]),
                NeckInclinationDeg = Math.Sin(t * 0.5) * 6.0,
                ShoulderTiltDeg = Math.Sin(t * 0.65) * 3.0,
                HasInferredJoints = true
            };

            body.Face = new FaceTelemetryData
            {
                TrackSuccessful = true,
                YawDeg = Math.Sin(t * 0.55) * 20.0,
                PitchDeg = Math.Sin(t * 0.42) * 8.0,
                RollDeg = Math.Sin(t * 0.35) * 5.0,
                TranslationX = sway,
                TranslationY = 0.58f + breath,
                TranslationZ = z,
                JawLower = (float)(0.22 + 0.22 * Math.Sin(t * 1.8)),
                LipRaiser = (float)(0.10 + 0.08 * Math.Sin(t * 1.2)),
                LipStretcher = (float)(0.15 + 0.12 * Math.Cos(t * 0.9)),
                BrowLower = (float)Math.Max(0.0, Math.Sin(t * 0.7) * 0.35),
                BrowRaiser = (float)Math.Max(0.0, -Math.Sin(t * 0.7) * 0.45),
                LipCornerDepressor = 0.05f
            };

            this.RecordIfActive(body);
            body.IsRecording = this.IsRecording;
            body.RecordedFrames = this.recordedFrames;
            this.BodyFrameReady?.Invoke(this, body);
            return body;
        }

        public static JointAngleSnapshot ComputeJointAngles(Skeleton sk)
        {
            var snap = new JointAngleSnapshot();
            if (sk == null) return snap;

            snap.LeftShoulderDeg = Angle(sk, JointType.HipLeft, JointType.ShoulderLeft, JointType.ElbowLeft);
            snap.RightShoulderDeg = Angle(sk, JointType.HipRight, JointType.ShoulderRight, JointType.ElbowRight);
            snap.LeftElbowDeg = Angle(sk, JointType.ShoulderLeft, JointType.ElbowLeft, JointType.WristLeft);
            snap.RightElbowDeg = Angle(sk, JointType.ShoulderRight, JointType.ElbowRight, JointType.WristRight);
            snap.LeftHipDeg = Angle(sk, JointType.ShoulderLeft, JointType.HipLeft, JointType.KneeLeft);
            snap.RightHipDeg = Angle(sk, JointType.ShoulderRight, JointType.HipRight, JointType.KneeRight);
            snap.LeftKneeDeg = Angle(sk, JointType.HipLeft, JointType.KneeLeft, JointType.AnkleLeft);
            snap.RightKneeDeg = Angle(sk, JointType.HipRight, JointType.KneeRight, JointType.AnkleRight);

            var head = sk.Joints[JointType.Head];
            var sc = sk.Joints[JointType.ShoulderCenter];
            double dy = Math.Max(1e-4, head.Position.Y - sc.Position.Y);
            double dz = sc.Position.Z - head.Position.Z;
            snap.NeckInclinationDeg = Math.Atan2(dz, dy) * (180.0 / Math.PI);

            var sl = sk.Joints[JointType.ShoulderLeft];
            var sr = sk.Joints[JointType.ShoulderRight];
            snap.ShoulderTiltDeg = Math.Atan2(sr.Position.Y - sl.Position.Y, Math.Max(1e-4, sr.Position.X - sl.Position.X)) * (180.0 / Math.PI);

            foreach (Joint j in sk.Joints)
            {
                if (j.TrackingState == JointTrackingState.Inferred)
                {
                    snap.HasInferredJoints = true;
                    break;
                }
            }

            return snap;
        }

        private static double Angle(Skeleton sk, JointType a, JointType vertex, JointType b)
        {
            return ComputeAngleDegrees(
                sk.Joints[a].Position.X, sk.Joints[a].Position.Y, sk.Joints[a].Position.Z,
                sk.Joints[vertex].Position.X, sk.Joints[vertex].Position.Y, sk.Joints[vertex].Position.Z,
                sk.Joints[b].Position.X, sk.Joints[b].Position.Y, sk.Joints[b].Position.Z);
        }

        public static double ComputeAngleDegrees(JointPointData a, JointPointData vertex, JointPointData b)
        {
            return ComputeAngleDegrees(a.X, a.Y, a.Z, vertex.X, vertex.Y, vertex.Z, b.X, b.Y, b.Z);
        }

        public static double ComputeAngleDegrees(
            double ax, double ay, double az,
            double vx, double vy, double vz,
            double bx, double by, double bz)
        {
            double ux = ax - vx, uy = ay - vy, uz = az - vz;
            double wx = bx - vx, wy = by - vy, wz = bz - vz;
            double magU = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            double magW = Math.Sqrt(wx * wx + wy * wy + wz * wz);
            if (magU < 1e-6 || magW < 1e-6) return 0.0;

            double cos = (ux * wx + uy * wy + uz * wz) / (magU * magW);
            cos = Math.Max(-1.0, Math.Min(1.0, cos));
            return Math.Acos(cos) * (180.0 / Math.PI);
        }

        public void StartRecording(string outputDirectory)
        {
            lock (this.syncLock)
            {
                if (this.isRecording) return;
                Directory.CreateDirectory(outputDirectory);
                string path = Path.Combine(outputDirectory, string.Format("kinetics_{0:yyyyMMdd_HHmmss}.csv", DateTime.Now));
                this.csvWriter = new StreamWriter(path, false, Encoding.UTF8);
                this.csvWriter.WriteLine("TimestampMs,TrackingId,LShoulder,RShoulder,LElbow,RElbow,LHip,RHip,LKnee,RKnee,NeckIncl,Yaw,Pitch,Roll,JawLower,HasInferred");
                this.currentRecordingPath = path;
                this.recordedFrames = 0;
                this.isRecording = true;
                this.LogMessage?.Invoke("Recording kinetics CSV: " + path);
            }
        }

        public void StopRecording()
        {
            lock (this.syncLock)
            {
                if (!this.isRecording) return;
                this.isRecording = false;
                if (this.csvWriter != null)
                {
                    this.csvWriter.Flush();
                    this.csvWriter.Dispose();
                    this.csvWriter = null;
                }
                this.LogMessage?.Invoke(string.Format("Saved {0} frames to {1}", this.recordedFrames, this.currentRecordingPath));
            }
        }

        private void RecordIfActive(BodyFrameData data)
        {
            lock (this.syncLock)
            {
                if (!this.isRecording || this.csvWriter == null || !data.HasTrackedSkeleton) return;
                var a = data.JointAngles;
                var f = data.Face;
                this.csvWriter.WriteLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0},{1},{2:0.0},{3:0.0},{4:0.0},{5:0.0},{6:0.0},{7:0.0},{8:0.0},{9:0.0},{10:0.0},{11:0.0},{12:0.0},{13:0.0},{14:0.000},{15}",
                    data.TimestampMs, data.PrimaryTrackingId,
                    a.LeftShoulderDeg, a.RightShoulderDeg, a.LeftElbowDeg, a.RightElbowDeg,
                    a.LeftHipDeg, a.RightHipDeg, a.LeftKneeDeg, a.RightKneeDeg,
                    a.NeckInclinationDeg, f.YawDeg, f.PitchDeg, f.RollDeg, f.JawLower,
                    a.HasInferredJoints ? 1 : 0));
                this.recordedFrames++;
            }
        }

        public void ResetFaceTrackers()
        {
            this.DisposeFaceTrackers();
            this.lastColorFormat = ColorImageFormat.Undefined;
            this.lastDepthFormat = DepthImageFormat.Undefined;
        }

        private void DisposeFaceTrackers()
        {
            foreach (var kv in this.faceTrackers)
            {
                kv.Value?.Dispose();
            }
            this.faceTrackers.Clear();
        }

        public void Dispose()
        {
            this.StopRecording();
            this.DisposeFaceTrackers();
        }
    }
}
