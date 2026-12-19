using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Steam;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.Stores;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    /// <summary>
    /// The Add games tab: finds games the Xbox app does not list (DRM-free games, recomps, and games of Steam, Epic,
    /// EA, Ubisoft and Battle.net it missed) and adds them to its library.
    /// </summary>
    public sealed partial class AddGamesPanel : UserControl
    {
        private const int titleLookupConcurrency = 4;
        private static readonly TimeSpan rescanInterval = TimeSpan.FromSeconds(30);

        private readonly SemaphoreSlim titleLookups = new SemaphoreSlim(titleLookupConcurrency, titleLookupConcurrency);
        private LibraryManagerStore store;
        private PrimaryWidget host;
        private XboxLibraryIndex xboxLibrary;
        private List<AddedGame> addedGames = new List<AddedGame>();
        private List<string> scannedKeys;
        private string missingFolders = string.Empty;
        private bool busy;
        private bool rescanWanted;
        private DateTime lastScan = DateTime.MinValue;

        public ObservableCollection<LibraryGameRow> Rows { get; } = new ObservableCollection<LibraryGameRow>();

        /// <summary>Games in the Xbox app's custom library.</summary>
        public ObservableCollection<AddedGameRow> AddedRows { get; } = new ObservableCollection<AddedGameRow>();

        /// <summary>Games that were found but are in the library already, or are a second copy of one that was found.</summary>
        public ObservableCollection<LibraryGameRow> ListedRows { get; } = new ObservableCollection<LibraryGameRow>();

        public ObservableCollection<string> LibraryFolders { get; } = new ObservableCollection<string>();

        /// <summary>Raised with the number of games that can be added.</summary>
        public event Action<int> CountChanged;

        public bool IncludeLaunchers => store?.IncludeLaunchers ?? true;

        public AddGamesPanel()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Called every time the main page has loaded the Xbox app's library.
        /// </summary>
        public async Task LibraryLoadedAsync(PrimaryWidget page)
        {
            if (host != null)
            {
                await RescanAsync();

                return;
            }

            host = page;
            FolderBox.GotFocus += host.GameSearchBox_GotFocus;
            FolderBox.LostFocus += host.GameSearchBox_LostFocus;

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
                        : "Allow file access first: Settings > Privacy & security > File system > Xbox Library Manager. Then open this widget again.";

                    return;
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

        /// <summary>
        /// Looks again when the widget comes back on screen, unless it just did.
        /// </summary>
        public async Task RescanIfStaleAsync()
        {
            if (store != null && store.DetectNewGames && !busy && !dialogOpen && DateTime.UtcNow - lastScan > rescanInterval)
            {
                await RunAsync(() => ScanAsync(true));
            }
        }

        public async Task RescanAsync()
        {
            if (store == null)
            {
                return;
            }

            if (busy || dialogOpen)
            {
                rescanWanted = true;

                return;
            }

            await RunAsync(() => ScanAsync(true));
        }

        public async Task ApplySettingsAsync(bool includeLaunchers, bool forgetChoices)
        {
            if (store == null || (includeLaunchers == store.IncludeLaunchers && !forgetChoices))
            {
                return;
            }

            store.IncludeLaunchers = includeLaunchers;
            scannedKeys = null;

            if (forgetChoices)
            {
                store.Games.Clear();
            }

            await store.SaveAsync();
            await RescanAsync();
        }

        private void ShowStatus(string text)
        {
            StatusText.Text = text;
            StatusText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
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
            ScanBar.Visibility = Visibility.Visible;
            ScanButton.IsEnabled = false;
            UpdateAddButton();

            try
            {
                await operation();
            }
            catch (Exception ex)
            {
                ShowStatus($"Something went wrong: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"Library manager: {ex}");
            }
            finally
            {
                busy = false;
                ScanBar.Visibility = Visibility.Collapsed;
                ScanButton.IsEnabled = true;
                UpdateAddButton();
            }

            if (rescanWanted && !dialogOpen)
            {
                rescanWanted = false;
                await RescanAsync();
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

            FoldersList.Visibility = store.Folders.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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
            string folder = busy || !IsReady() ? null : await BrowseAsync(FolderBox.Text, false);

            if (folder != null)
            {
                FolderBox.Text = folder;
                await ScanTypedFolderAsync();
            }
        }

        /// <summary>The buttons are there before the library has been read, which is when this tab gets to work.</summary>
        private bool IsReady()
        {
            if (store == null)
            {
                ShowStatus("Your library is still loading. Try again in a moment");
            }

            return store != null;
        }

        private async Task ScanTypedFolderAsync()
        {
            if (!IsReady())
            {
                return;
            }

            await RunAsync(async () =>
            {
                string typed = FolderBox.Text.Trim().Trim('"').Replace('/', '\\');

                if (typed.Length > 0)
                {
                    string folder = typed.TrimEnd('\\') + "\\";

                    if (!await Task.Run(() => NativeFiles.FolderExists(folder)))
                    {
                        ShowStatus($"The folder {folder} was not found");

                        return;
                    }

                    if (!store.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                    {
                        store.Folders.Add(folder);
                        await store.SaveAsync();
                    }

                    ShowFolders();
                    FolderBox.Text = string.Empty;
                }

                ShowStatus(string.Empty);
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

            /// <summary>Null when RecompLauncher was not looked at.</summary>
            public List<ScannedGame> Recomps { get; set; }

            public List<string> MissingFolders { get; } = new List<string>();
        }

        /// <summary>
        /// Looks for games in the launchers and in every library folder, leaves out what the Xbox app already lists,
        /// then looks up the titles of the rest.
        /// </summary>
        /// <param name="onlyIfChanged">Leave the list alone when the same games are found again.</param>
        private async Task ScanAsync(bool onlyIfChanged)
        {
            if (!onlyIfChanged)
            {
                CountText.Text = "Looking for games...";
            }

            List<string> folders = store.Folders.ToList();
            bool includeLaunchers = store.IncludeLaunchers;
            List<ScannedGame> launcherGames = includeLaunchers ? await GetSteamGamesAsync() : new List<ScannedGame>();
            List<CustomGameEntry> allCustomGames = await CustomLibraryWriter.GetEntriesAsync();
            // Streamed games belong to the Streaming tab. One does not count as having the game installed
            List<CustomGameEntry> customGames = allCustomGames.Where(g => !Services.StreamLink.IsStreamed(g)).ToList();
            List<string> streamed = allCustomGames.Where(Services.StreamLink.IsStreamed).Select(g => g.Title).ToList();
            List<string> listedTitles = host.ListedTitles.Where(t => !streamed.Contains(t)).ToList();
            ScanResult scan = null;

            await Task.Run(() =>
            {
                scan = Scan(launcherGames, folders, includeLaunchers);
                addedGames = AddedGameChecker.Check(customGames, scan.Recomps);

                // A game whose program is gone may turn up somewhere else, so it must not hide its own replacement
                List<CustomGameEntry> working = addedGames.Where(g => g.Problem == null).Select(g => g.Entry).ToList();
                xboxLibrary = new XboxLibraryIndex(CustomLibraryWriter.LocalStatePath, working, listedTitles, scan.Games);
            });

            lastScan = DateTime.UtcNow;

            // Custom games have a list of their own, below the new ones
            List<ScannedGame> games = scan.Games.Where(g => !xboxLibrary.ContainsCustom(g) && !AddedGameChecker.TryMatch(addedGames, g, GetTitle(g))).ToList();
            ShowAddedGames();

            List<ScannedGame> listed = games.Where(g => xboxLibrary.Contains(g) || HasListedTitle(g, GetTitle(g))).ToList();
            // The Xbox app gets these from their launcher itself, so there is nothing to add. Ticking one still works
            List<ScannedGame> byItself = games.Except(listed).Where(g => g.StoreIds.Any(Launchers.IsFoundByXboxApp)).ToList();
            List<string> keys = games.Select(g => (listed.Contains(g) ? "listed " : "new ") + g.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();

            if (onlyIfChanged && scannedKeys != null && keys.SequenceEqual(scannedKeys))
            {
                return;
            }

            scannedKeys = keys;
            missingFolders = string.Join(", ", scan.MissingFolders);
            Rows.Clear();
            ListedRows.Clear();

            foreach (ScannedGame game in games.Except(listed).Except(byItself).OrderBy(g => g.RawName, StringComparer.CurrentCultureIgnoreCase))
            {
                Rows.Add(CreateRow(game));
            }

            List<LibraryGameRow> newRows = Rows.ToList();

            foreach (ScannedGame game in listed.Concat(byItself))
            {
                LibraryGameRow row = CreateRow(game);
                row.IsTitleSure = true;
                row.IsLookingUp = false;
                MoveToListed(row, byItself.Contains(game) ? "the Xbox app finds this one itself" : "already in the Xbox app");
            }

            ShowCounts();

            using (SteamGridDbClient client = CreateSteamGridDbClient())
            {
                await Task.WhenAll(newRows.Select(r => ResolveTitleAsync(r, client)));
            }

            UntickRepeatedGames();
            ShowCounts();
            ShowAddedGames();
            await store.SaveAsync();
        }

        private static async Task<List<ScannedGame>> GetSteamGamesAsync()
        {
            StorageFolder steamFolder = await SteamLibraryScanner.FindSteamFolderAsync(AppSettings.SteamPath);

            if (steamFolder == null)
            {
                return new List<ScannedGame>();
            }

            return (await SteamLibraryScanner.GetInstalledGamesAsync(steamFolder)).Select(g => new ScannedGame
            {
                Key = "steam:" + g.AppId,
                StoreIds = { "steam:" + g.AppId },
                RawName = g.Name,
                TitleIsKnown = true,
                Source = "Steam",
                InstallFolder = g.InstallFolder,
                LauncherPath = steamFolder.Path.TrimEnd('\\') + @"\steam.exe",
                LauncherArguments = CustomLibraryWriter.SteamLaunchPrefix + g.AppId,
                ExecutableIsSure = true
            }).ToList();
        }

        private static ScanResult Scan(List<ScannedGame> steamGames, List<string> folders, bool includeLaunchers)
        {
            var result = new ScanResult();
            var coveredFolders = new List<string>();

            result.Games.AddRange(steamGames);

            if (includeLaunchers)
            {
                result.Games.AddRange(LauncherLibraries.Read());

                if (RecompLauncherLibrary.IsInstalled)
                {
                    result.Recomps = RecompLauncherLibrary.Read(out coveredFolders);
                    result.Games.AddRange(result.Recomps);
                }
            }

            // A launcher's game inside a library folder is the same game, not a second one
            coveredFolders.AddRange(result.Games.Where(g => g.InstallFolder != null).Select(g => g.InstallFolder));

            foreach (string folder in folders)
            {
                List<ScannedGame> found = GameFolderScanner.Scan(folder, coveredFolders);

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
        /// The best title known for a game before anything is looked up.
        /// </summary>
        private string GetTitle(ScannedGame game)
        {
            store.Games.TryGetValue(game.Key, out GameChoice choice);

            return !string.IsNullOrEmpty(choice?.Title) ? choice.Title
                : !string.IsNullOrEmpty(choice?.FoundTitle) ? choice.FoundTitle
                : game.TitleIsKnown ? game.RawName : TitleMatcher.CleanName(game.RawName);
        }

        internal IEnumerable<GameEntry> AddedGames => AddedRows.Select(r => r.Cover).Where(c => c != null);

        private void ShowAddedGames()
        {
            AddedRows.Clear();

            foreach (AddedGame game in addedGames.OrderBy(g => g.Problem == null ? 1 : 0).ThenBy(g => g.Entry.Title, StringComparer.CurrentCultureIgnoreCase))
            {
                AddedRows.Add(new AddedGameRow { Game = game, Cover = host.FindCustomGame(game.Entry.Id) });
            }

            int repairable = addedGames.Count(g => g.CanRepair);
            AddedPanel.Visibility = AddedRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            AddedText.Text = $"Added games ({AddedRows.Count})";
            RepairButton.Visibility = repairable > 0 ? Visibility.Visible : Visibility.Collapsed;
            RepairButton.Content = $"Fix {repairable} moved game{(repairable == 1 ? string.Empty : "s")}";

            if (Visibility == Visibility.Visible)
            {
                var _ = host.ShowPicturesAsync(AddedGames);
            }
        }

        /// <summary>
        /// Whether the Xbox app has a game with this title. A recomp is a different version of its game, so it is
        /// still offered.
        /// </summary>
        private bool HasListedTitle(ScannedGame game, string title) => game.Source != RecompLauncherLibrary.SourceName && xboxLibrary.HasTitle(title);

        /// <summary>
        /// Puts a game the Xbox app has, or a second copy of one, in the list below the added games. It can still be
        /// ticked there: the Xbox app hides some games it did detect (EA SPORTS FC 27, for example).
        /// </summary>
        private void MoveToListed(LibraryGameRow row, string why)
        {
            Rows.Remove(row);
            row.IsListed = true;
            row.IsTicked = false;
            row.Note = why;

            int place = ListedRows.Count(r => string.Compare(r.Title, row.Title, StringComparison.CurrentCultureIgnoreCase) <= 0);
            ListedRows.Insert(place, row);
        }

        /// <summary>
        /// When the same game was found twice (in a launcher and in a folder, say), only the first stays in the list of new ones.
        /// </summary>
        private void UntickRepeatedGames()
        {
            var titles = new HashSet<string>();

            foreach (LibraryGameRow row in Rows.Where(r => !r.NeedsChoice).OrderBy(r => r.Game.StoreIds.Count > 0 ? 0 : 1).ToList())
            {
                if (!titles.Add(StoreArtworkClient.NormaliseTitle(row.Title)))
                {
                    MoveToListed(row, $"second copy of {row.Title}");
                }
            }

            UpdateAddButton();
        }

        private void ShowCounts()
        {
            int count = Rows.Count;
            string missing = missingFolders.Length > 0 ? $" - {missingFolders} not found" : string.Empty;

            CountText.Text = count == 0 && store.Folders.Count == 0
                ? "No missing games found. Choose a folder to look for DRM-free games."
                : $"{(count == 0 ? "No new games" : count == 1 ? "1 game" : $"{count} games")} detected{missing}";

            ListedPanel.Visibility = ListedRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ListedText.Text = $"Already in your library ({ListedRows.Count})";

            CountChanged?.Invoke(count);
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
                Title = GetTitle(game),
                Executable = executable,
                IsExecutableSure = executableIsSure,
                IsLookingUp = true
            };
        }

        private async Task ResolveTitleAsync(LibraryGameRow row, SteamGridDbClient client)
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

            // With its full name known, this may turn out to be the new place of an added game...
            if (row.IsTitleSure && AddedGameChecker.TryMatch(addedGames, row.Game, row.Title))
            {
                Rows.Remove(row);

                return;
            }

            // ...or a game the Xbox app lists ("BO4")
            if (row.IsTitleSure && HasListedTitle(row.Game, row.Title))
            {
                MoveToListed(row, "already in the Xbox app");

                return;
            }

            if (row.Game.ManagedBy != null)
            {
                MoveToListed(row, $"the Xbox app lists it through {row.Game.ManagedBy}");

                return;
            }

            if (xboxLibrary.IsPending(row.Game))
            {
                row.Note = "new - press Refresh Xbox app first, it may add this itself";
            }
            else if (xboxLibrary.HasTitle(row.Title))
            {
                // A recomp is another version of its game, so it stays among the new ones
                if (row.Game.Source != RecompLauncherLibrary.SourceName)
                {
                    MoveToListed(row, "the Xbox app has a game with this name");

                    return;
                }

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
            int count = Rows.Concat(ListedRows).Count(r => r.IsTicked);
            host?.UpdateAddButton(!busy && count > 0, count == 0 ? "Add games to Xbox library" : $"Add {count} game{(count == 1 ? string.Empty : "s")} to Xbox library");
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

        /// <summary>Adds the ticked games; the button is in the main page's action bar.</summary>
        public Task AddAsync() => ChangeLibraryAsync(AddTickedGamesAsync);

        /// <summary>
        /// Adds these Steam games as games of the player's own, for Fix my library. Only they are added: the ticks the
        /// player set for other games are put back afterwards, and nothing is saved as a choice.
        /// </summary>
        /// <returns>The number of games that were to be added.</returns>
        public async Task<int> AddSteamGamesAsync(ICollection<string> appIds)
        {
            if (store == null)
            {
                return 0;
            }

            if (scannedKeys == null)
            {
                await RunAsync(() => ScanAsync(false));
            }

            List<LibraryGameRow> rows = Rows.Concat(ListedRows).ToList();
            Dictionary<LibraryGameRow, bool> before = rows.ToDictionary(r => r, r => r.IsTicked);
            int wanted = 0;

            foreach (LibraryGameRow row in rows)
            {
                string key = row.Game.Key ?? string.Empty;
                bool want = !row.NeedsChoice && key.StartsWith("steam:", StringComparison.OrdinalIgnoreCase) && appIds.Contains(key.Substring(6));

                row.IsTicked = want;
                wanted += want ? 1 : 0;
            }

            if (wanted > 0)
            {
                await ChangeLibraryAsync(AddTickedGamesAsync);
            }

            foreach (KeyValuePair<LibraryGameRow, bool> row in before)
            {
                row.Key.IsTicked = row.Value;
            }

            UpdateAddButton();

            return wanted;
        }

        private async void EditAddedButton_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            await EditAddedGameAsync((AddedGameRow)button.Tag, button);
        }

        private async void RemoveSeveralButton_Click(object sender, RoutedEventArgs e)
        {
            if (!busy && !dialogOpen)
            {
                await host.RemoveGamesAsync();
            }
        }

        private async void RemoveAddedButton_Click(object sender, RoutedEventArgs e)
        {
            var row = (AddedGameRow)((FrameworkElement)sender).Tag;

            if (!busy && !dialogOpen && row.Cover != null)
            {
                await host.RemoveCustomEntryAsync(row.Cover);
            }
        }

        private async void RepairButton_Click(object sender, RoutedEventArgs e)
        {
            var changes = new List<CustomGameEntry>();

            foreach (AddedGame game in addedGames.Where(g => g.CanRepair))
            {
                ExeCandidate program = game.Replacement.Executables[0];
                var change = new CustomGameEntry { Id = game.Entry.Id, Title = game.Entry.Title };

                if (LaunchTarget.Apply(change, program.Path, LaunchTarget.KeepArguments(game.Entry, program.Arguments)))
                {
                    changes.Add(change);
                }
            }

            await ChangeLibraryAsync(() => SaveChangesAsync(changes));
        }

        /// <summary>
        /// Runs a change to the Xbox app's library, unless the main page is busy with one.
        /// </summary>
        private Task ChangeLibraryAsync(Func<Task> change) => RunAsync(async () =>
        {
            if (!host.TryBeginLibraryChange())
            {
                ShowStatus("Please wait for the current operation to finish");

                return;
            }

            try
            {
                await change();
            }
            finally
            {
                host.EndLibraryChange();
            }
        });

        private async Task SaveChangesAsync(List<CustomGameEntry> changes)
        {
            // The companion restarts the Xbox app around the change itself; without it, close the app first
            if (changes.Count == 0 || (!CustomLibraryWriter.IsHelperAvailable && !await host.EnsureXboxAppClosedAsync()))
            {
                ShowStatus("Nothing was changed");

                return;
            }

            ShowStatus("Updating the Xbox app's library...");

            string what = changes.Count == 1 ? changes[0].Title : $"{changes.Count} games";

            if (await CustomLibraryWriter.UpdateEntriesAsync(changes) < changes.Count)
            {
                ShowStatus($"{what} could not be found in the Xbox app's library");
            }
            else
            {
                if (!CustomLibraryWriter.LastCommitUsedHelper)
                {
                    await host.ReopenXboxAppAsync();
                }

                await Task.Delay(3000);

                ShowStatus(await CustomLibraryWriter.HasEntriesAsync(changes)
                    ? $"Updated {what}"
                    : $"The Xbox app undid the change to {what}. Restart the PC, then try again.");
            }

            await ScanAsync(false);
        }

        private async Task AddTickedGamesAsync()
        {
            List<LibraryGameRow> selected = Rows.Concat(ListedRows).Where(r => r.IsTicked && !r.NeedsChoice).ToList();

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
                    ShowStatus($"Preparing {row.Title} ({entries.Count + 1}/{selected.Count})...");

                    string program = row.Executable?.Path ?? row.Game.LauncherPath;

                    var entry = new CustomGameEntry { Title = row.Title };

                    if (!LaunchTarget.Apply(entry, program, row.Executable != null ? row.Executable.Arguments : row.Game.LauncherArguments))
                    {
                        ShowStatus($"The shortcut chosen for {row.Title} has no link that can be used");

                        return;
                    }

                    entry.ImagePath = await LibraryCoverProvider.SaveCoverAsync(row.Game, row.Title, program, store.RetrieveArtwork, client, imagesFolder);
                    entries.Add(entry);
                }
            }

            // The companion restarts the Xbox app around the change itself; without it, close the app first
            if (!CustomLibraryWriter.IsHelperAvailable && !await host.EnsureXboxAppClosedAsync())
            {
                ShowStatus("No games were added");

                return;
            }

            ShowStatus("Updating the Xbox app's library...");

            List<string> addedIds = await CustomLibraryWriter.AddEntriesAsync(entries);
            bool usedHelper = CustomLibraryWriter.LastCommitUsedHelper;
            bool reopened = usedHelper ? CustomLibraryWriter.LastCommitReopenedXboxApp : await host.ReopenXboxAppAsync();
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
                ShowStatus($"The Xbox app overwrote the change ({kept} of {addedIds.Count} kept). Close it completely and try again.");
            }
            else if (!usedHelper && CustomLibraryWriter.IsHelperAvailable)
            {
                ShowStatus($"Saved {games}, but the widget's helper did not respond, so the Xbox app may undo it. Restart the PC and try again if they do not appear.");
            }
            else
            {
                ShowStatus($"Added {games} to the Xbox app{(reopened ? ", which has been reopened" : string.Empty)}. If anything is missing there, press Refresh Xbox app.");
            }

            await ScanAsync(false);
        }

        #endregion
    }
}
