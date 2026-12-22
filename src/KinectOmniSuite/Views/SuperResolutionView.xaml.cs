using System.Windows;
using System.Windows.Controls;
using KinectOmniSuite.ViewModels;
using Microsoft.Win32;

namespace KinectOmniSuite.Views
{
    public partial class SuperResolutionView : UserControl
    {
        public SuperResolutionView()
        {
            this.InitializeComponent();
        }

        private void BrowseFile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Kinect Video or PNG Frame",
                Filter = "Media Files|*.mp4;*.avi;*.mkv;*.png;*.jpg|All Files|*.*"
            };
            if (dlg.ShowDialog() == true && this.DataContext is MainViewModel vm)
            {
                vm.UpscaleInputPath = dlg.FileName;
            }
        }

        private void BrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Select PNG Frame Sequence Folder" })
            {
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && this.DataContext is MainViewModel vm)
                {
                    vm.UpscaleInputPath = dlg.SelectedPath;
                }
            }
        }
    }
}
