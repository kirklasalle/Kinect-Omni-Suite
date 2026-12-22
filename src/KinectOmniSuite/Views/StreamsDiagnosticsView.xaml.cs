using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using KinectOmniSuite.ViewModels;

namespace KinectOmniSuite.Views
{
    public partial class StreamsDiagnosticsView : UserControl
    {
        public StreamsDiagnosticsView()
        {
            this.InitializeComponent();
        }

        private void DepthImage_MouseMove(object sender, MouseEventArgs e)
        {
            var vm = this.DataContext as MainViewModel;
            if (vm == null || vm.DepthBitmap == null) return;

            Image img = null;
            Line hLine = null;
            Line vLine = null;
            FrameworkElement host = sender as FrameworkElement;

            if (sender == this.SplitDepthHost)
            {
                img = this.SplitDepthImage;
                hLine = this.SplitHLine;
                vLine = this.SplitVLine;
            }
            else if (sender == this.SingleDepthHost)
            {
                img = this.SingleDepthImage;
                hLine = this.SingleHLine;
                vLine = this.SingleVLine;
            }
            else if (sender == this.PipDepthHost)
            {
                img = this.PipDepthImage;
            }

            if (img == null || host == null) return;

            Point pos = e.GetPosition(img);
            double w = img.ActualWidth;
            double h = img.ActualHeight;
            if (w <= 0 || h <= 0) return;

            double normX = pos.X / w;
            double normY = pos.Y / h;
            if (normX < 0 || normX > 1 || normY < 0 || normY > 1) return;

            vm.UpdateDepthRuler(normX, normY);

            if (hLine != null && vLine != null)
            {
                Point hostPos = e.GetPosition(host);
                hLine.X1 = 0;
                hLine.X2 = host.ActualWidth;
                hLine.Y1 = hostPos.Y;
                hLine.Y2 = hostPos.Y;
                hLine.Visibility = Visibility.Visible;

                vLine.X1 = hostPos.X;
                vLine.X2 = hostPos.X;
                vLine.Y1 = 0;
                vLine.Y2 = host.ActualHeight;
                vLine.Visibility = Visibility.Visible;
            }
        }

        private void DepthImage_MouseLeave(object sender, MouseEventArgs e)
        {
            this.SplitHLine.Visibility = Visibility.Collapsed;
            this.SplitVLine.Visibility = Visibility.Collapsed;
            this.SingleHLine.Visibility = Visibility.Collapsed;
            this.SingleVLine.Visibility = Visibility.Collapsed;
        }
    }
}
