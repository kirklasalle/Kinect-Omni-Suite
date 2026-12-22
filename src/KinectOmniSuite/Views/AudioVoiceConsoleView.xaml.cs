using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using KinectCore.Models;
using KinectOmniSuite.ViewModels;

namespace KinectOmniSuite.Views
{
    public partial class AudioVoiceConsoleView : UserControl
    {
        private bool wired;
        private AudioTelemetryData latest;

        public AudioVoiceConsoleView()
        {
            this.InitializeComponent();
            this.DataContextChanged += (s, e) => this.TryWire();
            this.Loaded += (s, e) => this.TryWire();
        }

        private void TryWire()
        {
            var vm = this.DataContext as MainViewModel;
            if (vm == null || this.wired) return;
            this.wired = true;
            vm.AudioTelemetryUpdated += (s, d) =>
            {
                this.latest = d;
                this.DrawRadar(d);
                this.DrawWaveform(d);
            };
        }

        private void DrawRadar(AudioTelemetryData d)
        {
            if (d == null) return;
            this.RadarReadout.Text = string.Format("BEAM: {0:+0.0;-0.0;0.0}°  |  SRC: {1:+0.0;-0.0;0.0}°  |  CONF: {2:0.00}", d.BeamAngleDeg, d.SourceAngleDeg, d.SourceConfidence);
            this.RadarCanvas.Children.Clear();
            double w = this.RadarCanvas.ActualWidth;
            double h = this.RadarCanvas.ActualHeight;
            if (w < 40 || h < 40) return;

            double cx = w * 0.5;
            double cy = h - 22;
            double r = Math.Min(w * 0.44, h - 42);

            var gridBrush = new SolidColorBrush(Color.FromRgb(0x25, 0x30, 0x3F));
            var cyan = (Brush)this.FindResource("AccentCyanBrush");
            var amber = (Brush)this.FindResource("AccentAmberBrush");

            // Range arcs
            foreach (double frac in new double[] { 0.35, 0.68, 1.0 })
            {
                double rr = r * frac;
                var arc = new Path
                {
                    Stroke = gridBrush,
                    StrokeThickness = 1,
                    Data = BuildArcGeometry(cx, cy, rr, -55, 55)
                };
                this.RadarCanvas.Children.Add(arc);
            }

            // Degree spokes
            foreach (double deg in new double[] { -50, -25, 0, 25, 50 })
            {
                double rad = (deg - 90) * Math.PI / 180.0;
                this.RadarCanvas.Children.Add(new Line
                {
                    X1 = cx, Y1 = cy,
                    X2 = cx + Math.Cos(rad) * r,
                    Y2 = cy + Math.Sin(rad) * r,
                    Stroke = gridBrush, StrokeThickness = 1,
                    StrokeDashArray = deg == 0 ? null : new DoubleCollection { 3, 3 }
                });
                var lbl = new TextBlock
                {
                    Text = string.Format("{0:+0;-0;0}°", deg),
                    FontFamily = (FontFamily)this.FindResource("MonoFont"),
                    FontSize = 9.5,
                    Foreground = (Brush)this.FindResource("TextMutedBrush")
                };
                Canvas.SetLeft(lbl, cx + Math.Cos(rad) * (r + 14) - 12);
                Canvas.SetTop(lbl, cy + Math.Sin(rad) * (r + 14) - 7);
                this.RadarCanvas.Children.Add(lbl);
            }

            // Confidence wedge around source angle
            double coneHalf = Math.Max(4.0, (1.0 - d.SourceConfidence) * 20.0 + 4.0);
            var wedge = new Path
            {
                Fill = new SolidColorBrush(Color.FromArgb(0x38, 0x00, 0xE5, 0xFF)),
                Stroke = cyan,
                StrokeThickness = 1,
                Data = BuildSectorGeometry(cx, cy, r * 0.96, d.SourceAngleDeg - coneHalf, d.SourceAngleDeg + coneHalf)
            };
            this.RadarCanvas.Children.Add(wedge);

            // Beam needle
            double beamRad = (d.BeamAngleDeg - 90) * Math.PI / 180.0;
            this.RadarCanvas.Children.Add(new Line
            {
                X1 = cx, Y1 = cy,
                X2 = cx + Math.Cos(beamRad) * r,
                Y2 = cy + Math.Sin(beamRad) * r,
                Stroke = d.VadActive ? amber : cyan,
                StrokeThickness = 2.5
            });

            // Kinect mic bar origin
            this.RadarCanvas.Children.Add(new Rectangle
            {
                Width = 64, Height = 8, Fill = cyan, RadiusX = 3, RadiusY = 3
            });
            Canvas.SetLeft(this.RadarCanvas.Children[this.RadarCanvas.Children.Count - 1], cx - 32);
            Canvas.SetTop(this.RadarCanvas.Children[this.RadarCanvas.Children.Count - 1], cy - 4);
        }

        private void DrawWaveform(AudioTelemetryData d)
        {
            if (d == null || d.WaveformSamples == null) return;
            this.VadText.Text = d.VadActive ? "VAD: SPEECH DETECTED" : "VAD: IDLE";
            this.VadText.Foreground = d.VadActive ? (Brush)this.FindResource("AccentAmberBrush") : (Brush)this.FindResource("TextMutedBrush");

            this.WaveCanvas.Children.Clear();
            double w = this.WaveCanvas.ActualWidth;
            double h = this.WaveCanvas.ActualHeight;
            if (w < 20 || h < 20) return;

            double midY = h * 0.5;
            this.WaveCanvas.Children.Add(new Line
            {
                X1 = 0, X2 = w, Y1 = midY, Y2 = midY,
                Stroke = new SolidColorBrush(Color.FromRgb(0x25, 0x30, 0x3F)), StrokeThickness = 1
            });

            var poly = new Polyline
            {
                Stroke = d.VadActive ? (Brush)this.FindResource("AccentAmberBrush") : (Brush)this.FindResource("AccentCyanBrush"),
                StrokeThickness = 1.8
            };
            double stepX = w / Math.Max(1, d.WaveformSamples.Length - 1);
            for (int i = 0; i < d.WaveformSamples.Length; i++)
            {
                poly.Points.Add(new Point(i * stepX, midY - d.WaveformSamples[i] * (h * 0.44)));
            }
            this.WaveCanvas.Children.Add(poly);
        }

        private static Geometry BuildArcGeometry(double cx, double cy, double r, double startDeg, double endDeg)
        {
            double s = (startDeg - 90) * Math.PI / 180.0;
            double e = (endDeg - 90) * Math.PI / 180.0;
            var p1 = new Point(cx + Math.Cos(s) * r, cy + Math.Sin(s) * r);
            var p2 = new Point(cx + Math.Cos(e) * r, cy + Math.Sin(e) * r);
            var fig = new PathFigure { StartPoint = p1, IsClosed = false };
            fig.Segments.Add(new ArcSegment(p2, new Size(r, r), 0, false, SweepDirection.Clockwise, true));
            return new PathGeometry { Figures = { fig } };
        }

        private static Geometry BuildSectorGeometry(double cx, double cy, double r, double startDeg, double endDeg)
        {
            double s = (startDeg - 90) * Math.PI / 180.0;
            double e = (endDeg - 90) * Math.PI / 180.0;
            var p1 = new Point(cx + Math.Cos(s) * r, cy + Math.Sin(s) * r);
            var p2 = new Point(cx + Math.Cos(e) * r, cy + Math.Sin(e) * r);
            var fig = new PathFigure { StartPoint = new Point(cx, cy), IsClosed = true };
            fig.Segments.Add(new LineSegment(p1, true));
            fig.Segments.Add(new ArcSegment(p2, new Size(r, r), 0, false, SweepDirection.Clockwise, true));
            return new PathGeometry { Figures = { fig } };
        }

        private void RadarCanvas_SizeChanged(object sender, SizeChangedEventArgs e) { this.DrawRadar(this.latest); }
        private void WaveCanvas_SizeChanged(object sender, SizeChangedEventArgs e) { this.DrawWaveform(this.latest); }
    }
}
