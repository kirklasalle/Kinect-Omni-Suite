using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using KinectCore.Models;
using KinectCore.Services;
using KinectOmniSuite.ViewModels;

namespace KinectOmniSuite.Views
{
    public partial class AppliedModesView : UserControl
    {
        private MainViewModel viewModel;
        private readonly List<Ellipse> particleTrail = new List<Ellipse>();
        private static readonly Brush[] PlayerBrushes =
        {
            new SolidColorBrush(Color.FromRgb(0x00, 0xE5, 0xFF)),
            new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x00)),
            new SolidColorBrush(Color.FromRgb(0x00, 0xE6, 0x76)),
            new SolidColorBrush(Color.FromRgb(0xFF, 0x52, 0x52)),
            new SolidColorBrush(Color.FromRgb(0xB3, 0x88, 0xFF)),
            new SolidColorBrush(Color.FromRgb(0xFF, 0x80, 0xAB))
        };

        public AppliedModesView()
        {
            this.InitializeComponent();
            this.DataContextChanged += this.OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (this.viewModel != null)
            {
                this.viewModel.AppliedModesUpdated -= this.OnAppliedModesUpdated;
            }
            this.viewModel = e.NewValue as MainViewModel;
            if (this.viewModel != null)
            {
                this.viewModel.AppliedModesUpdated += this.OnAppliedModesUpdated;
            }
        }

        private void OnAppliedModesUpdated(object sender, AppliedModesSnapshot snap)
        {
            if (snap == null) return;
            if (snap.ActiveMode == AppliedModeKind.SpatialSentry)
            {
                this.RenderSentryRadar(snap.Sentry);
            }
            else if (snap.ActiveMode == AppliedModeKind.InteractiveArt)
            {
                this.RenderArtStage(snap.Art);
            }
        }

        private void SentryRadarCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            this.RenderSentryRadar(this.viewModel != null ? this.viewModel.LatestSentryState : null);
        }

        private void ArtStageCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            this.RenderArtStage(this.viewModel != null ? this.viewModel.LatestArtState : null);
        }

        private void RenderSentryRadar(SpatialSentryState state)
        {
            double w = this.SentryRadarCanvas.ActualWidth;
            double h = this.SentryRadarCanvas.ActualHeight;
            if (w < 40 || h < 40) return;

            this.SentryRadarCanvas.Children.Clear();
            double ox = w * 0.5;
            double oy = h - 22;
            double maxRadius = Math.Min(h - 36, w * 0.85);
            const double maxRangeMeters = 4.5;
            double halfFovRad = (SpatialSentryEngine.HorizontalFovDeg * 0.5) * Math.PI / 180.0;

            var gridBrush = new SolidColorBrush(Color.FromRgb(0x25, 0x30, 0x3F));
            var cyanBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xE5, 0xFF));
            var amberBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x00));

            // Range rings (1m..4m)
            for (int m = 1; m <= 4; m++)
            {
                double r = maxRadius * (m / maxRangeMeters);
                var arc = new Path
                {
                    Stroke = gridBrush,
                    StrokeThickness = 1,
                    Data = Geometry.Parse(string.Format(
                        "M {0:0.0},{1:0.0} A {2:0.0},{2:0.0} 0 0 1 {3:0.0},{4:0.0}",
                        ox - Math.Sin(halfFovRad) * r, oy - Math.Cos(halfFovRad) * r,
                        r,
                        ox + Math.Sin(halfFovRad) * r, oy - Math.Cos(halfFovRad) * r))
                };
                this.SentryRadarCanvas.Children.Add(arc);

                var lbl = new TextBlock
                {
                    Text = m + "m",
                    FontSize = 9.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x7D, 0x8B, 0x9D))
                };
                Canvas.SetLeft(lbl, ox + 4);
                Canvas.SetTop(lbl, oy - r - 2);
                this.SentryRadarCanvas.Children.Add(lbl);
            }

            // FOV boundary rays
            foreach (int sign in new[] { -1, 1 })
            {
                this.SentryRadarCanvas.Children.Add(new Line
                {
                    X1 = ox,
                    Y1 = oy,
                    X2 = ox + sign * Math.Sin(halfFovRad) * maxRadius,
                    Y2 = oy - Math.Cos(halfFovRad) * maxRadius,
                    Stroke = cyanBrush,
                    StrokeThickness = 1,
                    Opacity = 0.6
                });
            }

            if (state != null)
            {
                // Tripwire shaded band (MinDepth .. MaxDepth)
                double rMin = maxRadius * (state.MinDepthMeters / maxRangeMeters);
                double rMax = maxRadius * (state.MaxDepthMeters / maxRangeMeters);
                var bandBrush = state.IsArmed
                    ? new SolidColorBrush(Color.FromArgb(0x28, 0x00, 0xE5, 0xFF))
                    : new SolidColorBrush(Color.FromArgb(0x16, 0x7D, 0x8B, 0x9D));
                var band = new Polygon
                {
                    Fill = bandBrush,
                    Stroke = state.IsArmed ? cyanBrush : gridBrush,
                    StrokeThickness = 1
                };
                band.Points.Add(new Point(ox - Math.Sin(halfFovRad) * rMin, oy - Math.Cos(halfFovRad) * rMin));
                band.Points.Add(new Point(ox - Math.Sin(halfFovRad) * rMax, oy - Math.Cos(halfFovRad) * rMax));
                band.Points.Add(new Point(ox + Math.Sin(halfFovRad) * rMax, oy - Math.Cos(halfFovRad) * rMax));
                band.Points.Add(new Point(ox + Math.Sin(halfFovRad) * rMin, oy - Math.Cos(halfFovRad) * rMin));
                this.SentryRadarCanvas.Children.Add(band);

                // Audio bearing cone (amber) when confidence is active
                if (state.AudioConfidence >= 0.35)
                {
                    double aRad = state.AudioSourceAngleDeg * Math.PI / 180.0;
                    double coneHalf = 10.0 * Math.PI / 180.0;
                    var cone = new Polygon
                    {
                        Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xB3, 0x00)),
                        Stroke = amberBrush,
                        StrokeThickness = 1
                    };
                    cone.Points.Add(new Point(ox, oy));
                    cone.Points.Add(new Point(ox + Math.Sin(aRad - coneHalf) * maxRadius, oy - Math.Cos(aRad - coneHalf) * maxRadius));
                    cone.Points.Add(new Point(ox + Math.Sin(aRad + coneHalf) * maxRadius, oy - Math.Cos(aRad + coneHalf) * maxRadius));
                    this.SentryRadarCanvas.Children.Add(cone);
                }

                // Active intrusion blobs
                if (state.ActiveBlobs != null)
                {
                    foreach (var blob in state.ActiveBlobs)
                    {
                        double rad = blob.AngleDeg * Math.PI / 180.0;
                        double dist = maxRadius * Math.Min(1.0, blob.DepthMeters / maxRangeMeters);
                        double bx = ox + Math.Sin(rad) * dist;
                        double by = oy - Math.Cos(rad) * dist;
                        var dot = new Ellipse
                        {
                            Width = 18,
                            Height = 18,
                            Fill = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0x52, 0x52)),
                            Stroke = amberBrush,
                            StrokeThickness = 2
                        };
                        Canvas.SetLeft(dot, bx - 9);
                        Canvas.SetTop(dot, by - 9);
                        this.SentryRadarCanvas.Children.Add(dot);
                    }
                }
            }

            // Sensor origin dot
            var sensorDot = new Ellipse { Width = 10, Height = 10, Fill = cyanBrush };
            Canvas.SetLeft(sensorDot, ox - 5);
            Canvas.SetTop(sensorDot, oy - 5);
            this.SentryRadarCanvas.Children.Add(sensorDot);
        }

        private void RenderArtStage(InteractiveArtState state)
        {
            double w = this.ArtStageCanvas.ActualWidth;
            double h = this.ArtStageCanvas.ActualHeight;
            if (w < 40 || h < 40) return;

            this.ArtStageCanvas.Children.Clear();

            // Subtle stage grid
            var gridBrush = new SolidColorBrush(Color.FromRgb(0x16, 0x1E, 0x28));
            for (int i = 1; i < 6; i++)
            {
                double gx = w * (i / 6.0);
                this.ArtStageCanvas.Children.Add(new Line { X1 = gx, Y1 = 0, X2 = gx, Y2 = h, Stroke = gridBrush, StrokeThickness = 1 });
            }

            if (state == null) return;

            // Player slot silhouettes (up to 6 concurrent PlayerIndex slots)
            double slotWidth = w / 6.0;
            for (int i = 0; i < 6; i++)
            {
                bool active = state.ActivePlayerSlots != null && i < state.ActivePlayerSlots.Length && state.ActivePlayerSlots[i];
                double cx = slotWidth * i + slotWidth * 0.5;
                double cy = h * 0.56;
                var col = PlayerBrushes[i % PlayerBrushes.Length];

                var halo = new Ellipse
                {
                    Width = active ? 68 + state.MotionEnergy * 44 : 26,
                    Height = active ? 130 + state.MotionEnergy * 30 : 26,
                    Fill = active ? col : new SolidColorBrush(Color.FromRgb(0x18, 0x1F, 0x29)),
                    Opacity = active ? 0.25 : 0.4,
                    Stroke = col,
                    StrokeThickness = active ? 2 : 1
                };
                Canvas.SetLeft(halo, cx - halo.Width * 0.5);
                Canvas.SetTop(halo, cy - halo.Height * 0.5);
                this.ArtStageCanvas.Children.Add(halo);

                var tag = new TextBlock
                {
                    Text = "P" + (i + 1),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x5A, 0x67, 0x78))
                };
                Canvas.SetLeft(tag, cx - 7);
                Canvas.SetTop(tag, h - 24);
                this.ArtStageCanvas.Children.Add(tag);
            }

            // Centroid particle burst
            double px = state.CentroidNormX * w;
            double py = state.CentroidNormY * h;
            var trail = new Ellipse
            {
                Width = 14 + state.MotionEnergy * 28,
                Height = 14 + state.MotionEnergy * 28,
                Fill = new SolidColorBrush(Color.FromArgb(0x99, 0x00, 0xE5, 0xFF)),
                Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x00)),
                StrokeThickness = 1.5
            };
            Canvas.SetLeft(trail, px - trail.Width * 0.5);
            Canvas.SetTop(trail, py - trail.Height * 0.5);
            this.particleTrail.Add(trail);
            if (this.particleTrail.Count > 12) this.particleTrail.RemoveAt(0);

            for (int i = 0; i < this.particleTrail.Count; i++)
            {
                this.particleTrail[i].Opacity = (i + 1) / (double)(this.particleTrail.Count + 1);
                this.ArtStageCanvas.Children.Add(this.particleTrail[i]);
            }
        }
    }
}
