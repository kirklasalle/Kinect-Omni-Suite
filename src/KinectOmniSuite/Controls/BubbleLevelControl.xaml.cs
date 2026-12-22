using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KinectOmniSuite.Controls
{
    public partial class BubbleLevelControl : UserControl
    {
        public static readonly DependencyProperty PitchDegreesProperty = DependencyProperty.Register(
            "PitchDegrees", typeof(double), typeof(BubbleLevelControl), new PropertyMetadata(0.0, OnOrientationChanged));

        public static readonly DependencyProperty RollDegreesProperty = DependencyProperty.Register(
            "RollDegrees", typeof(double), typeof(BubbleLevelControl), new PropertyMetadata(0.0, OnOrientationChanged));

        public BubbleLevelControl()
        {
            this.InitializeComponent();
        }

        public double PitchDegrees
        {
            get { return (double)this.GetValue(PitchDegreesProperty); }
            set { this.SetValue(PitchDegreesProperty, value); }
        }

        public double RollDegrees
        {
            get { return (double)this.GetValue(RollDegreesProperty); }
            set { this.SetValue(RollDegreesProperty, value); }
        }

        private static void OnOrientationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((BubbleLevelControl)d).UpdateBubble();
        }

        private void UpdateBubble()
        {
            const double center = 41.0;
            const double maxRadius = 31.0;
            const double bubbleHalf = 6.0;

            double dx = Math.Max(-1.0, Math.Min(1.0, this.RollDegrees / 30.0)) * maxRadius;
            double dy = Math.Max(-1.0, Math.Min(1.0, -this.PitchDegrees / 30.0)) * maxRadius;

            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist > maxRadius)
            {
                dx = dx * maxRadius / dist;
                dy = dy * maxRadius / dist;
            }

            Canvas.SetLeft(this.BubbleDot, center + dx - bubbleHalf);
            Canvas.SetTop(this.BubbleDot, center + dy - bubbleHalf);

            bool offLevel = Math.Abs(this.RollDegrees) > 8.0;
            this.BubbleDot.Fill = offLevel
                ? (Brush)this.FindResource("AccentAmberBrush")
                : (Brush)this.FindResource("AccentCyanBrush");

            this.PitchText.Text = string.Format("{0:+0.0;-0.0;0.0}°", this.PitchDegrees);
            this.RollText.Text = string.Format("{0:+0.0;-0.0;0.0}°", this.RollDegrees);
        }
    }
}
