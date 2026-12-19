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
            AddGames
        }

        private LibraryTab selectedTab = LibraryTab.Games;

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

        private const string restartHint = "press Show in Xbox app";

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
                ShowState();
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
            ShowState();
        }

        private void ShowNote()
        {
            NoteRing.IsActive = busy;
            NoteRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            NoteBar.Visibility = string.IsNullOrEmpty(StatusText.Text) ? Visibility.Collapsed : Visibility.Visible;
            noteTimer.Stop();
            noteTimer.Start();
        }

        /// <summary>
        /// The line at the top: how many games there are or what is wrong with them, and the one button that helps. With
        /// nothing to do there is no button.
        /// </summary>
        private void ShowState()
        {
            int games = GameEntries.Count(g => g.Platform != GamePlatform.App && !g.NotShown && !g.IsMissing);
            List<string> wrong = WhatIsWrong();
            bool working = busy || fixing;

            StateRing.IsActive = working;
            StateRing.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
            StateGlyph.Visibility = working ? Visibility.Collapsed : Visibility.Visible;
            StateGlyph.Glyph = wrong.Count > 0 ? "\uE7BA" : "\uE73E";
            StateGlyph.Foreground = Palette.Get(wrong.Count > 0 ? "Amber" : games > 0 ? "Accent" : "Muted");
            StateText.Text = wrong.Count > 0 ? string.Join("  \u2022  ", wrong) : games > 0 ? Count(games, "game") : working ? "Looking for your games" : "No games yet";
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(StateButton, StateText.Text);

            FixLibraryButton.Content = wrong.Count > 0 ? "Fix" : "Show in Xbox app";
            FixLibraryButton.Visibility = selectedTab == LibraryTab.Games && !working && (wrong.Count > 0 || XboxAppIsBehind) ? Visibility.Visible : Visibility.Collapsed;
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
                StatusText.Text = "Could not load your library: " + ex.Message + ". Press the line at the top, then Check again.";
                System.Diagnostics.Debug.WriteLine(ex.ToString());
            }

            // Somewhere to start for a controller
            (FixLibraryButton.Visibility == Visibility.Visible ? FixLibraryButton : StateButton).Focus(FocusState.Programmatic);
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            SelectTab(LibraryTab.Games);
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
            AddGamesButton.Content = text;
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
            PlusCount.Text = count.ToString();
            PlusCount.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(PlusButton, count > 0 ? $"Add a game, {count} found" : "Add a game");
            ShowState();
        }

        private void SelectTab(LibraryTab tab)
        {
            selectedTab = tab;

            bool adding = tab == LibraryTab.AddGames;
            AddGames.Visibility = adding ? Visibility.Visible : Visibility.Collapsed;
            LibraryListPanel.Visibility = adding ? Visibility.Collapsed : Visibility.Visible;
            AddGamesButton.Visibility = AddGames.Visibility;
            BackButton.Visibility = AddGames.Visibility;
            StateButton.Visibility = LibraryListPanel.Visibility;
            SearchButton.Visibility = LibraryListPanel.Visibility;
            PlusButton.Visibility = LibraryListPanel.Visibility;
            ShowSearch(false);
            ShowState();
            HubPage.Current?.ShowHints();
            (adding ? BackButton : PlusButton).Focus(FocusState.Programmatic);
        }

        private void SearchButton_Click(object sender, RoutedEventArgs e) => ShowSearch(SearchGamesBox.Visibility == Visibility.Collapsed);

        private void ShowSearch(bool show)
        {
            if (!show && SearchGamesBox.FocusState != FocusState.Unfocused)
            {
                SearchButton.Focus(FocusState.Programmatic);
            }

            SearchGamesBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

            if (show)
            {
                SearchGamesBox.Focus(FocusState.Programmatic);
            }
            else if (SearchGamesBox.Text.Length > 0)
            {
                SearchGamesBox.Text = string.Empty;
            }
        }

        /// <summary>
        /// Fills the list: games with something wrong first, then by name, and apps last.
        /// </summary>
        private void RefreshDisplayedEntries()
        {
            DisplayedEntries.Clear();

            string search = SearchGamesBox.Text.Trim();

            IEnumerable<GameEntry> items = ComingBack.Concat(GameEntries)
                .Where(g => search.Length == 0 || g.Name?.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(g => g.Platform == GamePlatform.App ? 2 : g.HasProblem ? 0 : 1)
                .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase);

            foreach (GameEntry entry in items)
            {
                DisplayedEntries.Add(entry);
            }

            ShowState();

            // Only explain an empty list once the library has actually loaded
            bool listShown = GameEntriesListView.Visibility == Visibility.Visible && !IsBusy;

            EmptyTabText.Text = search.Length > 0 ? $"No games match \"{search}\"." : "No games found.";
            EmptyTabText.Visibility = listShown && DisplayedEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
