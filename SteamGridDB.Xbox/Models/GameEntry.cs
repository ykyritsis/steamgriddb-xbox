using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

using SteamGridDB.Xbox.Services;

using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace SteamGridDB.Xbox.Models
{
    public class GameEntry : INotifyPropertyChanged
    {
        private string name;
        private string xboxPlatformId;
        private string externalPlatformId;
        private GamePlatform platform;
        private DateTime addedDate;
        private string imageFileName;
        private string imageFilePath;
        private BitmapImage image;
        private bool hasImage;
        private bool hasBackup;
        private bool hasSteamGridDBMatch;

        public StorageFolder ImageFolder
        {
            get; set;
        }

        /// <summary>
        /// SteamGridDB game ID resolved from the platform ID, used to fetch artwork reliably for every platform.
        /// </summary>
        public int? SteamGridDbGameId
        {
            get; set;
        }

        public string Name
        {
            get => name;
            set
            {
                if (name != value)
                {
                    name = value;
                    OnPropertyChanged();
                }
            }
        }

        public string XboxPlatformId
        {
            get => xboxPlatformId;
            set
            {
                if (xboxPlatformId != value)
                {
                    xboxPlatformId = value;
                    OnPropertyChanged();
                }
            }
        }

        public string ExternalPlatformId
        {
            get => externalPlatformId;
            set
            {
                if (externalPlatformId != value)
                {
                    externalPlatformId = value;
                    OnPropertyChanged();
                }
            }
        }

        public GamePlatform Platform
        {
            get => platform;
            set
            {
                if (platform != value)
                {
                    platform = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(EditButtonVisibility));
                    OnPropertyChanged(nameof(SearchButtonVisibility));
                    OnPropertyChanged(nameof(PlatformLabel));
                    OnPropertyChanged(nameof(RemoveButtonVisibility));
                }
            }
        }

        public DateTime AddedDate
        {
            get => addedDate;
            set
            {
                if (addedDate != value)
                {
                    addedDate = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(AddedDateFormatted));
                }
            }
        }

        public string AddedDateFormatted => AddedDate.ToString();

        public string ImageFileName
        {
            get => imageFileName;
            set
            {
                if (imageFileName != value)
                {
                    imageFileName = value;
                    OnPropertyChanged();
                }
            }
        }

        public string ImageFilePath
        {
            get => imageFilePath;
            set
            {
                if (imageFilePath != value)
                {
                    imageFilePath = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool HasSteamGridDBMatch
        {
            get => hasSteamGridDBMatch;
            set
            {
                if (hasSteamGridDBMatch != value)
                {
                    hasSteamGridDBMatch = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(EditButtonVisibility));
                    OnPropertyChanged(nameof(SearchButtonVisibility));
                }
            }
        }

        // Edit button visible when there is a match
        // Custom games (added in the Xbox app or by the widget) can always be edited: their name is known,
        // so the artwork panel can search by it even without an exact SteamGridDB match
        public Visibility EditButtonVisibility => HasSteamGridDBMatch || GamePlatformHelper.IsCustomLibrary(Platform) ? Visibility.Visible : Visibility.Collapsed;

        // Search button visible when there is no match
        public Visibility SearchButtonVisibility => !HasSteamGridDBMatch && !GamePlatformHelper.IsCustomLibrary(Platform) ? Visibility.Visible : Visibility.Collapsed;

        public bool HasBackup
        {
            get => hasBackup;
            set
            {
                if (hasBackup != value)
                {
                    hasBackup = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(RestoreButtonVisibility));
                    OnPropertyChanged(nameof(ArtworkStatus));
                }
            }
        }

        private bool isCustomised;

        /// <summary>
        /// The player chose this cover. Not the same as HasBackup: a game that had no cover before has nothing to go back to.
        /// </summary>
        public bool IsCustomised
        {
            get => isCustomised;
            set
            {
                if (isCustomised != value)
                {
                    isCustomised = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ArtworkStatus));
                }
            }
        }

        public Visibility RestoreButtonVisibility => HasBackup ? Visibility.Visible : Visibility.Collapsed;

        // Custom games and apps can be taken out of the Xbox app's library from the widget
        public Visibility RemoveButtonVisibility => GamePlatformHelper.IsCustomLibrary(Platform) ? Visibility.Visible : Visibility.Collapsed;

        public BitmapImage Image
        {
            get => image;
            set
            {
                ShowPicture(value);
                HasImage = value != null;
            }
        }

        /// <summary>
        /// Puts the unpacked cover in memory or, with null, takes it out again. The game keeps its cover either way.
        /// </summary>
        public void ShowPicture(BitmapImage picture)
        {
            if (image != picture)
            {
                image = picture;
                OnPropertyChanged(nameof(Image));
            }
        }

        /// <summary>
        /// Whether the game has a cover. Its picture is only in memory (Image) while the row is on screen.
        /// </summary>
        public bool HasImage
        {
            get => hasImage;
            set
            {
                if (hasImage != value)
                {
                    hasImage = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ImageVisibility));
                    OnPropertyChanged(nameof(PlaceholderVisibility));
                    OnPropertyChanged(nameof(ArtworkStatus));
                    OnPropertyChanged(nameof(ProblemLabel));
                }
            }
        }

        /// <summary>
        /// What the Xbox app currently shows for this entry, in plain words.
        /// </summary>
        public string ArtworkStatus
        {
            get
            {
                if (IsMissing || NotShown)
                {
                    return string.Empty;   // ProblemLabel says what matters
                }

                if (IsPendingInXboxApp)
                {
                    // Installed in Steam, but the Xbox app has not listed it yet (it scans Steam when it starts)
                    return !HasImage ? "Not in the Xbox app yet" : "Not in the Xbox app yet - cover ready";
                }

                if (!HasImage)
                {
                    return "No cover yet";
                }

                if (!HasBackup && !IsCustomised)
                {
                    return "Xbox app cover";
                }

                string source = CoverSource;

                return string.IsNullOrEmpty(source) ? "Custom cover" : $"Custom cover from {source}";
            }
        }

        /// <summary>
        /// Store or site the custom cover came from, when this widget fetched it.
        /// </summary>
        /// <summary>
        /// Re-reads the status line after the cover's source has been recorded.
        /// </summary>
        public void NotifyArtworkChanged()
        {
            OnPropertyChanged(nameof(ArtworkStatus));
        }

        public string CoverSource
        {
            get
            {
                return CoverSourceStore.Get(CoverSourceStore.KeyFor(Platform, XboxPlatformId));
            }
        }

        /// <summary>
        /// True for a Steam game that is installed but not in the Xbox app's Steam list yet. Its cover can already be set:
        /// the file is written where the Xbox app will look for it.
        /// </summary>
        public bool IsPendingInXboxApp
        {
            get; set;
        }

        private bool notShown;

        /// <summary>
        /// Installed, but the Xbox app does not show it (its own catalog says so). Fix adds it back.
        /// </summary>
        public bool NotShown
        {
            get => notShown;
            set
            {
                if (notShown != value)
                {
                    notShown = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ArtworkStatus));
                    OnPropertyChanged(nameof(ProblemLabel));
                }
            }
        }

        private bool isMissing;

        /// <summary>The game was uninstalled, or its program is gone: the Xbox app cannot start it any more.</summary>
        public bool IsMissing
        {
            get => isMissing;
            set
            {
                if (isMissing != value)
                {
                    isMissing = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ArtworkStatus));
                    OnPropertyChanged(nameof(ProblemLabel));
                    OnPropertyChanged(nameof(CoverOpacity));
                }
            }
        }

        private bool isDouble;

        /// <summary>Added by hand, while the Xbox app shows the launcher's own entry as well.</summary>
        public bool IsDouble
        {
            get => isDouble;
            set
            {
                if (isDouble != value)
                {
                    isDouble = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ProblemLabel));
                }
            }
        }

        /// <summary>What the Xbox app calls a launcher's game, as "steam:730"; null for what was added by hand.</summary>
        public string StoreId { get; set; }

        public string EditLabel => $"Edit {Name}";

        /// <summary>The Xbox app does not know this game yet, so there is nowhere to put a cover.</summary>
        public Visibility CoverButtonVisibility => ImageFolder != null || GamePlatformHelper.IsCustomLibrary(Platform) ? Visibility.Visible : Visibility.Collapsed;

        public bool HasProblem => IsDouble || IsMissing || NotShown || IsPendingInXboxApp || !HasImage;

        /// <summary>After the store's name in the list: what is wrong with this game, or nothing.</summary>
        public string ProblemLabel => !HasProblem ? string.Empty
            : "  \u2022  " + (IsDouble ? "Double" : IsMissing ? "Not installed" : NotShown || IsPendingInXboxApp ? "Not in the Xbox app" : "No cover");

        public string PlaceholderGlyph => Platform == GamePlatform.App ? "\uE71D" : "\uE7FC";

        public double CoverOpacity => IsMissing ? 0.35 : 1;

        private string optiLabel = string.Empty;

        /// <summary>
        /// Shown after the cover status when OptiHelper has put OptiScaler in the game; empty otherwise.
        /// </summary>
        public string OptiLabel
        {
            get => optiLabel;
            set
            {
                if (optiLabel != value)
                {
                    optiLabel = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// Short store name shown on the row.
        /// </summary>
        public string PlatformLabel
        {
            get
            {
                switch (Platform)
                {
                    case GamePlatform.Ubisoft:
                        return "Ubisoft";
                    case GamePlatform.BattleNet:
                        return "Battle.net";
                    case GamePlatform.Custom:
                        return "Added by you";
                    default:
                        return Platform.ToString();
                }
            }
        }

        public Visibility ImageVisibility => HasImage ? Visibility.Visible : Visibility.Collapsed;
        public Visibility PlaceholderVisibility => HasImage ? Visibility.Collapsed : Visibility.Visible;

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
