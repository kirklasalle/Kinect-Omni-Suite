using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KinectCore.Models;
using KinectOmniSuite.ViewModels;

namespace KinectOmniSuite.Views
{
    public partial class TouchlessAdaptiveView : UserControl
    {
        private bool wired;
        private bool wasGripped;
        private Button hoveredTile;

        public TouchlessAdaptiveView()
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
            vm.InteractionTelemetryUpdated += this.OnUpdated;
        }

        private void OnUpdated(object sender, InteractionTelemetryData d)
        {
            if (d == null) return;
            string zName = d.Zone == AdaptiveZoneState.FarAttract ? "FAR ATTRACT"
                : d.Zone == AdaptiveZoneState.NearTouch ? "NEAR TOUCH"
                : "MID GESTURE";
            this.ZoneText.Text = string.Format("{0} ({1:0.00} m)", zName, d.PrimaryDistanceMeters);
            this.HandStatusText.Text = d.HasHandPointer
                ? string.Format("CURSOR: ({0:0.00}, {1:0.00}) | GRIP: {2}", d.HandX, d.HandY, d.IsGripped ? "CLOSED" : "OPEN")
                : "CURSOR: NO TRACKED HAND (0.85–3.0 m)";
            this.SunlightBanner.Visibility = d.VoiceOnlySunlightFallback ? Visibility.Visible : Visibility.Collapsed;

            // Morph tile spacing & scale dynamically based on distance zone!
            double fontSize = d.Zone == AdaptiveZoneState.FarAttract ? 22 : d.Zone == AdaptiveZoneState.NearTouch ? 13 : 16;
            double margin = d.Zone == AdaptiveZoneState.FarAttract ? 16 : 8;
            foreach (var child in this.TileGrid.Children)
            {
                if (child is Button b)
                {
                    b.FontSize = fontSize;
                    b.Margin = new Thickness(margin);
                }
            }

            double w = this.CursorCanvas.ActualWidth;
            double h = this.CursorCanvas.ActualHeight;
            if (w > 10 && h > 10)
            {
                double cx = d.HandX * w;
                double cy = d.HandY * h;
                double size = d.IsGripped ? 28 : 42;
                this.HandCursor.Width = size;
                this.HandCursor.Height = size;
                this.HandCursor.Stroke = d.IsGripped ? (Brush)this.FindResource("AccentAmberBrush") : (Brush)this.FindResource("AccentCyanBrush");
                Canvas.SetLeft(this.HandCursor, cx - size * 0.5);
                Canvas.SetTop(this.HandCursor, cy - size * 0.5);
                this.HandCursor.Visibility = d.HasHandPointer ? Visibility.Visible : Visibility.Collapsed;

                // Highlight hovered command tile & trigger Command on Open -> Grip transition!
                Button hit = null;
                if (d.HasHandPointer)
                {
                    var cursorPt = new Point(cx, cy);
                    foreach (var child in this.TileGrid.Children)
                    {
                        if (child is Button btn)
                        {
                            Point tl = btn.TranslatePoint(new Point(0, 0), this.CursorCanvas);
                            Rect r = new Rect(tl, new Size(btn.ActualWidth, btn.ActualHeight));
                            if (r.Contains(cursorPt))
                            {
                                hit = btn;
                                break;
                            }
                        }
                    }
                }

                if (hit != this.hoveredTile)
                {
                    if (this.hoveredTile != null) this.hoveredTile.ClearValue(Button.BorderBrushProperty);
                    this.hoveredTile = hit;
                    if (this.hoveredTile != null) this.hoveredTile.BorderBrush = (Brush)this.FindResource("StatusLockedBrush");
                }

                if (d.IsGripped && !this.wasGripped && hit != null && hit.Command != null && hit.Command.CanExecute(hit.CommandParameter))
                {
                    hit.Command.Execute(hit.CommandParameter);
                }
                this.wasGripped = d.IsGripped;
            }
        }
    }
}
