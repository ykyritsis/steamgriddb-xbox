using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Gaming.XboxGameBar;

using Windows.Data.Json;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Search;
using Windows.Storage.Streams;
using Windows.UI.Core;
using Windows.UI.ViewManagement.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Windows.Web.Http;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.SteamGridDB.Models;
using SteamGridDB.Xbox.Services.Steam;
using SteamGridDB.Xbox.Services.Stores;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    /// <summary>
    /// Primary widget page that loads and displays Xbox app third-party games.
    /// </summary>
    /// <remarks>
    /// All work runs on the UI thread's synchronisation context (awaits resume there), so UI elements and the
    /// static caches below can be used directly without dispatching.
    /// </remarks>
    public sealed partial class PrimaryWidget : Page, INotifyPropertyChanged
    {
        public ObservableCollection<GameEntry> GameEntries
        {
            get; set;
        }

        /// <summary>
        /// The entries shown for the selected tab (games or apps). GameEntries stays the full list used by all operations.
        /// </summary>
        public ObservableCollection<GameEntry> DisplayedEntries
        {
            get; set;
        }

        private enum LibraryTab
        {
            Games,
            Apps,
            AddGames
        }

        private LibraryTab selectedTab = AppSettings.ShowAppsTab ? LibraryTab.Apps : LibraryTab.Games;

        private bool ShowingApps => selectedTab == LibraryTab.Apps;

        private XboxGameBarWidget gameBarWidget;

        /// <summary>
        /// Titles of the games the Xbox app listed at the last load, so the Add games tab does not offer them again.
        /// </summary>
        internal List<string> ListedTitles { get; private set; } = new List<string>();

        internal static readonly string ThirdPartyLibrariesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            @"AppData\Local\Packages\Microsoft.GamingApp_8wekyb3d8bbwe\LocalState\ThirdPartyLibraries");

        private const string unknownName = "Unknown";

        private const string imageExtension = ".png";

        private const string backupImageExtension = ".bak";

        private const string newImageExtension = ".new";

        private const string manifestFileExtension = ".manifest";

        private const string steamGridDbSource = "SteamGridDB";

        private const int nameLookupConcurrency = 4;

        private const int fixLibraryConcurrency = 3;

        private const int thumbnailDecodeSize = 80;

        private const int manifestReadAttempts = 3;

        private const string restartHint = "press Refresh Xbox app to show it";

        private static Dictionary<string, string> ubisoftGameLookupCache = null;

        private static readonly ConcurrentDictionary<string, string> gogNameCache = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly ConcurrentDictionary<string, string> epicNameCache = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly HttpClient sharedHttpClient = new HttpClient();

        private Button lastFocusedButton;

        // Set while the library is loading or a bulk operation runs, so they cannot overlap
        private bool busy;

        // False until the constructor has finished: XAML events fire during InitializeComponent, before the named controls are set
        private bool pageReady;

        /// <summary>Whether something is running that an update must not cut off.</summary>
        internal bool IsWorking => IsBusy;

        /// <summary>Whether the player is picking a cover, which moving to another tab would interrupt.</summary>
        internal bool IsInTheMiddle => GridSelectionPanel.Visibility == Visibility.Visible || GameSearchPanel.Visibility == Visibility.Visible;

        private bool IsBusy
        {
            get => busy;
            set
            {
                busy = value;

                ShowNote();
                ShowCard();
            }
        }

        // Results and progress show in a bar at the bottom and leave again by themselves
        private readonly DispatcherTimer noteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };

        private void StartNotes()
        {
            StatusText.RegisterPropertyChangedCallback(TextBlock.TextProperty, (s, p) => ShowNote());
            noteTimer.Tick += (s, e) =>
            {
                noteTimer.Stop();
                NoteBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            };
            TopCard.ShowOnly();
            ShowCard();
        }

        private void ShowNote()
        {
            NoteRing.IsActive = busy;
            NoteRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            NoteBar.Visibility = string.IsNullOrEmpty(StatusText.Text) ? Visibility.Collapsed : Visibility.Visible;
            noteTimer.Stop();
            noteTimer.Start();
        }

        private Windows.UI.Xaml.Media.Imaging.BitmapImage xboxLogo;

        /// <summary>The card at the top: how many games there are, and whether the Xbox app shows them as they are now.</summary>
        private void ShowCard()
        {
            int games = GameEntries.Count(g => g.Platform != GamePlatform.App);
            int bare = GameEntries.Count(g => g.Platform != GamePlatform.App && g.PlaceholderVisibility == Visibility.Visible);

            if (xboxLogo == null)
            {
                xboxLogo = StreamLink.XboxLogo();
            }

            TopCard.SetLeft("Your games", games == 0 && busy ? "Looking" : bare > 0 ? $"{bare} without a cover" : games == 0 ? "None yet" : $"{games} with a cover",
                games == 0 ? "Outline" : bare > 0 ? "Amber" : "Accent", null, "\uE8F1");
            TopCard.SetRight("Xbox app", artworkChangedSinceXboxRestart ? "Refresh to show changes" : games == 0 && busy ? "Looking" : "Up to date",
                artworkChangedSinceXboxRestart ? "Amber" : games == 0 ? "Outline" : "Accent", xboxLogo, "\uE990");
            TopCard.Show(busy ? LinkLook.Trying : artworkChangedSinceXboxRestart ? LinkLook.Waiting : games == 0 ? LinkLook.Idle : LinkLook.On);
        }

        // Incremented every time the artwork panel opens or closes, so late results from a previous game are discarded
        private int gridPanelRequestId;

        // Watches the Xbox app's manifests so newly detected games appear without a manual refresh
        private StorageFileQueryResult manifestQuery;

        private StorageFileQueryResult appsManifestQuery;

        private TypedEventHandler<IStorageQueryResultBase, object> manifestsChanged;

        private DispatcherTimer manifestDebounceTimer;

        private string loadedManifestSignature;

        private bool manifestReloadPending;

        private GameEntry currentSelectedGame;

        public GameEntry CurrentSelectedGame
        {
            get => currentSelectedGame;
            set
            {
                if (currentSelectedGame != value)
                {
                    currentSelectedGame = value;
                    var _ = ShowPictureAsync(value);
                    OnPropertyChanged(nameof(CurrentSelectedGame));
                }
            }
        }

        private string gridPanelHeaderText;

        public string GridPanelHeaderText
        {
            get => gridPanelHeaderText;
            set
            {
                if (gridPanelHeaderText != value)
                {
                    gridPanelHeaderText = value;
                    OnPropertyChanged(nameof(GridPanelHeaderText));
                }
            }
        }

        private string searchPanelHeaderText;

        public string SearchPanelHeaderText
        {
            get => searchPanelHeaderText;
            set
            {
                if (searchPanelHeaderText != value)
                {
                    searchPanelHeaderText = value;
                    OnPropertyChanged(nameof(SearchPanelHeaderText));
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public PrimaryWidget()
        {
            GameEntries = new ObservableCollection<GameEntry>();
            DisplayedEntries = new ObservableCollection<GameEntry>();
            InitializeComponent();
            StartNotes();

            // Restore the sort choice from last time (the change handler saves it again, which is harmless)
            SortBox.SelectedIndex = Math.Max(0, Math.Min(2, AppSettings.LibrarySort));

            // The sort box fires its change event while InitializeComponent runs, before the tab controls exist
            pageReady = true;
            AddGames.CountChanged += AddGames_CountChanged;
            Loaded += PrimaryWidget_Loaded;
            Unloaded += (s, e) => StopWatching();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            gameBarWidget = e.Parameter as XboxGameBarWidget;

            if (gameBarWidget != null)
            {
                gameBarWidget.VisibleChanged += GameBarWidget_VisibleChanged;
            }
        }

        // Game Bar keeps the widget loaded while it is hidden, so look for new games when it comes back
        private async void GameBarWidget_VisibleChanged(XboxGameBarWidget sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
            {
                if (sender.Visible && !IsBusy)
                {
                    await AddGames.RescanIfStaleAsync();
                    await CheckCoversWhenShownAsync();
                }
            });
        }

        /// <summary>
        /// Reserves the Xbox app's library for a change by the Add games tab. False while something else is running.
        /// </summary>
        internal bool TryBeginLibraryChange()
        {
            if (IsBusy)
            {
                return false;
            }

            IsBusy = true;

            return true;
        }

        internal void EndLibraryChange()
        {
            IsBusy = false;

            // Show the added games on the Games tab too
            manifestReloadPending = true;
            ReloadIfPending();
        }

        private async void PrimaryWidget_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshDisplayedEntries();

            try
            {
                await LoadGameEntriesAsync();
            }
            catch (Exception ex)
            {
                // An unexpected error must not take the whole widget down: say what happened and keep the page usable
                IsBusy = false;
                StatusText.Text = "Could not load your library: " + ex.Message + ". Press Refresh to try again.";
                System.Diagnostics.Debug.WriteLine(ex.ToString());
            }

            // Set default focus to Fix my library button for controller navigation
            FixLibraryButton.Focus(FocusState.Programmatic);
        }

        private void GamesTab_Click(object sender, RoutedEventArgs e)
        {
            SelectTab(LibraryTab.Games);
        }

        private void AppsTab_Click(object sender, RoutedEventArgs e)
        {
            SelectTab(LibraryTab.Apps);
        }

        private async void AddGamesTab_Click(object sender, RoutedEventArgs e)
        {
            SelectTab(LibraryTab.AddGames);

            if (!IsBusy)
            {
                await AddGames.RescanIfStaleAsync();
            }
        }

        private async void AddGamesButton_Click(object sender, RoutedEventArgs e)
        {
            await AddGames.AddAsync();
        }

        internal void UpdateAddButton(bool enabled, string text)
        {
            AddGamesButton.IsEnabled = enabled;
            AddGamesButtonText.Text = text;
        }

        /// <summary>
        /// The Games tab's entry for a custom game; null when it is not listed there.
        /// </summary>
        internal GameEntry FindCustomGame(string id)
        {
            return GameEntries.FirstOrDefault(g => g.Platform == GamePlatform.Custom && string.Equals(g.XboxPlatformId, id, StringComparison.OrdinalIgnoreCase));
        }

        private void AddGames_CountChanged(int count)
        {
            AddGamesTabText.Text = count > 0 ? $"Add games ({count})" : "Add games";
        }

        private void SelectTab(LibraryTab tab)
        {
            selectedTab = tab;

            if (tab != LibraryTab.AddGames)
            {
                AppSettings.ShowAppsTab = ShowingApps;
            }

            bool adding = tab == LibraryTab.AddGames;
            AddGames.Visibility = adding ? Visibility.Visible : Visibility.Collapsed;
            LibraryListPanel.Visibility = adding ? Visibility.Collapsed : Visibility.Visible;
            FilterPanel.Visibility = LibraryListPanel.Visibility;
            FixLibraryButton.Visibility = LibraryListPanel.Visibility;
            AddGamesButton.Visibility = AddGames.Visibility;
            HubPage.Current?.ShowHints();

            if (adding)
            {
                var _ = ShowPicturesAsync(AddGames.AddedGames);
            }

            RefreshDisplayedEntries();
        }

        /// <summary>
        /// Fills the visible list for the selected tab and updates the tab labels and empty-tab message.
        /// </summary>
        private void RefreshDisplayedEntries()
        {
            DisplayedEntries.Clear();

            IEnumerable<GameEntry> items = GameEntries.Where(g => (g.Platform == GamePlatform.App) == ShowingApps);
            string filter = SearchGamesBox?.Text?.Trim() ?? string.Empty;

            if (filter.Length > 0)
            {
                items = items.Where(g => g.Name != null && g.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            if (listFilter.Length > 0)
            {
                items = items.Where(g => Matches(g, listFilter));
            }

            int sortIndex = SortBox?.SelectedIndex ?? 0;

            if (sortIndex == 1)
            {
                items = items.OrderBy(g => g.PlatformLabel).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase);
            }
            else if (sortIndex == 2)
            {
                items = items.OrderBy(g => g.PlaceholderVisibility == Visibility.Visible ? 0 : 1).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                items = items.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase);
            }

            foreach (GameEntry entry in items)
            {
                DisplayedEntries.Add(entry);
            }

            int appCount = GameEntries.Count(g => g.Platform == GamePlatform.App);
            int gameCount = GameEntries.Count - appCount;

            GamesTabText.Text = gameCount > 0 ? $"Games ({gameCount})" : "Games";
            AppsTabText.Text = appCount > 0 ? $"Apps ({appCount})" : "Apps";

            ShowCard();
            StyleTab(GamesTabButton, selectedTab == LibraryTab.Games);
            StyleTab(AppsTabButton, ShowingApps);
            StyleTab(AddGamesTabButton, selectedTab == LibraryTab.AddGames);

            // Only explain an empty tab once the library has actually loaded
            bool listShown = GameEntriesListView.Visibility == Visibility.Visible && !IsBusy;

            EmptyTabText.Text = filter.Length > 0
                ? $"No games match \"{filter}\"."
                : listFilter.Length > 0
                ? "Nothing here matches this filter."
                : ShowingApps
                    ? "No custom apps yet. Add apps in the Xbox app's Apps tab with the + button, and they will show up here so you can change their icons."
                    : "No games found.";
            EmptyTabText.Visibility = listShown && DisplayedEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void StyleTab(Button tab, bool selected)
        {
            tab.Foreground = Palette.Get(selected ? "White" : "Muted");
            tab.Background = Palette.Get(selected ? "Pill" : "Clear");
        }

        /// <summary>
        /// Creates a SteamGridDB client, or returns null when no API key has been configured.
        /// </summary>
        private static SteamGridDbClient CreateSteamGridDbClient()
        {
            string apiKey = AppSettings.SteamGridDbApiKey;

            return string.IsNullOrEmpty(apiKey) ? null : new SteamGridDbClient(apiKey);
        }

        private async void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            // Forget cached EA names so games installed since the last load are found
            eaGameNamesTask = null;
            await EaNameCache.ClearAsync();

            await LoadGameEntriesAsync();
        }

        internal ContentDialog CreateDialog(string title, object content, string primaryButtonText, string secondaryButtonText = "")
        {
            ContentDialog dialog = new ContentDialog
            {
                Title = title,
                Content = content,
                PrimaryButtonText = primaryButtonText,
                SecondaryButtonText = secondaryButtonText,
                CloseButtonText = "Cancel",
                RequestedTheme = ElementTheme.Dark,
                Style = Palette.Style("DarkContentDialogStyle"),
                PrimaryButtonStyle = Palette.Style("GreenButton"),
                SecondaryButtonStyle = Palette.Style("ContentDialogButtonStyle"),
                CloseButtonStyle = Palette.Style("ContentDialogButtonStyle")
            };

            // Set XamlRoot for proper dialog display
            if (Windows.Foundation.Metadata.ApiInformation.IsApiContractPresent("Windows.Foundation.UniversalApiContract", 8))
            {
                dialog.XamlRoot = HubPage.Current?.XamlRoot ?? Content.XamlRoot;   // this page may not be on screen yet
            }

            return dialog;
        }

        /// <summary>
        /// Loads an image file into memory so the file is not kept open (an open stream stops the Xbox app from updating it).
        /// </summary>
        private static async Task<BitmapImage> LoadBitmapAsync(StorageFile file)
        {
            string cached = await ThumbnailCache.PathForAsync(file);
            InMemoryRandomAccessStream small = await ThumbnailCache.ReadAsync(cached);

            if (small == null)
            {
                small = await ShrinkAsync(await ToStreamAsync(await FileIO.ReadBufferAsync(file)));
                await ThumbnailCache.SaveAsync(cached, small);

                // The garbage collector does not see how big the unpacked pictures are, so a first load is told to clean up
                if (++shrunk % 8 == 0)
                {
                    await Task.Run(() => GC.Collect());
                }
            }

            return await ShowAsync(small);
        }

        private static int shrunk;

        private static async Task<InMemoryRandomAccessStream> ToStreamAsync(IBuffer buffer)
        {
            InMemoryRandomAccessStream stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(buffer);
            stream.Seek(0);

            return stream;
        }

        /// <summary>
        /// A small copy of a cover. The list keeps every picture it shows in memory, and the files are a megabyte or more.
        /// </summary>
        private static async Task<InMemoryRandomAccessStream> ShrinkAsync(InMemoryRandomAccessStream full)
        {
            const double size = 2 * thumbnailDecodeSize;   // sharp up to 200% on a screen, where a row shows half of it

            try
            {
                BitmapDecoder decoder = await BitmapDecoder.CreateAsync(full);
                double scale = size / Math.Max(decoder.PixelWidth, decoder.PixelHeight);

                if (scale < 1)
                {
                    InMemoryRandomAccessStream small = new InMemoryRandomAccessStream();
                    BitmapEncoder encoder = await BitmapEncoder.CreateForTranscodingAsync(small, decoder);

                    encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
                    encoder.BitmapTransform.ScaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale));
                    encoder.BitmapTransform.ScaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale));
                    await encoder.FlushAsync();
                    small.Seek(0);
                    full.Dispose();

                    return small;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Shown at full size: {ex.Message}");   // a format Windows can read but not write
            }

            full.Seek(0);

            return full;
        }

        private static async Task<BitmapImage> CreateBitmapAsync(IBuffer buffer) => await ShowAsync(await ShrinkAsync(await ToStreamAsync(buffer)));

        private static async Task<BitmapImage> ShowAsync(InMemoryRandomAccessStream stream)
        {
            // The stream is in memory only and must stay alive for the BitmapImage, so it is not disposed here.
            // Covers are shown at 80px; decoding a 1024px image at full size costs ~4 MB of memory per game
            BitmapImage image = new BitmapImage { DecodePixelWidth = thumbnailDecodeSize, DecodePixelType = DecodePixelType.Logical };
            await image.SetSourceAsync(stream);

            return image;
        }

        /// <summary>
        /// Returns the file name with its extension replaced, e.g. steam_123.png -> steam_123.bak.
        /// </summary>
        private static string GetSiblingFileName(string fileName, string newExtension)
        {
            return Path.GetFileNameWithoutExtension(fileName) + newExtension;
        }

        /// <summary>
        /// Reads a JSON property as a string, accepting numbers too. Returns null when missing.
        /// </summary>
        private static string GetJsonString(JsonObject obj, string key)
        {
            if (obj == null || !obj.TryGetValue(key, out IJsonValue value))
            {
                return null;
            }

            switch (value.ValueType)
            {
                case JsonValueType.String:
                    return value.GetString();
                case JsonValueType.Number:
                    return ((long)value.GetNumber()).ToString();
                default:
                    return null;
            }
        }

        /// <summary>
        /// Handles the GotFocus event for the game search box, positioning the cursor at the end of the text and
        /// displaying the virtual keyboard when appropriate.
        /// </summary>
        /// <remarks>The virtual keyboard is shown only when focus is received via keyboard or gamepad
        /// navigation, not when using mouse or touch input. This behavior ensures that the keyboard does not appear
        /// unintentionally when the user clicks or taps the search box.</remarks>
        /// <param name="sender">The source of the event, expected to be a TextBox representing the game search box.</param>
        /// <param name="e">The event data associated with the GotFocus event.</param>
        internal async void GameSearchBox_GotFocus(object sender, RoutedEventArgs e)
        {
            // Position cursor at the end of the text
            if (sender is TextBox textBox)
            {
                textBox.SelectionStart = textBox.Text.Length;
                textBox.SelectionLength = 0;

                // Only show virtual keyboard for gamepad/controller input
                // FocusState.Keyboard indicates focus via keyboard/gamepad navigation
                // FocusState.Pointer indicates mouse/touch click - don't show keyboard for this
                if (textBox.FocusState == FocusState.Keyboard)
                {
                    // Delay showing the keyboard to prevent Game Bar from hiding on first focus
                    await Task.Delay(100);

                    try
                    {
                        CoreInputView.GetForCurrentView().TryShow((CoreInputViewKind)7); // 7 = keyboard gamepad
                    }
                    catch
                    {
                        // Keyboard input view not available or failed to show
                    }
                }
            }
        }

        /// <summary>
        /// Handles the LostFocus event for the game search box to hide the virtual keyboard when the control loses
        /// focus.
        /// </summary>
        /// <param name="sender">The source of the event, typically the game search box control.</param>
        /// <param name="e">The event data associated with the LostFocus event.</param>
        internal void GameSearchBox_LostFocus(object sender, RoutedEventArgs e)
        {
            // Hide virtual keyboard when focus is lost
            try
            {
                CoreInputView.GetForCurrentView().TryHide();
            }
            catch
            {
                // Keyboard input view not available or failed to hide
            }
        }
    }
}
