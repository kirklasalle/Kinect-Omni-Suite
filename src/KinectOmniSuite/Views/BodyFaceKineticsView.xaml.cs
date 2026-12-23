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
        private readonly Dictionary<string, Transform3DGroup> bodyTransforms = new Dictionary<string, Transform3DGroup>(StringComparer.OrdinalIgnoreCase);
        private Model3DGroup headGroup3D;
        private AxisAngleRotation3D jawRotation;
        private Transform3DGroup headTransformGroup;
        private BodyFrameData latestBody;
        private bool wired;

        public BodyFaceKineticsView()
        {
            this.InitializeComponent();
            this.Loaded += this.OnLoaded;
            this.DataContextChanged += (s, e) => this.TryWireViewModel();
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
                    "  |  {0} HEAD/HAND + {1} BODY SEGMENTS ({2:N0} TRIS)",
                    this.assetPack.HeadAndHandMeshes.Count,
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
            this.headTransformGroup = new Transform3DGroup();
            this.headGroup3D.Transform = this.headTransformGroup;

            foreach (var kv in this.assetPack.HeadAndHandMeshes)
            {
                if (kv.Key.StartsWith("hand_", StringComparison.OrdinalIgnoreCase) || kv.Key == "skin")
                {
                    continue;
                }

                var mesh = ToWpfMesh(kv.Value);
                var model = new GeometryModel3D(mesh, this.CreateAnatomyMaterial(kv.Value.Layer, false));
                model.BackMaterial = model.Material;

                if (kv.Key.Equals("jaw", StringComparison.OrdinalIgnoreCase))
                {
                    // Hinged mandible rotation around xray-mirror's exact jawPivot!
                    var jp = this.assetPack.JawPivot;
                    this.jawRotation = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
                    var jtg = new Transform3DGroup();
                    jtg.Children.Add(new TranslateTransform3D(-jp.X, -jp.Y, -jp.Z));
                    jtg.Children.Add(new RotateTransform3D(this.jawRotation));
                    jtg.Children.Add(new TranslateTransform3D(jp.X, jp.Y, jp.Z));
                    model.Transform = jtg;
                }

                this.headModels[kv.Key] = model;
                this.headGroup3D.Children.Add(model);
            }
            this.HeadRootVisual.Content = this.headGroup3D;

            var bodyGroup = new Model3DGroup();
            foreach (var kv in this.assetPack.BodySegmentMeshes)
            {
                var mesh = ToWpfMesh(kv.Value);
                var model = new GeometryModel3D(mesh, this.CreateAnatomyMaterial("body", false));
                model.BackMaterial = model.Material;
                var tg = new Transform3DGroup();
                model.Transform = tg;
                this.bodyModels[kv.Key] = model;
                this.bodyTransforms[kv.Key] = tg;
                bodyGroup.Children.Add(model);
            }
            this.BodyRootVisual.Content = bodyGroup;
            this.ApplyLayerVisibilityAndLook();
        }

        private Material CreateAnatomyMaterial(string layer, bool solid)
        {
            Color baseColor;
            Color glowColor;
            switch (layer)
            {
                case "brain":
                    baseColor = solid ? Color.FromRgb(0xE2, 0xA3, 0x9D) : Color.FromArgb(0x98, 0xFF, 0x9F, 0xC0);
                    glowColor = Color.FromRgb(0x70, 0x20, 0x45);
                    break;
                case "muscles":
                    baseColor = solid ? Color.FromRgb(0xB5, 0x45, 0x3C) : Color.FromArgb(0x8A, 0xFF, 0x6B, 0x5E);
                    glowColor = Color.FromRgb(0x68, 0x18, 0x12);
                    break;
                case "eyes":
                    baseColor = solid ? Color.FromRgb(0xF4, 0xF4, 0xEE) : Color.FromArgb(0xC8, 0xFF, 0xF3, 0xA8);
                    glowColor = Color.FromRgb(0x60, 0x55, 0x15);
                    break;
                case "skull":
                    baseColor = solid ? Color.FromRgb(0xE9, 0xE2, 0xCF) : Color.FromArgb(0x9E, 0xBF, 0xE3, 0xFF);
                    glowColor = Color.FromRgb(0x00, 0x6A, 0x80);
                    break;
                default: // body bones
                    baseColor = solid ? Color.FromRgb(0xDE, 0xD8, 0xC8) : Color.FromArgb(0x88, 0x00, 0xD8, 0xFF);
                    glowColor = Color.FromRgb(0x00, 0x58, 0x6E);
                    break;
            }

            var group = new MaterialGroup();
            group.Children.Add(new DiffuseMaterial(new SolidColorBrush(baseColor)));
            if (!solid)
            {
                group.Children.Add(new EmissiveMaterial(new SolidColorBrush(glowColor)));
            }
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
                ? (Brush)this.FindResource("AccentAmberBrush")
                : (Brush)this.FindResource("StatusLockedBrush");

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
        }

        private void Update3DAnatomy(BodyFrameData body)
        {
            bool showXray = this.CkXrayMirror.IsChecked == true;
            if (body == null || !body.HasTrackedSkeleton)
            {
                // CRITICAL: Always collapse Viewport3D when no skeleton is tracked so raw unscaled
                // origin meshes NEVER fill the camera viewport!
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

            // 1. Update Head Anatomy (Skull + Hinged Jaw + Brain + Muscles + Eyes)
            if (body.Joints.TryGetValue(JointType.Head, out var headJoint) &&
                headJoint.TrackingState != JointTrackingState.NotTracked && headJoint.Z >= 0.35f)
            {
                double fitS = this.FitScaleSlider.Value;
                double fitY = this.FitYSlider.Value;
                double unitScale = 0.0115 * fitS; // cm -> meters

                this.headTransformGroup.Children.Clear();
                this.headTransformGroup.Children.Add(new ScaleTransform3D(unitScale, unitScale, unitScale));
                this.headTransformGroup.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), body.Face.PitchDeg)));
                this.headTransformGroup.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), -body.Face.YawDeg + 180.0)));
                this.headTransformGroup.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), -body.Face.RollDeg)));
                this.headTransformGroup.Children.Add(new TranslateTransform3D(-headJoint.X, headJoint.Y + fitY, headJoint.Z));

                if (this.jawRotation != null)
                {
                    this.jawRotation.Angle = body.Face.JawLower * 26.0;
                }
            }
            else if (this.headTransformGroup != null)
            {
                this.headTransformGroup.Children.Clear();
                this.headTransformGroup.Children.Add(new ScaleTransform3D(0, 0, 0));
            }

            // 2. Articulate ALL 14 REAL BodyParts3D Post-Cranial Segments onto Kinect's 20 joints!
            this.PlaceSegmentBetween("TorsoRibcageSpine", body, JointType.HipCenter, JointType.ShoulderCenter, 0.85);
            this.PlaceSegmentBetween("PelvisSacrum", body, JointType.HipCenter, JointType.Spine, 1.0);
            this.PlaceSegmentBetween("ShoulderLeft", body, JointType.ShoulderCenter, JointType.ShoulderLeft, 1.15);
            this.PlaceSegmentBetween("ShoulderRight", body, JointType.ShoulderCenter, JointType.ShoulderRight, 1.15);
            this.PlaceSegmentBetween("UpperArmLeft", body, JointType.ShoulderLeft, JointType.ElbowLeft, 1.0);
            this.PlaceSegmentBetween("UpperArmRight", body, JointType.ShoulderRight, JointType.ElbowRight, 1.0);
            this.PlaceSegmentBetween("ForearmLeft", body, JointType.ElbowLeft, JointType.WristLeft, 1.0);
            this.PlaceSegmentBetween("ForearmRight", body, JointType.ElbowRight, JointType.WristRight, 1.0);
            this.PlaceSegmentBetween("ThighLeft", body, JointType.HipLeft, JointType.KneeLeft, 1.0);
            this.PlaceSegmentBetween("ThighRight", body, JointType.HipRight, JointType.KneeRight, 1.0);
            this.PlaceSegmentBetween("ShinLeft", body, JointType.KneeLeft, JointType.AnkleLeft, 1.0);
            this.PlaceSegmentBetween("ShinRight", body, JointType.KneeRight, JointType.AnkleRight, 1.0);
            this.PlaceSegmentBetween("FootLeft", body, JointType.AnkleLeft, JointType.FootLeft, 0.9);
            this.PlaceSegmentBetween("FootRight", body, JointType.AnkleRight, JointType.FootRight, 0.9);
        }

        private void PlaceSegmentBetween(string segName, BodyFrameData body, JointType aType, JointType bType, double widthScale)
        {
            if (!this.bodyTransforms.TryGetValue(segName, out var tg)) return;
            if (!this.assetPack.BodySegmentMeshes.TryGetValue(segName, out var seg)) return;
            if (!body.Joints.TryGetValue(aType, out var ja) || !body.Joints.TryGetValue(bType, out var jb) ||
                ja.TrackingState == JointTrackingState.NotTracked || jb.TrackingState == JointTrackingState.NotTracked ||
                ja.Z < 0.35f || jb.Z < 0.35f)
            {
                // Collapse untracked segments (e.g., lower body in Seated 10-joint mode)
                tg.Children.Clear();
                tg.Children.Add(new ScaleTransform3D(0, 0, 0));
                return;
            }

            var pa = new Point3D(-ja.X, ja.Y, ja.Z);
            var pb = new Point3D(-jb.X, jb.Y, jb.Z);
            Vector3D dir = pb - pa;
            double boneLen = dir.Length;
            if (boneLen < 0.02)
            {
                tg.Children.Clear();
                tg.Children.Add(new ScaleTransform3D(0, 0, 0));
                return;
            }

            double segLen = Math.Max(0.05, seg.Size[1]);
            double sY = boneLen / segLen;
            double sXZ = sY * widthScale;

            Vector3D defaultUp = new Vector3D(0, 1, 0);
            Vector3D normDir = dir;
            normDir.Normalize();
            if (segName == "PelvisSacrum")
            {
                sY = 0.25;
                sXZ = 0.26;
            }
            else if (segName == "TorsoRibcageSpine")
            {
                sY = boneLen / Math.Max(0.2, seg.Size[1]) * 1.15;
                sXZ = sY * 0.95;
            }
            else if (segName.StartsWith("Shoulder", StringComparison.Ordinal))
            {
                sY = boneLen / Math.Max(0.1, seg.Size[0]) * 1.1;
                sXZ = sY;
            }

            Vector3D axis = Vector3D.CrossProduct(defaultUp, normDir);
            double angle = Vector3D.AngleBetween(defaultUp, normDir);

            Point3D mid = new Point3D((pa.X + pb.X) * 0.5, (pa.Y + pb.Y) * 0.5, (pa.Z + pb.Z) * 0.5);

            tg.Children.Clear();
            tg.Children.Add(new TranslateTransform3D(-seg.Center[0], -seg.Center[1], -seg.Center[2]));
            tg.Children.Add(new ScaleTransform3D(sXZ, sY, sXZ));
            if (axis.Length > 1e-4 && !segName.StartsWith("Shoulder", StringComparison.Ordinal) && segName != "TorsoRibcageSpine" && segName != "PelvisSacrum")
            {
                tg.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(axis, angle)));
            }
            tg.Children.Add(new TranslateTransform3D(mid.X, mid.Y, mid.Z));
        }

        private void Draw2DOverlay(BodyFrameData body)
        {
            this.OverlayCanvas.Children.Clear();
            double w = this.OverlayCanvas.ActualWidth;
            double h = this.OverlayCanvas.ActualHeight;
            if (w <= 10 || h <= 10 || !body.HasTrackedSkeleton) return;

            // 1. Technical Telemetry Skeleton (cyan = tracked, amber = inferred)
            if (this.CkTelemetrySkel.IsChecked == true)
            {
                var cyan = (Brush)this.FindResource("AccentCyanBrush");
                var amber = (Brush)this.FindResource("AccentAmberBrush");

                foreach (var pair in BonePairs)
                {
                    if (!body.Joints.TryGetValue(pair.Item1, out var a) || !body.Joints.TryGetValue(pair.Item2, out var b)) continue;
                    if (a.TrackingState == JointTrackingState.NotTracked || b.TrackingState == JointTrackingState.NotTracked) continue;
                    bool inferred = a.TrackingState == JointTrackingState.Inferred || b.TrackingState == JointTrackingState.Inferred;
                    var line = new Line
                    {
                        X1 = a.ColorX * w,
                        Y1 = a.ColorY * h,
                        X2 = b.ColorX * w,
                        Y2 = b.ColorY * h,
                        Stroke = inferred ? amber : cyan,
                        StrokeThickness = inferred ? 1.5 : 2.2,
                        Opacity = inferred ? 0.7 : 0.9
                    };
                    if (inferred) line.StrokeDashArray = new DoubleCollection { 3, 2 };
                    this.OverlayCanvas.Children.Add(line);
                }

                foreach (var j in body.Joints.Values)
                {
                    if (j.TrackingState == JointTrackingState.NotTracked) continue;
                    bool inferred = j.TrackingState == JointTrackingState.Inferred;
                    var dot = new Ellipse
                    {
                        Width = j.JointType == JointType.Head ? 10 : 7,
                        Height = j.JointType == JointType.Head ? 10 : 7,
                        Fill = inferred ? amber : cyan,
                        Stroke = Brushes.Black,
                        StrokeThickness = 1
                    };
                    Canvas.SetLeft(dot, j.ColorX * w - dot.Width * 0.5);
                    Canvas.SetTop(dot, j.ColorY * h - dot.Height * 0.5);
                    this.OverlayCanvas.Children.Add(dot);
                }
            }

            // 2. Non-overlapping Left/Right Column Anatomical Labels (ported from xray-mirror drawLabels)
            if (this.CkLabels.IsChecked == true && this.assetPack != null && body.Joints.TryGetValue(JointType.Head, out var hj))
            {
                double hx = hj.ColorX * w;
                double hy = hj.ColorY * h;
                var visibleLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (this.CkSkull.IsChecked == true) visibleLayers.Add("skull");
                if (this.CkBrain.IsChecked == true) visibleLayers.Add("brain");
                if (this.CkMuscles.IsChecked == true) visibleLayers.Add("muscles");
                if (this.CkEyes.IsChecked == true) visibleLayers.Add("eyes");

                var labels = this.assetPack.Labels.Where(l => visibleLayers.Contains(l.Layer)).Take(12).ToList();
                double leftY = Math.Max(42, hy - 110);
                double rightY = Math.Max(42, hy - 110);
                for (int i = 0; i < labels.Count; i++)
                {
                    var lbl = labels[i];
                    bool isLeft = i % 2 == 0;
                    double tx = isLeft ? Math.Max(14, hx - 220) : Math.Min(w - 135, hx + 115);
                    double ty = isLeft ? leftY : rightY;
                    if (isLeft) leftY += 20; else rightY += 20;

                    double ax = hx + Math.Max(-45, Math.Min(45, lbl.AnchorX * 4.5));
                    double ay = hy - Math.Max(-45, Math.Min(45, lbl.AnchorY * 4.5));

                    var leader = new Line
                    {
                        X1 = ax,
                        Y1 = ay,
                        X2 = isLeft ? tx + 108 : tx,
                        Y2 = ty + 8,
                        Stroke = new SolidColorBrush(Color.FromArgb(0x99, 0x00, 0xE5, 0xFF)),
                        StrokeThickness = 1
                    };
                    this.OverlayCanvas.Children.Add(leader);

                    var tb = new TextBlock
                    {
                        Text = lbl.Title,
                        FontFamily = (FontFamily)this.FindResource("MonoFont"),
                        FontSize = 9.5,
                        Foreground = (Brush)this.FindResource("TextPrimaryBrush"),
                        Background = new SolidColorBrush(Color.FromArgb(0xC0, 0x0B, 0x0E, 0x12)),
                        Padding = new Thickness(4, 1, 4, 1)
                    };
                    Canvas.SetLeft(tb, tx);
                    Canvas.SetTop(tb, ty);
                    this.OverlayCanvas.Children.Add(tb);
                }
            }

            // 3. Hand-Tracked X-Ray Lens Ring
            if (this.CkHandLens.IsChecked == true)
            {
                double lx = body.RightHandNormX * w;
                double ly = body.RightHandNormY * h;
                var ring = new Ellipse
                {
                    Width = 110,
                    Height = 110,
                    Stroke = (Brush)this.FindResource("AccentCyanBrush"),
                    StrokeThickness = 2,
                    Fill = new SolidColorBrush(Color.FromArgb(0x18, 0x00, 0xE5, 0xFF))
                };
                Canvas.SetLeft(ring, lx - 55);
                Canvas.SetTop(ring, ly - 55);
                this.OverlayCanvas.Children.Add(ring);
            }
        }

        private void ApplyLayerVisibilityAndLook()
        {
            bool solid = this.CkSolidLook.IsChecked == true;
            foreach (var kv in this.headModels)
            {
                string layer = this.assetPack.HeadAndHandMeshes[kv.Key].Layer;
                bool show = (layer == "skull" && this.CkSkull.IsChecked == true)
                    || (layer == "brain" && this.CkBrain.IsChecked == true)
                    || (layer == "muscles" && this.CkMuscles.IsChecked == true)
                    || (layer == "eyes" && this.CkEyes.IsChecked == true);
                kv.Value.Material = show ? this.CreateAnatomyMaterial(layer, solid) : new DiffuseMaterial(Brushes.Transparent);
                kv.Value.BackMaterial = kv.Value.Material;
            }

            bool showBody = this.CkBody.IsChecked == true;
            foreach (var kv in this.bodyModels)
            {
                kv.Value.Material = showBody ? this.CreateAnatomyMaterial("body", solid) : new DiffuseMaterial(Brushes.Transparent);
                kv.Value.BackMaterial = kv.Value.Material;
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
