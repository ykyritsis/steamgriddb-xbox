using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Gaming.XboxGameBar;

using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    /// <summary>
    /// Finds games that are not in the Xbox app (DRM-free games, recomps, shortcuts of other launchers) and adds them.
    /// </summary>
    public sealed partial class LibraryManagerWidget : Page
    {
        private const int titleLookupConcurrency = 4;
        private static readonly TimeSpan rescanInterval = TimeSpan.FromSeconds(30);

        private readonly SemaphoreSlim titleLookups = new SemaphoreSlim(titleLookupConcurrency, titleLookupConcurrency);
        private LibraryManagerStore store;
        private XboxGameBarWidget widget;
        private bool busy;
        private DateTime lastScan = DateTime.MinValue;

        public ObservableCollection<LibraryGameRow> Rows { get; } = new ObservableCollection<LibraryGameRow>();

        public ObservableCollection<string> LibraryFolders { get; } = new ObservableCollection<string>();

        public LibraryManagerWidget()
        {
            InitializeComponent();
            Loaded += LibraryManagerWidget_Loaded;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            widget = e.Parameter as XboxGameBarWidget;

            if (widget != null)
            {
                widget.VisibleChanged += Widget_VisibleChanged;
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            if (widget != null)
            {
                widget.VisibleChanged -= Widget_VisibleChanged;
            }
        }

        private async void LibraryManagerWidget_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= LibraryManagerWidget_Loaded;

            await RunAsync(async () =>
            {
                store = await LibraryManagerStore.LoadAsync();
                ArtworkCheckBox.IsChecked = store.RetrieveArtwork;
                DetectCheckBox.IsChecked = store.DetectNewGames;
                ShowFolders();

                if (!NativeFiles.FolderExists(CustomLibraryWriter.LocalStatePath))
                {
                    CountText.Text = NativeFiles.FolderExists(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
                        ? "The Xbox app was not found. Open it once, then open this widget again."
                        : "Allow file access first: Settings > Privacy & security > File system > SteamGridDB for Xbox. Then open this widget again.";

                    return;
                }

                if (store.Folders.Count == 0)
                {
                    FolderBox.Text = await Task.Run(() => SuggestFolder());
                }

                if (store.DetectNewGames)
                {
                    await ScanAsync(false);
                }
                else
                {
                    CountText.Text = "Press Scan folder to look for games";
                }
            });
        }

        // Game Bar keeps the widget loaded while it is hidden, so look again when it comes back
        private async void Widget_VisibleChanged(XboxGameBarWidget sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
            {
                if (sender.Visible && !busy && !dialogOpen && store != null && store.DetectNewGames && DateTime.UtcNow - lastScan > rescanInterval)
                {
                    await RunAsync(() => ScanAsync(true));
                }
            });
        }

        /// <summary>
        /// Runs one operation at a time with the progress bar showing, and reports errors in the status text.
        /// </summary>
        private async Task RunAsync(Func<Task> operation)
        {
            if (busy)
            {
                return;
            }

            busy = true;
            BusyBar.Visibility = Visibility.Visible;
            ScanButton.IsEnabled = false;
            UpdateAddButton();

            try
            {
                await operation();
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Something went wrong: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"Library manager: {ex}");
            }
            finally
            {
                busy = false;
                BusyBar.Visibility = Visibility.Collapsed;
                ScanButton.IsEnabled = true;
                UpdateAddButton();
            }
        }

        #region Folders

        private void ShowFolders()
        {
            LibraryFolders.Clear();

            foreach (string folder in store.Folders)
            {
                LibraryFolders.Add(folder);
            }

            FoldersList.Visibility = store.Folders.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

            if (store.Folders.Count == 1)
            {
                FolderBox.Text = store.Folders[0];
            }
        }

        private static string SuggestFolder()
        {
            // Several drives can have a Games folder, so offer the one with the most games in it
            return GetDrives().Select(d => d + "Games\\").Where(f => NativeFiles.FolderExists(f))
                .OrderByDescending(f => GameFolderScanner.Scan(f)?.Count ?? 0).FirstOrDefault() ?? string.Empty;
        }

        private static List<string> GetDrives()
        {
            return Enumerable.Range('C', 'Z' - 'C' + 1).Select(c => (char)c + ":\\").Where(d => NativeFiles.FolderExists(d)).ToList();
        }

        private async void ScanButton_Click(object sender, RoutedEventArgs e) => await ScanTypedFolderAsync();

        private async void FolderBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                await ScanTypedFolderAsync();
            }
        }

        private async void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            string folder = busy ? null : await BrowseAsync(FolderBox.Text, false);

            if (folder != null)
            {
                FolderBox.Text = folder;
                await ScanTypedFolderAsync();
            }
        }

        private async Task ScanTypedFolderAsync()
        {
            await RunAsync(async () =>
            {
                string typed = FolderBox.Text.Trim().Trim('"').Replace('/', '\\');

                if (typed.Length > 0)
                {
                    string folder = typed.TrimEnd('\\') + "\\";

                    if (!await Task.Run(() => NativeFiles.FolderExists(folder)))
                    {
                        StatusText.Text = $"The folder {folder} was not found";

                        return;
                    }

                    if (!store.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                    {
                        store.Folders.Add(folder);
                        await store.SaveAsync();
                    }

                    ShowFolders();
                }

                StatusText.Text = string.Empty;
                await ScanAsync(false);
            });
        }

        private async void RemoveFolderButton_Click(object sender, RoutedEventArgs e)
        {
            string folder = (string)((FrameworkElement)sender).Tag;

            await RunAsync(async () =>
            {
                store.Folders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
                await store.SaveAsync();
                ShowFolders();
                await ScanAsync(false);
            });
        }

        #endregion

        #region Scanning

        private class ScanResult
        {
            public List<ScannedGame> Games { get; } = new List<ScannedGame>();
            public List<string> MissingFolders { get; } = new List<string>();
        }

        /// <summary>
        /// Looks for games in every library folder and in RecompLauncher, then looks their titles up.
        /// </summary>
        /// <param name="onlyIfChanged">Leave the list alone when the same games are found again.</param>
        private async Task ScanAsync(bool onlyIfChanged)
        {
            if (!onlyIfChanged)
            {
                CountText.Text = "Looking for games...";
            }

            List<string> folders = store.Folders.ToList();
            bool includeRecomp = store.IncludeRecompLauncher;
            ScanResult scan = await Task.Run(() => Scan(folders, includeRecomp));
            List<CustomGameEntry> existing = await CustomLibraryWriter.GetEntriesAsync();
            HashSet<string> gogIds = await GetListedGogIdsAsync();

            List<ScannedGame> newGames = scan.Games.Where(g => !IsInXboxApp(g, existing) && !(g.StoreId != null && gogIds.Contains(g.StoreId))).ToList();
            int alreadyAdded = scan.Games.Count - newGames.Count;
            lastScan = DateTime.UtcNow;

            if (onlyIfChanged && newGames.Select(g => g.Key).OrderBy(k => k).SequenceEqual(Rows.Select(r => r.Game.Key).OrderBy(k => k)))
            {
                return;
            }

            var existingTitles = new HashSet<string>(existing.Select(e => Services.Stores.StoreArtworkClient.NormaliseTitle(e.Title)));
            Rows.Clear();

            foreach (ScannedGame game in newGames.OrderBy(g => g.RawName, StringComparer.CurrentCultureIgnoreCase))
            {
                Rows.Add(CreateRow(game));
            }

            string missing = scan.MissingFolders.Count > 0 ? $" - {string.Join(", ", scan.MissingFolders)} not found" : string.Empty;
            string added = alreadyAdded > 0 ? $" ({alreadyAdded} already in the Xbox app)" : string.Empty;

            CountText.Text = folders.Count == 0 && scan.Games.Count == 0
                ? "Choose the folder your games are installed in"
                : $"{(newGames.Count == 0 ? "No new games" : newGames.Count == 1 ? "1 game" : $"{newGames.Count} games")} detected{added}{missing}";

            using (SteamGridDbClient client = CreateSteamGridDbClient())
            {
                await Task.WhenAll(Rows.ToList().Select(r => ResolveTitleAsync(r, client, existingTitles)));
            }

            await store.SaveAsync();
        }

        private static ScanResult Scan(List<string> folders, bool includeRecompLauncher)
        {
            var result = new ScanResult();
            var recompFolders = new List<string>();

            if (includeRecompLauncher && RecompLauncherLibrary.IsInstalled)
            {
                result.Games.AddRange(RecompLauncherLibrary.Read(out recompFolders));
            }

            foreach (string folder in folders)
            {
                List<ScannedGame> found = GameFolderScanner.Scan(folder, recompFolders);

                if (found == null)
                {
                    result.MissingFolders.Add(folder);
                }
                else
                {
                    // The same game can be reached through overlapping folders, or through a shortcut
                    result.Games.AddRange(found.Where(f => !result.Games.Any(g => g.Key == f.Key)));
                }
            }

            return result;
        }

        /// <summary>
        /// Whether a custom library entry already starts this game.
        /// </summary>
        private static bool IsInXboxApp(ScannedGame game, List<CustomGameEntry> existing)
        {
            foreach (CustomGameEntry entry in existing)
            {
                string program = Path.Combine(entry.InstallLocation, entry.ExecutableName).ToLowerInvariant();

                if (game.LauncherPath != null)
                {
                    if (program == game.LauncherPath.ToLowerInvariant() &&
                        string.Equals(entry.ExecutableCommandArgs.Replace("\"", string.Empty).Trim(), game.LauncherArguments.Replace("\"", string.Empty), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                else if (program == game.Key || program.StartsWith(game.Key + "\\", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// GOG games the Xbox app already lists through GOG Galaxy, as "gog:id".
        /// </summary>
        private static async Task<HashSet<string>> GetListedGogIdsAsync()
        {
            string json = await Task.Run(() => NativeFiles.ReadText(CustomLibraryWriter.LocalStatePath + @"\ThirdPartyLibraries\gog\gog.manifest"));

            return JsonObject.TryParse(json ?? string.Empty, out JsonObject root) && root.TryGetValue("gameCache", out IJsonValue cache) && cache.ValueType == JsonValueType.Object
                ? new HashSet<string>(cache.GetObject().Keys, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>();
        }

        private LibraryGameRow CreateRow(ScannedGame game)
        {
            store.Games.TryGetValue(game.Key, out GameChoice choice);
            ExeCandidate executable = game.Executables.FirstOrDefault();
            bool executableIsSure = game.ExecutableIsSure;

            if (!string.IsNullOrEmpty(choice?.ExePath) && NativeFiles.FileExists(choice.ExePath))
            {
                executable = game.Executables.FirstOrDefault(x => string.Equals(x.Path, choice.ExePath, StringComparison.OrdinalIgnoreCase)) ?? new ExeCandidate { Path = choice.ExePath, RelativePath = choice.ExePath };
                executableIsSure = true;
            }

            return new LibraryGameRow
            {
                Game = game,
                Title = game.TitleIsKnown ? game.RawName : TitleMatcher.CleanName(game.RawName),
                Executable = executable,
                IsExecutableSure = executableIsSure,
                IsLookingUp = true
            };
        }

        private async Task ResolveTitleAsync(LibraryGameRow row, SteamGridDbClient client, HashSet<string> existingTitles)
        {
            GameChoice choice = store.GetChoice(row.Game.Key);

            await titleLookups.WaitAsync();

            try
            {
                if (choice.Title.Length > 0 || choice.FoundTitle.Length > 0)
                {
                    row.Title = choice.Title.Length > 0 ? choice.Title : choice.FoundTitle;
                    row.IsTitleSure = true;
                }
                else
                {
                    TitleResult result = await GameTitleResolver.ResolveAsync(row.Game, row.Executable?.Path, client);
                    row.Title = result.Title;
                    row.IsTitleSure = result.IsSure;
                    row.Suggestions = result.Suggestions;

                    if (result.WasFound)
                    {
                        choice.FoundTitle = result.Title;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not look up {row.Game.RawName}: {ex.Message}");
            }
            finally
            {
                titleLookups.Release();
                row.IsLookingUp = false;
            }

            if (row.Game.ManagedBy != null)
            {
                row.Note = $"the Xbox app may already list it through {row.Game.ManagedBy}";
            }
            else if (existingTitles.Contains(Services.Stores.StoreArtworkClient.NormaliseTitle(row.Title)))
            {
                row.Note = "the Xbox app already has a game with this name";
            }

            row.IsTicked = !row.NeedsChoice && (choice.Ticked ?? row.Note.Length == 0);
            UpdateAddButton();
        }

        private static SteamGridDbClient CreateSteamGridDbClient()
        {
            string key = AppSettings.SteamGridDbApiKey;

            return key == null ? null : new SteamGridDbClient(key);
        }

        #endregion

        #region Choosing and adding

        private void UpdateAddButton()
        {
            int count = Rows.Count(r => r.IsTicked);
            AddButton.IsEnabled = !busy && count > 0;
            AddButton.Content = count == 0 ? "Add games to Xbox library" : $"Add {count} game{(count == 1 ? string.Empty : "s")} to Xbox library";
        }

        private async void GameCheckBox_Click(object sender, RoutedEventArgs e)
        {
            var checkBox = (CheckBox)sender;
            var row = (LibraryGameRow)checkBox.Tag;
            bool tick = checkBox.IsChecked == true;

            if (tick && (row.NeedsChoice || row.IsLookingUp))
            {
                // Ask first; the dialog ticks the game when it is confirmed
                checkBox.IsChecked = false;

                if (!row.IsLookingUp)
                {
                    await EditGameAsync(row);
                }

                checkBox.IsChecked = row.IsTicked;

                return;
            }

            row.IsTicked = tick;
            UpdateAddButton();
            store.GetChoice(row.Game.Key).Ticked = tick;
            await store.SaveAsync();
        }

        private async void EditGameButton_Click(object sender, RoutedEventArgs e)
        {
            var row = (LibraryGameRow)((FrameworkElement)sender).Tag;

            if (!row.IsLookingUp)
            {
                await EditGameAsync(row);
            }
        }

        private async void OptionCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (store == null)
            {
                return;
            }

            store.RetrieveArtwork = ArtworkCheckBox.IsChecked == true;
            store.DetectNewGames = DetectCheckBox.IsChecked == true;
            await store.SaveAsync();
        }

        private async void AddButton_Click(object sender, RoutedEventArgs e) => await RunAsync(AddTickedGamesAsync);

        private async Task AddTickedGamesAsync()
        {
            List<LibraryGameRow> selected = Rows.Where(r => r.IsTicked && !r.NeedsChoice).ToList();

            if (selected.Count == 0)
            {
                return;
            }

            var entries = new List<CustomGameEntry>();

            // Covers first, so the Xbox app has them as soon as it loads the new entries
            StorageFolder imagesFolder = await CustomLibraryWriter.GetImagesFolderAsync();

            using (SteamGridDbClient client = CreateSteamGridDbClient())
            {
                foreach (LibraryGameRow row in selected)
                {
                    StatusText.Text = $"Preparing {row.Title} ({entries.Count + 1}/{selected.Count})...";

                    string program = row.Executable?.Path ?? row.Game.LauncherPath;

                    entries.Add(new CustomGameEntry
                    {
                        Title = row.Title,
                        InstallLocation = Path.GetDirectoryName(program).TrimEnd('\\') + "\\",
                        ExecutableName = Path.GetFileName(program),
                        ExecutableCommandArgs = row.Executable != null ? row.Executable.Arguments : row.Game.LauncherArguments,
                        ImagePath = await LibraryCoverProvider.SaveCoverAsync(row.Title, row.Game.CoverUrl, program, store.RetrieveArtwork, client, imagesFolder)
                    });
                }
            }

            bool reopen = false;

            // The companion restarts the Xbox app around the change itself; without it, close the app first
            if (!CustomLibraryWriter.IsHelperAvailable)
            {
                reopen = await CustomLibraryWriter.GetRunningProcessCountAsync() > 0;

                if (reopen && !await CustomLibraryWriter.TryCloseXboxAppAsync())
                {
                    StatusText.Text = "Close the Xbox app completely, including its icon in the system tray, then try again";

                    return;
                }
            }

            StatusText.Text = "Updating the Xbox app's library...";

            List<string> addedIds = await CustomLibraryWriter.AddEntriesAsync(entries);
            bool usedHelper = CustomLibraryWriter.LastCommitUsedHelper;
            bool reopened = usedHelper ? CustomLibraryWriter.LastCommitReopenedXboxApp : reopen && await CustomLibraryWriter.TryLaunchXboxAppAsync();
            int kept = 0;

            // Watch for a while: an overwrite shows up within seconds of the Xbox app starting
            for (int check = 0; check < 4; check++)
            {
                await Task.Delay(2000);
                kept = await CustomLibraryWriter.CountEntriesAsync(addedIds);

                if (kept < addedIds.Count)
                {
                    break;
                }
            }

            string games = $"{kept} game{(kept == 1 ? string.Empty : "s")}";

            if (kept < addedIds.Count)
            {
                StatusText.Text = $"The Xbox app overwrote the change ({kept} of {addedIds.Count} kept). Close it completely and try again.";
            }
            else if (!usedHelper && CustomLibraryWriter.IsHelperAvailable)
            {
                StatusText.Text = $"Saved {games}, but the widget's helper did not respond, so the Xbox app may undo it. Restart the PC and try again if they do not appear.";
            }
            else
            {
                StatusText.Text = $"Added {games} to the Xbox app - {(reopened ? "it has been reopened" : "open it to see them")}";
            }

            await ScanAsync(false);
        }

        #endregion
    }
}
