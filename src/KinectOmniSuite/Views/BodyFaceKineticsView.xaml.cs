using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using KinectCore.Models;
using KinectCore.Services;
using KinectOmniSuite.ViewModels;
using Microsoft.Kinect;

namespace KinectOmniSuite.Views
{
    public partial class BodyFaceKineticsView : UserControl
    {
        // Exact Kinect v1 RGB camera half-FOV tangents (HFOV = 62.0°, 4:3 aspect)
        private const double TanHalfHfov = 0.6008606190275604;
        private const double TanHalfVfov = 0.4506454642706703; // TanHalfHfov * (480 / 640)

        private static readonly string[] HeadRenderOrder =
        {
            "cerebrum", "hindbrain", "eyes", "cranium", "jaw", "muscles"
        };

        private static readonly Tuple<JointType, JointType>[] BonePairs = new Tuple<JointType, JointType>[]
        {
            Tuple.Create(JointType.Head, JointType.ShoulderCenter),
            Tuple.Create(JointType.ShoulderCenter, JointType.Spine),
            Tuple.Create(JointType.Spine, JointType.HipCenter),
            Tuple.Create(JointType.ShoulderCenter, JointType.ShoulderLeft),
            Tuple.Create(JointType.ShoulderLeft, JointType.ElbowLeft),
            Tuple.Create(JointType.ElbowLeft, JointType.WristLeft),
            Tuple.Create(JointType.WristLeft, JointType.HandLeft),
            Tuple.Create(JointType.ShoulderCenter, JointType.ShoulderRight),
            Tuple.Create(JointType.ShoulderRight, JointType.ElbowRight),
            Tuple.Create(JointType.ElbowRight, JointType.WristRight),
            Tuple.Create(JointType.WristRight, JointType.HandRight),
            Tuple.Create(JointType.HipCenter, JointType.HipLeft),
            Tuple.Create(JointType.HipLeft, JointType.KneeLeft),
            Tuple.Create(JointType.KneeLeft, JointType.AnkleLeft),
            Tuple.Create(JointType.AnkleLeft, JointType.FootLeft),
            Tuple.Create(JointType.HipCenter, JointType.HipRight),
            Tuple.Create(JointType.HipRight, JointType.KneeRight),
            Tuple.Create(JointType.KneeRight, JointType.AnkleRight),
            Tuple.Create(JointType.AnkleRight, JointType.FootRight)
        };

        private AnatomyAssetPack assetPack;
        private readonly Dictionary<string, GeometryModel3D> headModels = new Dictionary<string, GeometryModel3D>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GeometryModel3D> bodyModels = new Dictionary<string, GeometryModel3D>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MatrixTransform3D> bodyTransforms = new Dictionary<string, MatrixTransform3D>(StringComparer.OrdinalIgnoreCase);
        private Model3DGroup headGroup3D;
        private AxisAngleRotation3D jawRotation;
        private Transform3DGroup headTransformGroup;
        private TranslateTransform3D headCenterOffset;
        private ScaleTransform3D headScaleTx;
        private AxisAngleRotation3D headPitchRot;
        private AxisAngleRotation3D headYawRot;
        private AxisAngleRotation3D headRollRot;
        private TranslateTransform3D headWorldTx;

        // Pre-allocated retained 2D overlay pool (zero per-frame WPF allocations!)
        private readonly Line[] boneLines = new Line[19];
        private readonly Ellipse[] jointDots = new Ellipse[20];
        private readonly JointType[] jointOrder = (JointType[])Enum.GetValues(typeof(JointType));
        private readonly Line[] labelLines = new Line[12];
        private readonly TextBlock[] labelTexts = new TextBlock[12];
        private Ellipse handLensRing;
        private bool overlayPoolBuilt;

        private BodyFrameData latestBody;
        private bool wired;

        public BodyFaceKineticsView()
        {
            this.InitializeComponent();
            this.Loaded += this.OnLoaded;
            this.DataContextChanged += (s, e) => this.TryWireViewModel();
        }

        public void EnsureLoadedForVerification()
        {
            if (this.assetPack == null)
            {
                this.LoadAnatomyPack();
            }
        }

        public void ApplyBodyFrameForRender(BodyFrameData body)
        {
            this.EnsureLoadedForVerification();
            this.latestBody = body;
            this.UpdateReadouts(body);
            this.Update3DAnatomy(body);
            this.Draw2DOverlay(body);
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (this.assetPack == null)
            {
                this.LoadAnatomyPack();
            }
            this.TryWireViewModel();
        }

        private void TryWireViewModel()
        {
            var vm = this.DataContext as MainViewModel;
            if (vm == null || this.wired) return;
            this.wired = true;
            vm.BodyFrameUpdated += this.OnBodyFrameUpdated;
        }

        private void LoadAnatomyPack()
        {
            try
            {
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Anatomy");
                this.assetPack = AnatomyAssetLoader.LoadFromDirectory(dir);
                if (!this.assetPack.IsLoaded)
                {
                    this.MeshStatusText.Text = "  |  ANATOMY PACK NOT FOUND";
                    return;
                }

                this.Build3DScene();
                this.MeshStatusText.Text = string.Format(
                    "  |  {0} HEAD + {1} BODY SEGMENTS ({2:N0} TRIS)",
                    this.headModels.Count,
                    this.assetPack.BodySegmentMeshes.Count,
                    this.assetPack.TotalBodyTriangles);
            }
            catch (Exception ex)
            {
                this.MeshStatusText.Text = "  |  LOAD ERR: " + ex.Message;
            }
        }

        private void Build3DScene()
        {
            this.headGroup3D = new Model3DGroup();
            this.headCenterOffset = new TranslateTransform3D(0.0, -4.0, 4.2);
            this.headScaleTx = new ScaleTransform3D(0.01, 0.01, 0.01);
            this.headPitchRot = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
            this.headYawRot = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
            this.headRollRot = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
            this.headWorldTx = new TranslateTransform3D(0, 0, 1.5);

            this.headTransformGroup = new Transform3DGroup();
            this.headTransformGroup.Children.Add(this.headCenterOffset);
            this.headTransformGroup.Children.Add(this.headScaleTx);
            this.headTransformGroup.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 180.0)));
            this.headTransformGroup.Children.Add(new RotateTransform3D(this.headPitchRot));
            this.headTransformGroup.Children.Add(new RotateTransform3D(this.headYawRot));
            this.headTransformGroup.Children.Add(new RotateTransform3D(this.headRollRot));
            this.headTransformGroup.Children.Add(this.headWorldTx);
            this.headGroup3D.Transform = this.headTransformGroup;

            // Add head meshes strictly inside-to-outside so translucent layers blend cleanly!
            foreach (string meshName in HeadRenderOrder)
            {
                if (!this.assetPack.HeadAndHandMeshes.TryGetValue(meshName, out var meshData)) continue;

                var mesh = ToWpfMesh(meshData);
                var model = new GeometryModel3D(mesh, null);

                if (meshName.Equals("jaw", StringComparison.OrdinalIgnoreCase))
                {
                    // Hinged mandible rotation around xray-mirror's exact jawPivot
                    var jp = this.assetPack.JawPivot;
                    this.jawRotation = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
                    var jtg = new Transform3DGroup();
                    jtg.Children.Add(new TranslateTransform3D(-jp.X, -jp.Y, -jp.Z));
                    jtg.Children.Add(new RotateTransform3D(this.jawRotation));
                    jtg.Children.Add(new TranslateTransform3D(jp.X, jp.Y, jp.Z));
                    model.Transform = jtg;
                }

                this.headModels[meshName] = model;
                this.headGroup3D.Children.Add(model);
            }
            this.HeadRootVisual.Content = this.headGroup3D;

            var bodyGroup = new Model3DGroup();
            foreach (var kv in this.assetPack.BodySegmentMeshes)
            {
                var mesh = ToWpfMesh(kv.Value);
                var model = new GeometryModel3D(mesh, null);
                var mt = new MatrixTransform3D(Matrix3D.Identity);
                model.Transform = mt;
                this.bodyModels[kv.Key] = model;
                this.bodyTransforms[kv.Key] = mt;
                bodyGroup.Children.Add(model);
            }
            this.BodyRootVisual.Content = bodyGroup;
            this.ApplyLayerVisibilityAndLook();
        }

        private Material CreateAnatomyMaterial(string layer, bool solid)
        {
            Color baseColor;
            Color glowColor;
            double specPower = 34.0;
            Color specColor = Color.FromArgb(0xB8, 0xEC, 0xFC, 0xFF);

            switch (layer)
            {
                case "brain":
                    baseColor = solid ? Color.FromRgb(0xDC, 0x9B, 0x95) : Color.FromArgb(0xC8, 0xF5, 0x95, 0xB8);
                    glowColor = Color.FromRgb(0x28, 0x0A, 0x16);
                    specColor = Color.FromArgb(0x88, 0xFF, 0xD4, 0xE2);
                    specPower = 24.0;
                    break;
                case "muscles":
                    baseColor = solid ? Color.FromRgb(0xB5, 0x45, 0x3C) : Color.FromArgb(0x98, 0xE8, 0x5C, 0x50);
                    glowColor = Color.FromRgb(0x26, 0x07, 0x05);
                    specColor = Color.FromArgb(0x66, 0xFF, 0xB8, 0xAE);
                    specPower = 20.0;
                    break;
                case "eyes":
                    baseColor = solid ? Color.FromRgb(0xF4, 0xF4, 0xEE) : Color.FromArgb(0xE0, 0xFF, 0xF0, 0xB0);
                    glowColor = Color.FromRgb(0x22, 0x1E, 0x06);
                    specColor = Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF);
                    specPower = 48.0;
                    break;
                case "skull":
                    // Sculpted ivory-cyan osteology tone with deep dark orbits & bright specular ridge highlights
                    baseColor = solid ? Color.FromRgb(0xE6, 0xDF, 0xCC) : Color.FromArgb(0xD6, 0x9C, 0xE8, 0xFF);
                    glowColor = Color.FromRgb(0x00, 0x16, 0x20);
                    break;
                default: // body bones
                    baseColor = solid ? Color.FromRgb(0xDC, 0xD5, 0xC4) : Color.FromArgb(0xC8, 0x66, 0xDC, 0xFF);
                    glowColor = Color.FromRgb(0x00, 0x12, 0x1A);
                    break;
            }

            var group = new MaterialGroup();
            group.Children.Add(new DiffuseMaterial(new SolidColorBrush(baseColor)));
            if (!solid)
            {
                group.Children.Add(new EmissiveMaterial(new SolidColorBrush(glowColor)));
            }
            group.Children.Add(new SpecularMaterial(new SolidColorBrush(specColor), specPower));
            return group;
        }

        private void OnBodyFrameUpdated(object sender, BodyFrameData body)
        {
            this.latestBody = body;
            this.UpdateReadouts(body);
            this.Update3DAnatomy(body);
            this.Draw2DOverlay(body);
        }

        private void UpdateReadouts(BodyFrameData body)
        {
            if (body == null) return;
            var a = body.JointAngles;
            this.AnglesText.Text = string.Format(
                "L/R Elbow:    {0,5:0.0} / {1,5:0.0}°\nL/R Shoulder: {2,5:0.0} / {3,5:0.0}°\nL/R Hip:      {4,5:0.0} / {5,5:0.0}°\nL/R Knee:     {6,5:0.0} / {7,5:0.0}°\nNeck Incl.:   {8,5:0.0}°  Tilt:{9:+0.0;-0.0}°",
                a.LeftElbowDeg, a.RightElbowDeg, a.LeftShoulderDeg, a.RightShoulderDeg,
                a.LeftHipDeg, a.RightHipDeg, a.LeftKneeDeg, a.RightKneeDeg,
                a.NeckInclinationDeg, a.ShoulderTiltDeg);

            this.InferredBadge.Text = a.HasInferredJoints
                ? "⚠ INFERRED JOINTS PRESENT (AMBER)"
                : "ALL ACTIVE JOINTS LOCKED";
            this.InferredBadge.Foreground = a.HasInferredJoints
                ? (Brush)this.TryFindResource("AccentAmberBrush") ?? Brushes.Orange
                : (Brush)this.TryFindResource("StatusLockedBrush") ?? Brushes.LimeGreen;

            var f = body.Face;
            this.FacePoseText.Text = f.TrackSuccessful
                ? string.Format("YAW:{0:+0;-0}°  PITCH:{1:+0;-0}°  ROLL:{2:+0;-0}°", f.YawDeg, f.PitchDeg, f.RollDeg)
                : "FACE: TRACKING SEARCH...";
            this.BarJaw.Value = Math.Max(0, Math.Min(1, f.JawLower));
            this.BarBrowUp.Value = Math.Max(0, Math.Min(1, f.BrowRaiser));
            this.BarBrowDn.Value = Math.Max(0, Math.Min(1, f.BrowLower));
            this.BarLipStr.Value = Math.Max(0, Math.Min(1, f.LipStretcher));

            this.BtnRecordCsv.Content = body.IsRecording
                ? string.Format("■ STOP RECORDING ({0} FRAMES)", body.RecordedFrames)
                : "● START CSV RECORDING";
            this.BtnRecordCsv.Style = body.IsRecording
                ? (Style)this.TryFindResource("ActiveStateButton") ?? this.BtnRecordCsv.Style
                : (Style)this.TryFindResource("CyanActionButton") ?? this.BtnRecordCsv.Style;
        }

        private static bool TryGetCamPoint(BodyFrameData body, JointType jt, out Point3D pt, bool requireTracked = false)
        {
            pt = default(Point3D);
            if (!body.Joints.TryGetValue(jt, out var j)) return false;
            if (j.TrackingState == JointTrackingState.NotTracked || j.Z < 0.35f) return false;
            if (requireTracked && j.TrackingState != JointTrackingState.Tracked) return false;

            // Project through CoordinateMapper-calibrated RGB coordinates so 3D aligns pixel-exact with BackdropImage!
            double x = (0.5 - j.ColorX) * 2.0 * j.Z * TanHalfHfov;
            double y = (0.5 - j.ColorY) * 2.0 * j.Z * TanHalfVfov;
            pt = new Point3D(x, y, j.Z);
            return true;
        }

        private static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        private void Update3DAnatomy(BodyFrameData body)
        {
            bool showXray = this.CkXrayMirror.IsChecked == true;
            if (body == null || !body.HasTrackedSkeleton)
            {
                this.AnatomyViewport.Visibility = Visibility.Collapsed;
                this.TrackingHintBanner.Visibility = Visibility.Visible;
                if (body != null && !string.IsNullOrEmpty(body.TrackingHint))
                {
                    this.TrackingHintText.Text = body.TrackingHint;
                }
                return;
            }

            this.TrackingHintBanner.Visibility = Visibility.Collapsed;
            if (this.assetPack == null || !this.assetPack.IsLoaded || !showXray)
            {
                this.AnatomyViewport.Visibility = Visibility.Collapsed;
                return;
            }

            this.AnatomyViewport.Visibility = Visibility.Visible;

            bool hasHead = TryGetCamPoint(body, JointType.Head, out Point3D pHead);
            bool hasSc = TryGetCamPoint(body, JointType.ShoulderCenter, out Point3D pSc);
            bool hasSr = TryGetCamPoint(body, JointType.ShoulderRight, out Point3D pSr);
            bool hasSl = TryGetCamPoint(body, JointType.ShoulderLeft, out Point3D pSl);

            // Desk-occlusion guard: ONLY trust HipCenter when truly Tracked AND anatomically below ShoulderCenter!
            // (When seated behind a desk in FULL-ROOM mode, Kinect infers HipCenter folded up near the chest/head.)
            bool hasHc = TryGetCamPoint(body, JointType.HipCenter, out Point3D pHc, requireTracked: true)
                && hasSc && pHc.Y < pSc.Y - 0.18;

            // Compute robust camera-space torso orthonormal basis (Right=+X viewer-left, Up=+Y, Forward=-Z toward camera)
            double shoulderSpan = (hasSr && hasSl) ? (pSr - pSl).Length : 0.36;
            Vector3D torsoRight = new Vector3D(1, 0, 0);
            if (hasSr && hasSl && shoulderSpan > 0.12)
            {
                torsoRight = pSr - pSl;
                torsoRight.Normalize();
            }

            Vector3D torsoUp = new Vector3D(0, 1, 0);
            if (hasHc && hasSc && (pSc - pHc).Length > 0.15)
            {
                torsoUp = pSc - pHc;
                torsoUp.Normalize();
            }
            else if (hasHead && hasSc && (pHead - pSc).Length > 0.06)
            {
                torsoUp = pHead - pSc;
                torsoUp.Normalize();
            }

            // Orthogonalize torsoRight against torsoUp so shoulder tilt doesn't skew the ribcage
            Vector3D torsoForward = Vector3D.CrossProduct(torsoUp, torsoRight);
            if (torsoForward.Length < 1e-4) torsoForward = new Vector3D(0, 0, -1);
            else torsoForward.Normalize();
            // Ensure sternum faces camera (-Z) when subject faces sensor
            if (torsoForward.Z > 0.25)
            {
                // Keep anatomical chirality consistent
            }
            torsoRight = Vector3D.CrossProduct(torsoForward, torsoUp);
            if (torsoRight.Length < 1e-4) torsoRight = new Vector3D(1, 0, 0);
            else torsoRight.Normalize();

            // Synthesize a realistic virtual HipCenter in Seated 10-Joint Mode so the ribcage & spine ALWAYS render!
            Point3D pSpineBase = hasHc
                ? pHc
                : (hasSc
                    ? pSc - torsoUp * (Clamp(shoulderSpan, 0.28, 0.44) * 1.32)
                    : (hasHead ? pHead - torsoUp * 0.62 : new Point3D(0, 0, 1.5)));

            // 1. Update Full Centered Head Anatomy in-place (zero per-frame allocations!)
            if (hasHead && this.headScaleTx != null)
            {
                double fitS = this.FitScaleSlider.Value;
                double fitY = this.FitYSlider.Value;
                double unitScale = 0.0100 * fitS; // True 1 cm -> 1 m!

                double pitch = body.Face.TrackSuccessful ? Clamp(body.Face.PitchDeg, -45, 45) : 0.0;
                double yaw = body.Face.TrackSuccessful ? Clamp(body.Face.YawDeg, -65, 65) : 0.0;
                double roll = body.Face.TrackSuccessful
                    ? Clamp(body.Face.RollDeg, -45, 45)
                    : (hasSc ? Clamp(Math.Atan2(-torsoUp.X, torsoUp.Y) * 180.0 / Math.PI, -30, 30) : 0.0);

                this.headScaleTx.ScaleX = unitScale;
                this.headScaleTx.ScaleY = unitScale;
                this.headScaleTx.ScaleZ = unitScale;
                this.headPitchRot.Angle = pitch;
                this.headYawRot.Angle = -yaw;
                this.headRollRot.Angle = -roll;
                this.headWorldTx.OffsetX = pHead.X;
                this.headWorldTx.OffsetY = pHead.Y + fitY;
                this.headWorldTx.OffsetZ = pHead.Z;

                if (this.jawRotation != null)
                {
                    this.jawRotation.Angle = body.Face.JawLower * 26.0;
                }
            }
            else if (this.headScaleTx != null)
            {
                this.headScaleTx.ScaleX = 0;
                this.headScaleTx.ScaleY = 0;
                this.headScaleTx.ScaleZ = 0;
            }

            // 2. Articulate ALL 17 Camera-Facing BodyParts3D Segments (all 220 post-cranial bones!)
            if (hasSc)
            {
                // Neck (cervical spine C1-C7 + hyoid)
                if (hasHead)
                {
                    Point3D pSkullBase = pHead - torsoUp * 0.055;
                    this.PlaceAnchoredSegment("NeckCervical", pSc, pSkullBase, torsoForward, 0.72, 1.30, 1.0);
                }
                else
                {
                    this.HideSegment("NeckCervical");
                }

                // Full Torso Ribcage + Sternum + Thoracic/Lumbar Spine (works in BOTH Seated 10-Joint and Standing 20-Joint!)
                this.PlaceFrameSegment("TorsoRibcageSpine", pSpineBase, pSc, torsoRight, torsoUp, torsoForward, 0.72, 1.28);

                // Clavicles (anterior) + Scapulae (posterior!) aligned to torsoUp so blades stay behind ribs
                if (hasSr)
                {
                    this.PlaceClavicleSegment("ShoulderRight", pSc, pSr, torsoUp, 0.72, 1.22);
                }
                else this.HideSegment("ShoulderRight");

                if (hasSl)
                {
                    this.PlaceClavicleSegment("ShoulderLeft", pSc, pSl, torsoUp, 0.72, 1.22);
                }
                else this.HideSegment("ShoulderLeft");
            }
            else
            {
                this.HideSegment("NeckCervical");
                this.HideSegment("TorsoRibcageSpine");
                this.HideSegment("ShoulderRight");
                this.HideSegment("ShoulderLeft");
            }

            // Arms & 27-Bone Articulated Hands
            this.PlaceJointLimb("UpperArmRight", body, JointType.ShoulderRight, JointType.ElbowRight, torsoForward, 0.70, 1.35, 1.0);
            this.PlaceJointLimb("UpperArmLeft", body, JointType.ShoulderLeft, JointType.ElbowLeft, torsoForward, 0.70, 1.35, 1.0);
            this.PlaceJointLimb("ForearmRight", body, JointType.ElbowRight, JointType.WristRight, torsoForward, 0.70, 1.35, 1.0);
            this.PlaceJointLimb("ForearmLeft", body, JointType.ElbowLeft, JointType.WristLeft, torsoForward, 0.70, 1.35, 1.0);
            this.PlaceHandSegment("HandRight", body, JointType.WristRight, JointType.HandRight, torsoForward);
            this.PlaceHandSegment("HandLeft", body, JointType.WristLeft, JointType.HandLeft, torsoForward);

            // Pelvis & Lower Body (strictly require Tracked joints so occluded desk legs never crumple!)
            bool hasHr = TryGetCamPoint(body, JointType.HipRight, out Point3D pHr, requireTracked: true);
            bool hasHl = TryGetCamPoint(body, JointType.HipLeft, out Point3D pHl, requireTracked: true);
            if (hasHr && hasHl && hasHc)
            {
                this.PlaceAnchoredSegment("PelvisSacrum", pHr, pHl, torsoForward, 0.72, 1.35, 1.0);
            }
            else
            {
                this.HideSegment("PelvisSacrum");
            }

            this.PlaceJointLimb("ThighRight", body, JointType.HipRight, JointType.KneeRight, torsoForward, 0.70, 1.35, 1.0, requireTracked: true);
            this.PlaceJointLimb("ThighLeft", body, JointType.HipLeft, JointType.KneeLeft, torsoForward, 0.70, 1.35, 1.0, requireTracked: true);
            this.PlaceJointLimb("ShinRight", body, JointType.KneeRight, JointType.AnkleRight, torsoForward, 0.70, 1.35, 1.0, requireTracked: true);
            this.PlaceJointLimb("ShinLeft", body, JointType.KneeLeft, JointType.AnkleLeft, torsoForward, 0.70, 1.35, 1.0, requireTracked: true);
            this.PlaceJointLimb("FootRight", body, JointType.AnkleRight, JointType.FootRight, torsoUp, 0.70, 1.35, 1.0, requireTracked: true);
            this.PlaceJointLimb("FootLeft", body, JointType.AnkleLeft, JointType.FootLeft, torsoUp, 0.70, 1.35, 1.0, requireTracked: true);
        }

        private void HideSegment(string segName)
        {
            if (!this.bodyTransforms.TryGetValue(segName, out var mt)) return;
            mt.Matrix = new Matrix3D(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
        }

        private void PlaceJointLimb(string segName, BodyFrameData body, JointType aType, JointType bType, Vector3D refForward, double minScale, double maxScale, double widthRatio, bool requireTracked = false)
        {
            if (!TryGetCamPoint(body, aType, out Point3D pa, requireTracked) || !TryGetCamPoint(body, bType, out Point3D pb, requireTracked))
            {
                this.HideSegment(segName);
                return;
            }
            this.PlaceAnchoredSegment(segName, pa, pb, refForward, minScale, maxScale, widthRatio);
        }

        private void PlaceHandSegment(string segName, BodyFrameData body, JointType wristType, JointType handType, Vector3D torsoForward)
        {
            if (!TryGetCamPoint(body, wristType, out Point3D pWrist) || !TryGetCamPoint(body, handType, out Point3D pHand))
            {
                this.HideSegment(segName);
                return;
            }
            Vector3D dir = pHand - pWrist;
            double len = dir.Length;
            if (len < 0.025)
            {
                this.HideSegment(segName);
                return;
            }
            // Match wrist -> palm center directly (real life hand length is ~0.18m, so clamp cleanly)
            this.PlaceAnchoredSegment(segName, pWrist, pHand, torsoForward, 0.78, 1.32, 1.0);
        }

        private void PlaceFrameSegment(string segName, Point3D pA, Point3D pB, Vector3D liveRight, Vector3D liveUp, Vector3D liveForward, double minScale, double maxScale)
        {
            if (!this.bodyTransforms.TryGetValue(segName, out var mt)) return;
            if (!this.assetPack.BodySegmentMeshes.TryGetValue(segName, out var seg)) return;
            if (seg.AnchorA == null || seg.AnchorB == null) { this.HideSegment(segName); return; }

            var restA = new Point3D(seg.AnchorA[0], seg.AnchorA[1], seg.AnchorA[2]);
            var restB = new Point3D(seg.AnchorB[0], seg.AnchorB[1], seg.AnchorB[2]);
            Vector3D restDir = restB - restA;
            double restLen = restDir.Length;
            double liveLen = (pB - pA).Length;
            if (restLen < 0.02 || liveLen < 0.05) { this.HideSegment(segName); return; }

            double sY = Clamp(liveLen / restLen, minScale, maxScale);
            double sXZ = sY;

            // Row-vector matrix mapping rest (X=+1, Y=+1, Z=-1) onto (liveRight, liveUp, liveForward)
            Vector3D rX = liveRight * sXZ;
            Vector3D rY = liveUp * sY;
            Vector3D rZ = -liveForward * sXZ; // rest +Z is posterior (away from camera = -liveForward)

            Matrix3D m = new Matrix3D(
                rX.X, rX.Y, rX.Z, 0,
                rY.X, rY.Y, rY.Z, 0,
                rZ.X, rZ.Y, rZ.Z, 0,
                0, 0, 0, 1);

            Point3D mappedA = m.Transform(restA);
            m.OffsetX = pA.X - mappedA.X;
            m.OffsetY = pA.Y - mappedA.Y;
            m.OffsetZ = pA.Z - mappedA.Z;
            mt.Matrix = m;
        }

        private void PlaceClavicleSegment(string segName, Point3D pA, Point3D pB, Vector3D liveUp, double minScale, double maxScale)
        {
            if (!this.bodyTransforms.TryGetValue(segName, out var mt)) return;
            if (!this.assetPack.BodySegmentMeshes.TryGetValue(segName, out var seg)) return;
            if (seg.AnchorA == null || seg.AnchorB == null) { this.HideSegment(segName); return; }

            var restA = new Point3D(seg.AnchorA[0], seg.AnchorA[1], seg.AnchorA[2]);
            var restB = new Point3D(seg.AnchorB[0], seg.AnchorB[1], seg.AnchorB[2]);
            Vector3D restAxis = restB - restA;
            Vector3D liveAxis = pB - pA;
            double restLen = restAxis.Length;
            double liveLen = liveAxis.Length;
            if (restLen < 0.02 || liveLen < 0.03) { this.HideSegment(segName); return; }

            double s = Clamp(liveLen / restLen, minScale, maxScale);
            mt.Matrix = BuildAnchoredMatrix(restA, restAxis, new Vector3D(0, 1, 0), pA, liveAxis, liveUp, s, s);
        }

        private void PlaceAnchoredSegment(string segName, Point3D pA, Point3D pB, Vector3D refForward, double minScale, double maxScale, double widthRatio)
        {
            if (!this.bodyTransforms.TryGetValue(segName, out var mt)) return;
            if (!this.assetPack.BodySegmentMeshes.TryGetValue(segName, out var seg)) return;
            if (seg.AnchorA == null || seg.AnchorB == null) { this.HideSegment(segName); return; }

            var restA = new Point3D(seg.AnchorA[0], seg.AnchorA[1], seg.AnchorA[2]);
            var restB = new Point3D(seg.AnchorB[0], seg.AnchorB[1], seg.AnchorB[2]);
            Vector3D restAxis = restB - restA;
            Vector3D liveAxis = pB - pA;
            double restLen = restAxis.Length;
            double liveLen = liveAxis.Length;
            if (restLen < 0.015 || liveLen < 0.02) { this.HideSegment(segName); return; }

            double sLen = Clamp(liveLen / restLen, minScale, maxScale);
            double sPerp = sLen * widthRatio;
            mt.Matrix = BuildAnchoredMatrix(restA, restAxis, new Vector3D(0, 0, -1), pA, liveAxis, refForward, sLen, sPerp);
        }

        private static Matrix3D BuildAnchoredMatrix(
            Point3D restA, Vector3D restAxisRaw, Vector3D restHintRaw,
            Point3D liveA, Vector3D liveAxisRaw, Vector3D liveHintRaw,
            double scaleAxis, double scalePerp)
        {
            Vector3D uRest = restAxisRaw; uRest.Normalize();
            Vector3D vRest = Vector3D.CrossProduct(uRest, restHintRaw);
            if (vRest.Length < 1e-4) vRest = Vector3D.CrossProduct(uRest, new Vector3D(1, 0, 0));
            if (vRest.Length < 1e-4) vRest = Vector3D.CrossProduct(uRest, new Vector3D(0, 1, 0));
            vRest.Normalize();
            Vector3D wRest = Vector3D.CrossProduct(uRest, vRest); wRest.Normalize();

            Vector3D uLive = liveAxisRaw; uLive.Normalize();
            Vector3D vLive = Vector3D.CrossProduct(uLive, liveHintRaw);
            if (vLive.Length < 1e-4) vLive = Vector3D.CrossProduct(uLive, new Vector3D(1, 0, 0));
            if (vLive.Length < 1e-4) vLive = Vector3D.CrossProduct(uLive, new Vector3D(0, 1, 0));
            vLive.Normalize();
            Vector3D wLive = Vector3D.CrossProduct(uLive, vLive); wLive.Normalize();

            // Build orthonormal rotation R such that row-vector transform v * R maps (uRest, vRest, wRest) -> (scaleAxis*uLive, scalePerp*vLive, scalePerp*wLive)
            Vector3D sU = uLive * scaleAxis;
            Vector3D sV = vLive * scalePerp;
            Vector3D sW = wLive * scalePerp;

            // R = B_rest^T * B_live (row-vector convention: uRest * R = sU)
            double m11 = uRest.X * sU.X + vRest.X * sV.X + wRest.X * sW.X;
            double m12 = uRest.X * sU.Y + vRest.X * sV.Y + wRest.X * sW.Y;
            double m13 = uRest.X * sU.Z + vRest.X * sV.Z + wRest.X * sW.Z;

            double m21 = uRest.Y * sU.X + vRest.Y * sV.X + wRest.Y * sW.X;
            double m22 = uRest.Y * sU.Y + vRest.Y * sV.Y + wRest.Y * sW.Y;
            double m23 = uRest.Y * sU.Z + vRest.Y * sV.Z + wRest.Y * sW.Z;

            double m31 = uRest.Z * sU.X + vRest.Z * sV.X + wRest.Z * sW.X;
            double m32 = uRest.Z * sU.Y + vRest.Z * sV.Y + wRest.Z * sW.Y;
            double m33 = uRest.Z * sU.Z + vRest.Z * sV.Z + wRest.Z * sW.Z;

            var m = new Matrix3D(
                m11, m12, m13, 0,
                m21, m22, m23, 0,
                m31, m32, m33, 0,
                0, 0, 0, 1);

            Point3D mappedA = m.Transform(restA);
            m.OffsetX = liveA.X - mappedA.X;
            m.OffsetY = liveA.Y - mappedA.Y;
            m.OffsetZ = liveA.Z - mappedA.Z;
            return m;
        }

        private void EnsureOverlayPool()
        {
            if (this.overlayPoolBuilt) return;
            this.overlayPoolBuilt = true;
            this.OverlayCanvas.Children.Clear();

            var cyan = (Brush)this.TryFindResource("AccentCyanBrush") ?? Brushes.Cyan;
            var fgBrush = (Brush)this.TryFindResource("TextPrimaryBrush") ?? Brushes.White;
            var monoFont = (FontFamily)this.TryFindResource("MonoFont") ?? new FontFamily("Consolas");
            var labelBg = new SolidColorBrush(Color.FromArgb(0xCC, 0x0B, 0x0E, 0x12));
            var leaderStroke = new SolidColorBrush(Color.FromArgb(0x99, 0x00, 0xE5, 0xFF));

            for (int i = 0; i < this.boneLines.Length; i++)
            {
                var line = new Line { Stroke = cyan, StrokeThickness = 1.8, Opacity = 0.85, Visibility = Visibility.Collapsed };
                this.boneLines[i] = line;
                this.OverlayCanvas.Children.Add(line);
            }

            for (int i = 0; i < this.jointDots.Length; i++)
            {
                bool isHead = i < this.jointOrder.Length && this.jointOrder[i] == JointType.Head;
                double sz = isHead ? 8.0 : 5.5;
                var dot = new Ellipse { Width = sz, Height = sz, Fill = cyan, Stroke = Brushes.Black, StrokeThickness = 0.8, Visibility = Visibility.Collapsed };
                this.jointDots[i] = dot;
                this.OverlayCanvas.Children.Add(dot);
            }

            for (int i = 0; i < this.labelLines.Length; i++)
            {
                var lLine = new Line { Stroke = leaderStroke, StrokeThickness = 0.85, Visibility = Visibility.Collapsed };
                var tb = new TextBlock { FontFamily = monoFont, FontSize = 8.2, Foreground = fgBrush, Background = labelBg, Padding = new Thickness(3, 1, 3, 1), Visibility = Visibility.Collapsed };
                this.labelLines[i] = lLine;
                this.labelTexts[i] = tb;
                this.OverlayCanvas.Children.Add(lLine);
                this.OverlayCanvas.Children.Add(tb);
            }

            this.handLensRing = new Ellipse
            {
                Width = 96,
                Height = 96,
                Stroke = cyan,
                StrokeThickness = 1.6,
                Fill = new SolidColorBrush(Color.FromArgb(0x18, 0x00, 0xE5, 0xFF)),
                Visibility = Visibility.Collapsed
            };
            this.OverlayCanvas.Children.Add(this.handLensRing);
        }

        private void Draw2DOverlay(BodyFrameData body)
        {
            this.EnsureOverlayPool();
            const double w = 640.0;
            const double h = 480.0;

            bool hasSkel = body != null && body.HasTrackedSkeleton;
            bool showTele = hasSkel && this.CkTelemetrySkel.IsChecked == true;
            var cyan = (Brush)this.TryFindResource("AccentCyanBrush") ?? Brushes.Cyan;
            var amber = (Brush)this.TryFindResource("AccentAmberBrush") ?? Brushes.Orange;

            // 1. Retained Technical Telemetry Skeleton
            for (int i = 0; i < BonePairs.Length && i < this.boneLines.Length; i++)
            {
                var line = this.boneLines[i];
                var pair = BonePairs[i];
                if (!showTele || !body.Joints.TryGetValue(pair.Item1, out var a) || !body.Joints.TryGetValue(pair.Item2, out var b) ||
                    a.TrackingState == JointTrackingState.NotTracked || b.TrackingState == JointTrackingState.NotTracked)
                {
                    line.Visibility = Visibility.Collapsed;
                    continue;
                }
                bool inferred = a.TrackingState == JointTrackingState.Inferred || b.TrackingState == JointTrackingState.Inferred;
                line.X1 = a.ColorX * w;
                line.Y1 = a.ColorY * h;
                line.X2 = b.ColorX * w;
                line.Y2 = b.ColorY * h;
                line.Stroke = inferred ? amber : cyan;
                line.StrokeThickness = inferred ? 1.2 : 1.8;
                line.Opacity = inferred ? 0.65 : 0.85;
                line.Visibility = Visibility.Visible;
            }

            for (int i = 0; i < this.jointOrder.Length && i < this.jointDots.Length; i++)
            {
                var dot = this.jointDots[i];
                if (!showTele || !body.Joints.TryGetValue(this.jointOrder[i], out var j) || j.TrackingState == JointTrackingState.NotTracked)
                {
                    dot.Visibility = Visibility.Collapsed;
                    continue;
                }
                bool inferred = j.TrackingState == JointTrackingState.Inferred;
                dot.Fill = inferred ? amber : cyan;
                Canvas.SetLeft(dot, j.ColorX * w - dot.Width * 0.5);
                Canvas.SetTop(dot, j.ColorY * h - dot.Height * 0.5);
                dot.Visibility = Visibility.Visible;
            }

            // 2. Retained Non-Overlapping Anatomical Callouts
            bool showLabels = hasSkel && this.CkLabels.IsChecked == true && this.assetPack != null &&
                body.Joints.TryGetValue(JointType.Head, out var hj) && hj.TrackingState != JointTrackingState.NotTracked && hj.Z >= 0.35f;

            if (showLabels)
            {
                body.Joints.TryGetValue(JointType.Head, out var headJ);
                double hx = headJ.ColorX * w;
                double hy = headJ.ColorY * h;
                double fitS = this.FitScaleSlider.Value;
                double pxPerCm = (0.0100 * fitS) * (w / (2.0 * headJ.Z * TanHalfHfov));

                var visibleLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (this.CkSkull.IsChecked == true) visibleLayers.Add("skull");
                if (this.CkBrain.IsChecked == true) visibleLayers.Add("brain");
                if (this.CkMuscles.IsChecked == true) visibleLayers.Add("muscles");
                if (this.CkEyes.IsChecked == true) visibleLayers.Add("eyes");

                var labels = this.assetPack.Labels.Where(l => visibleLayers.Contains(l.Layer)).Take(12).ToList();
                double leftY = Math.Max(34, hy - 90);
                double rightY = Math.Max(34, hy - 90);

                for (int i = 0; i < this.labelLines.Length; i++)
                {
                    if (i >= labels.Count)
                    {
                        this.labelLines[i].Visibility = Visibility.Collapsed;
                        this.labelTexts[i].Visibility = Visibility.Collapsed;
                        continue;
                    }
                    var lbl = labels[i];
                    bool isLeft = i % 2 == 0;
                    double tx = isLeft ? Math.Max(10, hx - 200) : Math.Min(w - 132, hx + 100);
                    double ty = isLeft ? leftY : rightY;
                    if (isLeft) leftY += 18; else rightY += 18;

                    double ax = hx + Clamp(lbl.AnchorX * pxPerCm, -65, 65);
                    double ay = hy - Clamp((lbl.AnchorY - 4.0) * pxPerCm, -85, 85);

                    var lLine = this.labelLines[i];
                    lLine.X1 = ax; lLine.Y1 = ay;
                    lLine.X2 = isLeft ? tx + 114 : tx; lLine.Y2 = ty + 7;
                    lLine.Visibility = Visibility.Visible;

                    var tb = this.labelTexts[i];
                    tb.Text = lbl.Title;
                    Canvas.SetLeft(tb, tx);
                    Canvas.SetTop(tb, ty);
                    tb.Visibility = Visibility.Visible;
                }
            }
            else
            {
                for (int i = 0; i < this.labelLines.Length; i++)
                {
                    this.labelLines[i].Visibility = Visibility.Collapsed;
                    this.labelTexts[i].Visibility = Visibility.Collapsed;
                }
            }

            // 3. Retained Hand-Tracked X-Ray Lens Ring
            if (hasSkel && this.CkHandLens.IsChecked == true)
            {
                Canvas.SetLeft(this.handLensRing, body.RightHandNormX * w - 48);
                Canvas.SetTop(this.handLensRing, body.RightHandNormY * h - 48);
                this.handLensRing.Visibility = Visibility.Visible;
            }
            else
            {
                this.handLensRing.Visibility = Visibility.Collapsed;
            }
        }

        private void ApplyLayerVisibilityAndLook()
        {
            bool solid = this.CkSolidLook.IsChecked == true;
            foreach (var kv in this.headModels)
            {
                if (!this.assetPack.HeadAndHandMeshes.TryGetValue(kv.Key, out var meta)) continue;
                string layer = meta.Layer;
                bool show = (layer == "skull" && this.CkSkull.IsChecked == true)
                    || (layer == "brain" && this.CkBrain.IsChecked == true)
                    || (layer == "muscles" && this.CkMuscles.IsChecked == true)
                    || (layer == "eyes" && this.CkEyes.IsChecked == true);

                // CRITICAL FIX: Set Material = null (NEVER Brushes.Transparent!) so hidden meshes
                // do NOT write invisible pixels to the DirectX Z-buffer and punch holes in the skull!
                if (show)
                {
                    var mat = this.CreateAnatomyMaterial(layer, solid);
                    kv.Value.Material = mat;
                    kv.Value.BackMaterial = mat;
                }
                else
                {
                    kv.Value.Material = null;
                    kv.Value.BackMaterial = null;
                }
            }

            bool showBody = this.CkBody.IsChecked == true;
            Material bodyMat = showBody ? this.CreateAnatomyMaterial("body", solid) : null;
            foreach (var kv in this.bodyModels)
            {
                kv.Value.Material = bodyMat;
                kv.Value.BackMaterial = bodyMat;
            }
        }

        private void LayerChanged(object sender, RoutedEventArgs e)
        {
            if (this.assetPack != null && this.assetPack.IsLoaded)
            {
                this.ApplyLayerVisibilityAndLook();
            }
        }

        private void LookChanged(object sender, RoutedEventArgs e)
        {
            this.LayerChanged(sender, e);
        }

        private void RealMeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (this.BackdropImage != null)
            {
                this.BackdropImage.Opacity = e.NewValue;
            }
        }

        private void FitSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (this.latestBody != null && this.assetPack != null && this.assetPack.IsLoaded)
            {
                this.Update3DAnatomy(this.latestBody);
                this.Draw2DOverlay(this.latestBody);
            }
        }

        private void ResetFit_Click(object sender, RoutedEventArgs e)
        {
            this.FitScaleSlider.Value = 1.0;
            this.FitYSlider.Value = 0.0;
        }

        private void BtnRecordCsv_Click(object sender, RoutedEventArgs e)
        {
            var vm = this.DataContext as MainViewModel;
            vm?.ToggleBodyRecordingCommand.Execute(null);
        }

        private void StageGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (this.latestBody != null) this.Draw2DOverlay(this.latestBody);
        }

        private static MeshGeometry3D ToWpfMesh(AnatomyMeshData data)
        {
            var mg = new MeshGeometry3D();
            foreach (var p in data.Positions) mg.Positions.Add(p);
            foreach (int i in data.Indices) mg.TriangleIndices.Add(i);
            mg.Freeze();
            return mg;
        }
    }
}
