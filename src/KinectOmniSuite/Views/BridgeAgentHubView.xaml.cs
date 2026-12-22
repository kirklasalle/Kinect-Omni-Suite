using System.Windows;
using System.Windows.Controls;

namespace KinectOmniSuite.Views
{
    public partial class BridgeAgentHubView : UserControl
    {
        public BridgeAgentHubView()
        {
            this.InitializeComponent();
        }

        private void MinimizeToTray_Click(object sender, RoutedEventArgs e)
        {
            var win = Window.GetWindow(this) as MainWindow;
            win?.MinimizeToTray();
        }
    }
}
