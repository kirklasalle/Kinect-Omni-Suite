using System.ComponentModel;
using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using KinectOmniSuite.ViewModels;

namespace KinectOmniSuite
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel viewModel;
        private readonly NotifyIcon trayIcon;
        private bool forceExit;

        public MainWindow()
        {
            this.InitializeComponent();
            this.viewModel = new MainViewModel();
            this.DataContext = this.viewModel;
            this.viewModel.PropertyChanged += this.OnViewModelPropertyChanged;
            this.UpdateWorkspaceVisibility();

            this.trayIcon = new NotifyIcon
            {
                Icon = SystemIcons.Application,
                Text = "Kinect Omni-Suite (v1.5.0)",
                Visible = false
            };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Restore Cockpit", null, (s, e) => this.RestoreFromTray());
            menu.Items.Add("Toggle Bridge", null, (s, e) => this.Dispatcher.Invoke(() => this.viewModel.ToggleBridge()));
            menu.Items.Add("Exit", null, (s, e) => { this.forceExit = true; this.Close(); });
            this.trayIcon.ContextMenuStrip = menu;
            this.trayIcon.DoubleClick += (s, e) => this.RestoreFromTray();
        }

        public void MinimizeToTray()
        {
            this.Hide();
            this.trayIcon.Visible = true;
            this.trayIcon.ShowBalloonTip(2000, "Kinect Omni-Suite", "Running in background daemon mode. Double-click to restore.", ToolTipIcon.Info);
        }

        public void RestoreFromTray()
        {
            this.Show();
            this.WindowState = WindowState.Normal;
            this.Activate();
            this.trayIcon.Visible = false;
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedWorkspaceIndex) ||
                e.PropertyName == nameof(MainViewModel.IsStreamsWorkspace))
            {
                this.UpdateWorkspaceVisibility();
            }
        }

        private void UpdateWorkspaceVisibility()
        {
            int idx = this.viewModel.SelectedWorkspaceIndex;
            this.StreamsView.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
            this.BodyView.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
            this.FusionView.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
            this.MatteView.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
            this.AudioView.Visibility = idx == 5 ? Visibility.Visible : Visibility.Collapsed;
            this.TouchView.Visibility = idx == 6 ? Visibility.Visible : Visibility.Collapsed;
            this.AppliedModesView.Visibility = idx == 7 ? Visibility.Visible : Visibility.Collapsed;
            this.BridgeView.Visibility = idx == 8 ? Visibility.Visible : Visibility.Collapsed;
            this.UpscaleView.Visibility = idx == 9 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!this.forceExit && this.trayIcon.Visible)
            {
                this.trayIcon.Visible = false;
            }
            this.trayIcon.Dispose();
            this.viewModel.Dispose();
        }
    }
}
