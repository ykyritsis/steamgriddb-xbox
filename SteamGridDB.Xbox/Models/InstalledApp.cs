using System.ComponentModel;

using Windows.UI.Xaml;
using Windows.UI.Xaml.Media.Imaging;

namespace SteamGridDB.Xbox.Models
{
    /// <summary>An app on this device that can go on the Xbox app's Apps tab.</summary>
    public class InstalledApp : INotifyPropertyChanged
    {
        private bool isTicked;

        public event PropertyChangedEventHandler PropertyChanged;

        public string Name { get; set; }

        /// <summary>What Windows calls it: an app user model ID.</summary>
        public string Id { get; set; }

        /// <summary>Empty for a Store app, which has no program of its own to start.</summary>
        public string Program { get; set; }

        public string Arguments { get; set; }

        public string IconPath { get; set; }

        public BitmapImage Icon { get; set; }

        public bool IsTicked
        {
            get => isTicked;
            set
            {
                isTicked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TickVisibility)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
            }
        }

        public Visibility TickVisibility => isTicked ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>For a screen reader.</summary>
        public string Label => isTicked ? Name + ", chosen" : Name;
    }
}
