using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Search;
using Windows.Storage.Streams;
using Windows.UI.Core;
using Windows.UI.ViewManagement.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;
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
    // Loading the Xbox app library: store manifests, custom apps and watching for changes.
    public sealed partial class PrimaryWidget
    {
        private async Task<StorageFolder> GetThirdPartyLibrariesFolderAsync()
        {
            try
            {
                // Try to get folder directly with broadFileSystemAccess permission
                return await StorageFolder.GetFolderFromPathAsync(ThirdPartyLibrariesPath);
            }
            catch (UnauthorizedAccessException)
            {
                // Access denied - user needs to grant permission in Windows Settings
                return null;
            }
            catch (FileNotFoundException)
            {
                // Directory doesn't exist
                throw new DirectoryNotFoundException($"ThirdPartyLibraries folder not found at: {ThirdPartyLibrariesPath}");
            }
            catch
            {
                // Other error
                return null;
            }
        }

        private async Task LoadGameEntriesAsync()
        {
            await CoverSourceStore.EnsureLoadedAsync();

            // Refreshing while a load is in progress used to interleave two loads into one list
            if (IsBusy)
            {
                return;
            }

            IsBusy = true;

            try
            {
                GameEntries.Clear();
                onScreen.Clear();
                offScreen.Clear();
                coverFileNames.Clear();
                RefreshDisplayedEntries();
                StatusText.Text = "Attempting to access ThirdPartyLibraries...";
                InstructionsPanel.Visibility = Visibility.Collapsed;
                GameEntriesListView.Visibility = Visibility.Visible;

                StorageFolder thirdPartyFolder;

                try
                {
                    thirdPartyFolder = await GetThirdPartyLibrariesFolderAsync();
                }
                catch (DirectoryNotFoundException)
                {
                    StatusText.Text = "ThirdPartyLibraries folder was not found. Make sure games are added to the Xbox app.";
                    GameEntriesListView.Visibility = Visibility.Collapsed;

                    return;
                }

                if (thirdPartyFolder == null)
                {
                    StatusText.Text = "Access denied. Please grant file system permission.";
                    InstructionsPanel.Visibility = Visibility.Visible;
                    GameEntriesListView.Visibility = Visibility.Collapsed;

                    return;
                }

                await WaitingRemovals.EnsureLoadedAsync();

                // The Xbox app is closed now, so what was removed while it was open can go without anyone noticing
                if (WaitingRemovals.Count + WaitingRemovals.CoverCount > 0 && await CustomLibraryWriter.GetRunningProcessCountAsync() == 0)
                {
                    try
                    {
                        await CustomLibraryWriter.ApplyWaitingRemovalsAsync();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Could not finish the removals: {ex.Message}");
                    }
                }

                // Get all subdirectories (as a copy - the live listing changes when the Xbox app writes files)
                List<StorageFolder> folders = await StorageSnapshot.GetAsync(async () => await thirdPartyFolder.GetFoldersAsync());

                string directoryNames = string.Join(", ", folders.Select(f => f.Name));
                StatusText.Text = $"Found {folders.Count} director{(folders.Count == 1 ? "y" : "ies")} ({directoryNames}). Reading manifests...";

                List<GameEntry> tmpGameList = new List<GameEntry>();
                int unreadableEntries = 0;

                foreach (StorageFolder folder in folders)
                {
                    GamePlatform platform = GamePlatformHelper.FromXboxDirectory(folder.Name);

                    List<KeyValuePair<string, IJsonValue>> gameCacheEntries;

                    try
                    {
                        JsonObject gameCache = await ReadGameCacheAsync(folder);

                        if (gameCache == null)
                        {
                            continue;
                        }

                        gameCacheEntries = StorageSnapshot.Copy(gameCache).Where(e => platform != GamePlatform.Custom || !WaitingRemovals.Contains(e.Key, false)).ToList();

                        if (platform == GamePlatform.Custom)
                        {
                            UseWaitingCovers(gameCacheEntries, false);
                            lostAddedGames = await AddedGamesWatch.CheckAsync(gameCacheEntries);
                        }
                    }
                    catch (Exception ex)
                    {
                        // One store's manifest must never stop the others from loading
                        System.Diagnostics.Debug.WriteLine($"Could not read the {folder.Name} manifest: {ex.Message}");

                        continue;
                    }

                    // Every entry is processed on its own: previously one unexpected error (a locked image file,
                    // a number where a string was expected...) silently dropped every remaining game in that store,
                    // which is why the number of games found changed from one refresh to the next.
                    foreach (KeyValuePair<string, IJsonValue> entry in gameCacheEntries)
                    {
                        if (entry.Key == "version" || entry.Value.ValueType != JsonValueType.Object)
                        {
                            continue;
                        }

                        try
                        {
                            GameEntry game = await CreateGameEntryAsync(folder, platform, entry.Value.GetObject());

                            if (game != null)
                            {
                                tmpGameList.Add(game);
                            }
                        }
                        catch (Exception ex)
                        {
                            unreadableEntries++;

                            System.Diagnostics.Debug.WriteLine($"Error reading entry {entry.Key} in {folder.Name}: {ex.Message}");
                        }
                    }
                }

                await Launchers.StartHelperAsync();
                int pendingSteamGames = await AddPendingSteamGamesAsync(tmpGameList, folders);

                try
                {
                    using (SteamGridDbClient sgdbClient = CreateSteamGridDbClient())
                    {
                        await ResolveGameNamesAsync(sgdbClient, tmpGameList);
                    }
                }
                catch (Exception ex)
                {
                    // Names are a nice-to-have: always show the games that were found
                    System.Diagnostics.Debug.WriteLine($"Could not resolve game names: {ex.Message}");
                }

                // Custom apps from the Xbox app's "Apps" tab: their names are already known, so no lookups
                List<GameEntry> apps = await LoadCustomAppsAsync();

                await SortOutDoublesAsync(tmpGameList);
                await MarkMissingAsync(tmpGameList);
                await MarkShownAsync(tmpGameList);

                // Sort games alphabetically by name, with "Unknown" at the end, then apps
                List<GameEntry> sortedGames = tmpGameList
                    .OrderBy(g => g.Name == unknownName ? 1 : 0)
                    .ThenBy(g => g.Name)
                    .Concat(apps.OrderBy(a => a.Name))
                    .ToList();

                foreach (GameEntry game in sortedGames)
                {
                    GameEntries.Add(game);
                }

                ShowOptiScalerGames();
                RefreshDisplayedEntries();
                ShowFixNote();

                ListedTitles = tmpGameList.Where(g => !g.IsPendingInXboxApp && g.Name != unknownName).Select(g => g.Name).ToList();

                int gameCount = tmpGameList.Count;
                string status = $"Found {gameCount} game{(gameCount == 1 ? string.Empty : "s")}" +
                    (apps.Count > 0 ? $" and {apps.Count} app{(apps.Count == 1 ? string.Empty : "s")}" : string.Empty);

                if (pendingSteamGames > 0 && !steamUnreadable)
                {
                    status += $", {pendingSteamGames} new Steam game{(pendingSteamGames == 1 ? " is" : "s are")} not in the Xbox app yet (it adds them when it restarts)";
                }

                if (WaitingRemovals.Count + WaitingRemovals.CoverCount > 0)
                {
                    status += ". The Xbox app gets your latest changes when you press Refresh Xbox app";
                }

                if (unreadableEntries > 0)
                {
                    status += $", {unreadableEntries} manifest entr{(unreadableEntries == 1 ? "y" : "ies")} could not be read";
                }

                if (string.IsNullOrEmpty(AppSettings.SteamGridDbApiKey))
                {
                    status += ". Add a SteamGridDB API key in Settings for automatic matching";
                }

                StatusText.Text = status;

                int movedCovers = await MoveCoversToCurrentNamesAsync();

                if (movedCovers > 0)
                {
                    StatusText.Text = status + $". Moved {movedCovers} of your cover{(movedCovers == 1 ? string.Empty : "s")} to the Xbox app's new file names - {restartHint}";
                }

                string looked = await LookAfterCoversAsync();

                if (movedCovers == 0 || looked != null)
                {
                    StatusText.Text = looked == null ? status : $"{status}. {looked}";
                }

                await WatchManifestsAsync(thirdPartyFolder);
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;

                // Shows the empty-tab hint now that loading has finished
                RefreshDisplayedEntries();

                // Pick up a library change that arrived while busy (no-op when nothing changed)
                ReloadIfPending();

                // Only now, because games the Xbox app lists are not offered again
                var _ = AddGames.LibraryLoadedAsync(this);
            }
        }

        /// <summary>
        /// Remembers the state of the manifests just loaded and starts watching them, so games the Xbox app adds or
        /// removes while the widget is open show up without a manual refresh.
        /// </summary>
        private async Task WatchManifestsAsync(StorageFolder thirdPartyFolder)
        {
            try
            {
                loadedManifestSignature = await GetManifestSignatureAsync(thirdPartyFolder);

                if (manifestQuery != null)
                {
                    return;
                }

                QueryOptions options = new QueryOptions(CommonFileQuery.DefaultQuery, new[] { manifestFileExtension })
                {
                    FolderDepth = FolderDepth.Deep,
                    IndexerOption = IndexerOption.DoNotUseIndexer
                };

                // Asked for here: a page whose window has closed cannot even tell its dispatcher any more
                CoreDispatcher dispatcher = Dispatcher;
                manifestsChanged = (s, a) => ManifestsChanged(dispatcher);

                manifestQuery = thirdPartyFolder.CreateFileQueryWithOptions(options);
                manifestQuery.ContentsChanged += manifestsChanged;

                // Change notifications only start once the query has been run
                await manifestQuery.GetFilesAsync();

                // The custom apps list is in a separate folder, so it needs its own watcher
                try
                {
                    StorageFolder appsFolder = await CustomLibraryWriter.GetAppsFolderAsync();

                    appsManifestQuery = appsFolder.CreateFileQueryWithOptions(new QueryOptions(CommonFileQuery.DefaultQuery, new[] { manifestFileExtension })
                    {
                        FolderDepth = FolderDepth.Shallow,
                        IndexerOption = IndexerOption.DoNotUseIndexer
                    });
                    appsManifestQuery.ContentsChanged += manifestsChanged;

                    await appsManifestQuery.GetFilesAsync();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Could not watch the custom apps list: {ex.Message}");
                }

                manifestDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                manifestDebounceTimer.Tick += ManifestDebounceTimer_Tick;

                // Steam installs do not touch the Xbox app's files, so look at Steam's own list now and then
                steamCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(steamCheckSeconds) };
                steamCheckTimer.Tick += SteamCheckTimer_Tick;
                steamCheckTimer.Start();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not watch manifests: {ex.Message}");
            }
        }

        // Since Xbox app 2701 cover files carry a version: steam_730_v2.png instead of steam_730.png
        private static readonly System.Text.RegularExpressions.Regex coverVersionSuffix = new System.Text.RegularExpressions.Regex(
            @"_v(\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        // Image file names per store folder, listed once per load
        private readonly Dictionary<string, List<string>> coverFileNames = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Returns the cover file name the Xbox app uses for a game: the highest-versioned file that exists
        /// (steam_730_v2.png), or, when the game has no cover yet, a name following the folder's current naming.
        /// The first game of a launcher has no others to go by: then the other launchers' folders tell. Only where those
        /// have nothing but plain names (an older Xbox app) it is the plain name, steam_730.png.
        /// </summary>
        private async Task<string> ResolveCoverFileNameAsync(StorageFolder folder, string baseName)
        {
            List<string> names = await ReadCoverFileNamesAsync(folder);
            int bestVersion = 0;
            string bestName = null;
            Dictionary<int, int> folderVersions = new Dictionary<int, int>();

            foreach (string name in names)
            {
                string stem = Path.GetFileNameWithoutExtension(name);
                System.Text.RegularExpressions.Match match = coverVersionSuffix.Match(stem);

                if (!match.Success || !int.TryParse(match.Groups[1].Value, out int version))
                {
                    continue;
                }

                folderVersions[version] = folderVersions.TryGetValue(version, out int count) ? count + 1 : 1;

                if (version > bestVersion && string.Equals(stem.Substring(0, match.Index), baseName, StringComparison.OrdinalIgnoreCase))
                {
                    bestVersion = version;
                    bestName = name;
                }
            }

            if (bestName != null)
            {
                return bestName;
            }

            // No cover for this game yet: use the version most covers in the folder have, if any
            int use = folderVersions.Count > 0
                ? folderVersions.OrderByDescending(v => v.Value).ThenByDescending(v => v.Key).First().Key
                : await ReadCoverVersionElsewhereAsync(folder);

            return use > 0 ? $"{baseName}_v{use}{imageExtension}" : baseName + imageExtension;
        }

        private async Task<List<string>> ReadCoverFileNamesAsync(StorageFolder folder)
        {
            if (!coverFileNames.TryGetValue(folder.Path, out List<string> names))
            {
                names = (await StorageSnapshot.GetAsync(async () => await folder.GetFilesAsync()))
                    .Select(f => f.Name)
                    .Where(n => n.EndsWith(imageExtension, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                coverFileNames[folder.Path] = names;
            }

            return names;
        }

        /// <summary>The version in the cover names of the other launchers; 0 when the Xbox app uses plain names.</summary>
        private async Task<int> ReadCoverVersionElsewhereAsync(StorageFolder folder)
        {
            const int current = 2;

            try
            {
                var all = new List<string>();
                StorageFolder root = await StorageFolder.GetFolderFromPathAsync(ThirdPartyLibrariesPath);

                foreach (StorageFolder other in await StorageSnapshot.GetAsync(async () => await root.GetFoldersAsync()))
                {
                    // Games the player added have names of their own
                    if (!string.Equals(other.Path, folder.Path, StringComparison.OrdinalIgnoreCase) &&
                        !GamePlatformHelper.IsCustomLibrary(GamePlatformHelper.FromXboxDirectory(other.Name)))
                    {
                        all.AddRange(await ReadCoverFileNamesAsync(other));
                    }
                }

                int newest = all.Select(n => coverVersionSuffix.Match(Path.GetFileNameWithoutExtension(n)))
                    .Where(m => m.Success)
                    .Select(m => int.TryParse(m.Groups[1].Value, out int version) ? version : 0)
                    .DefaultIfEmpty(0)
                    .Max();

                return newest > 0 || all.Count > 0 ? newest : current;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not read the cover names of the other launchers: {ex.Message}");

                return current;
            }
        }

        /// <summary>
        /// For a versioned cover name (steam_730_v2.png) returns the name older Xbox app versions used (steam_730.png);
        /// null when the name is not versioned.
        /// </summary>
        private static string GetLegacyCoverFileName(string imageFileName)
        {
            string stem = Path.GetFileNameWithoutExtension(imageFileName ?? string.Empty);
            System.Text.RegularExpressions.Match match = coverVersionSuffix.Match(stem);

            return match.Success ? stem.Substring(0, match.Index) + Path.GetExtension(imageFileName) : null;
        }

        /// <summary>
        /// After the Xbox app switched to versioned cover names it shows its own new covers and ignores the old files,
        /// which is where earlier customisations live. This re-applies each saved custom cover (the old .new file) under
        /// the new name, once: the Xbox app's new cover is kept as the backup and the old .new file is removed.
        /// </summary>
        /// <returns>The number of covers moved.</returns>
        private async Task<int> MoveCoversToCurrentNamesAsync()
        {
            int moved = 0;

            foreach (GameEntry game in GameEntries.ToList())
            {
                try
                {
                    string imageFileName = Path.GetFileName(game.ImageFilePath ?? string.Empty);
                    string legacyFileName = GetLegacyCoverFileName(imageFileName);

                    if (legacyFileName == null || game.ImageFolder == null || GamePlatformHelper.IsCustomLibrary(game.Platform))
                    {
                        continue;
                    }

                    // Already customised under the new name, or never customised
                    if (await game.ImageFolder.TryGetItemAsync(GetSiblingFileName(imageFileName, newImageExtension)) != null ||
                        !(await game.ImageFolder.TryGetItemAsync(GetSiblingFileName(legacyFileName, newImageExtension)) is StorageFile legacyNew))
                    {
                        continue;
                    }

                    StatusText.Text = $"Moving your cover for {game.Name} to the Xbox app's new file name...";

                    if (await ReplaceImageCoreAsync(game, await FileIO.ReadBufferAsync(legacyNew), false))
                    {
                        await legacyNew.DeleteAsync();
                        moved++;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Could not move the cover for {game.Name}: {ex.Message}");
                }
            }

            return moved;
        }

        // Steam keeps its game details where the Xbox app does not look, and they could not be put back for it
        private bool steamUnreadable;

        // Games the player added that the Xbox app dropped by itself
        private List<KeyValuePair<string, JsonObject>> lostAddedGames = new List<KeyValuePair<string, JsonObject>>();

        private const int steamCheckSeconds = 90;
        private DispatcherTimer steamCheckTimer;

        // The Steam games installed when the library was last loaded, to notice new installs and removals
        private string loadedSteamSignature;

        /// <summary>
        /// Adds Steam games that are installed but that the Xbox app has not listed yet, so they show up here straight
        /// after installing. The Xbox app only scans Steam when it starts; until then these rows are marked as pending,
        /// and a cover chosen for one is written to the file the Xbox app will use for it.
        /// </summary>
        /// <returns>The number of pending games added.</returns>
        private async Task<int> AddPendingSteamGamesAsync(List<GameEntry> games, List<StorageFolder> storeFolders)
        {
            int added = 0;

            try
            {
                StorageFolder steamImages = storeFolders.FirstOrDefault(f => GamePlatformHelper.FromXboxDirectory(f.Name) == GamePlatform.Steam);
                StorageFolder steamFolder = await SteamLibraryScanner.FindSteamFolderAsync(AppSettings.SteamPath);

                if (steamFolder == null)
                {
                    loadedSteamSignature = null;

                    return 0;
                }

                List<InstalledSteamGame> installed = await SteamLibraryScanner.GetInstalledGamesAsync(steamFolder);
                loadedSteamSignature = GetSteamSignature(installed);
                steamUnreadable = !await SteamLibraryScanner.LetXboxAppReadAsync(steamFolder);

                // Without the Xbox app's Steam folder there is nowhere to put a cover yet
                if (steamImages == null)
                {
                    return 0;
                }

                HashSet<string> listed = new HashSet<string>(games.Where(g => g.Platform == GamePlatform.Steam).Select(g => g.ExternalPlatformId));
                List<string> customLaunchArguments = await CustomLibraryWriter.GetExistingLaunchArgumentsAsync();

                foreach (InstalledSteamGame game in installed)
                {
                    // Already listed by the Xbox app, or added as a custom entry that launches it through Steam
                    if (listed.Contains(game.AppId) || customLaunchArguments.Any(args => LaunchesSteamApp(args, game.AppId)))
                    {
                        continue;
                    }

                    string imageFileName = await ResolveCoverFileNameAsync(steamImages, $"steam_{game.AppId}");
                    bool hasImage = false;

                    if (await steamImages.TryGetItemAsync(imageFileName) is StorageFile imageFile)
                    {
                        try
                        {
                            hasImage = await HasPictureAsync(imageFile);
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"Could not load image {imageFileName}: {ex.Message}");
                        }
                    }

                    games.Add(new GameEntry
                    {
                        Name = game.Name,
                        XboxPlatformId = game.AppId,
                        ExternalPlatformId = game.AppId,
                        ImageFileName = !hasImage ? "Not found" : imageFileName,
                        ImageFilePath = Path.Combine(steamImages.Path, imageFileName),
                        ImageFolder = steamImages,
                        Platform = GamePlatform.Steam,
                        AddedDate = DateTime.Now,
                        HasImage = hasImage,
                        HasBackup = await steamImages.TryGetItemAsync(GetSiblingFileName(imageFileName, backupImageExtension)) != null,
                        IsCustomised = await steamImages.TryGetItemAsync(GetSiblingFileName(imageFileName, newImageExtension)) != null,
                        IsPendingInXboxApp = true,
                        NotShown = true
                    });

                    added++;
                }
            }
            catch (Exception ex)
            {
                // Never let the Steam scan stop the Xbox app's own list from loading
                System.Diagnostics.Debug.WriteLine($"Could not check Steam for new games: {ex.Message}");
            }

            return added;
        }

        private static string GetSteamSignature(IEnumerable<InstalledSteamGame> installed)
        {
            return string.Join(",", installed.Select(g => g.AppId).OrderBy(id => id, StringComparer.Ordinal));
        }

        /// <summary>
        /// Reloads the list when a Steam game was installed or removed since the last load.
        /// </summary>
        private async void SteamCheckTimer_Tick(object sender, object e)
        {
            if (IsBusy || HubPage.Current?.IsShown == false || GridSelectionPanel.Visibility == Visibility.Visible || GameSearchPanel.Visibility == Visibility.Visible)
            {
                return;
            }

            try
            {
                StorageFolder steamFolder = await SteamLibraryScanner.FindSteamFolderAsync(AppSettings.SteamPath);

                if (steamFolder == null || GetSteamSignature(await SteamLibraryScanner.GetInstalledGamesAsync(steamFolder)) == loadedSteamSignature)
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not check Steam for changes: {ex.Message}");

                return;
            }

            // Something else may have started while Steam was being read
            if (!IsBusy)
            {
                await LoadGameEntriesAsync();
            }
        }

        private async void ManifestsChanged(CoreDispatcher dispatcher)
        {
            try
            {
                // Raised on a background thread, often several times per write - restart the debounce timer on the UI thread
                await dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    manifestDebounceTimer?.Stop();
                    manifestDebounceTimer?.Start();
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());   // the widget's window closed at that moment
            }
        }

        /// <summary>Game Bar can close the widget and open a new one in the same program: the old page must not go on watching.</summary>
        private void StopWatching()
        {
            if (manifestQuery != null)
            {
                manifestQuery.ContentsChanged -= manifestsChanged;
            }

            if (appsManifestQuery != null)
            {
                appsManifestQuery.ContentsChanged -= manifestsChanged;
            }

            manifestQuery = appsManifestQuery = null;   // the next load starts again
            manifestDebounceTimer?.Stop();
            steamCheckTimer?.Stop();
        }

        private async void ManifestDebounceTimer_Tick(object sender, object e)
        {
            manifestDebounceTimer.Stop();

            await ReloadIfManifestsChangedAsync();
        }

        /// <summary>
        /// Reloads the library if a manifest changed since the last load. Waits while busy or while a panel is open.
        /// </summary>
        private async Task ReloadIfManifestsChangedAsync()
        {
            if (IsBusy || fixing || GridSelectionPanel.Visibility == Visibility.Visible || GameSearchPanel.Visibility == Visibility.Visible)
            {
                manifestReloadPending = true;

                return;
            }

            manifestReloadPending = false;

            try
            {
                StorageFolder thirdPartyFolder = await GetThirdPartyLibrariesFolderAsync();

                // The widget's own artwork writes also raise change events; only manifest changes matter
                if (thirdPartyFolder == null || await GetManifestSignatureAsync(thirdPartyFolder) == loadedManifestSignature)
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not check manifests: {ex.Message}");

                return;
            }

            await LoadGameEntriesAsync();
        }

        private async void ReloadIfPending()
        {
            if (manifestReloadPending)
            {
                await ReloadIfManifestsChangedAsync();
            }

            UpdateForceRestartButton();
        }

        /// <summary>
        /// Size and modification time of every store manifest, as one comparable string.
        /// </summary>
        private static async Task<string> GetManifestSignatureAsync(StorageFolder thirdPartyFolder)
        {
            List<string> parts = new List<string>();

            foreach (StorageFolder folder in await StorageSnapshot.GetAsync(async () => await thirdPartyFolder.GetFoldersAsync()))
            {
                if (await folder.TryGetItemAsync($"{folder.Name}{manifestFileExtension}") is StorageFile manifestFile)
                {
                    Windows.Storage.FileProperties.BasicProperties properties = await manifestFile.GetBasicPropertiesAsync();

                    parts.Add($"{folder.Name}:{properties.Size}:{properties.DateModified.UtcTicks}");
                }
            }

            // The custom apps list lives outside ThirdPartyLibraries
            try
            {
                StorageFolder appsFolder = await CustomLibraryWriter.GetAppsFolderAsync();

                if (await appsFolder.TryGetItemAsync($"{appsFolder.Name}{manifestFileExtension}") is StorageFile appsManifest)
                {
                    Windows.Storage.FileProperties.BasicProperties properties = await appsManifest.GetBasicPropertiesAsync();

                    parts.Add($"apps:{properties.Size}:{properties.DateModified.UtcTicks}");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not check the custom apps list: {ex.Message}");
            }

            return string.Join("|", parts);
        }

        /// <summary>
        /// Reads the custom apps the user added in the Xbox app's "Apps" tab. They use the custom games format, but live in
        /// a separate list. The built-in launcher tiles on that tab ship inside the Xbox app's package and cannot be changed.
        /// </summary>
        private async Task<List<GameEntry>> LoadCustomAppsAsync()
        {
            List<GameEntry> apps = new List<GameEntry>();

            try
            {
                StorageFolder appsFolder = await CustomLibraryWriter.GetAppsFolderAsync();
                JsonObject appCache = await ReadGameCacheAsync(appsFolder);

                if (appCache == null)
                {
                    return apps;
                }

                List<KeyValuePair<string, IJsonValue>> appEntries = StorageSnapshot.Copy(appCache);
                UseWaitingCovers(appEntries, true);

                foreach (KeyValuePair<string, IJsonValue> entry in appEntries)
                {
                    if (entry.Key == "version" || entry.Value.ValueType != JsonValueType.Object || WaitingRemovals.Contains(entry.Key, true))
                    {
                        continue;
                    }

                    try
                    {
                        GameEntry app = await CreateGameEntryAsync(appsFolder, GamePlatform.App, entry.Value.GetObject());

                        if (app != null)
                        {
                            apps.Add(app);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Error reading custom app {entry.Key}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                // Older Xbox app versions have no apps list
                System.Diagnostics.Debug.WriteLine($"Could not read custom apps: {ex.Message}");
            }

            return apps;
        }

        /// <summary>Covers moved to the widget's own file while the Xbox app was open are shown already.</summary>
        private static void UseWaitingCovers(List<KeyValuePair<string, IJsonValue>> entries, bool apps)
        {
            foreach (KeyValuePair<string, IJsonValue> entry in entries)
            {
                if (entry.Value.ValueType == JsonValueType.Object && WaitingRemovals.PathFor(entry.Key, apps) is string path)
                {
                    entry.Value.GetObject()["imagePath"] = JsonValue.CreateStringValue(path);
                }
            }
        }

        /// <summary>
        /// Reads a store's manifest and returns its gameCache object, retrying when the Xbox app is in the middle of writing it.
        /// </summary>
        private static async Task<JsonObject> ReadGameCacheAsync(StorageFolder folder)
        {
            string manifestFileName = $"{folder.Name}{manifestFileExtension}";

            for (int attempt = 1; attempt <= manifestReadAttempts; attempt++)
            {
                try
                {
                    if (!(await folder.TryGetItemAsync(manifestFileName) is StorageFile manifestFile))
                    {
                        // Manifest file doesn't exist in this directory
                        return null;
                    }

                    string jsonContent = await FileIO.ReadTextAsync(manifestFile);

                    if (string.IsNullOrWhiteSpace(jsonContent))
                    {
                        // The Xbox app leaves empty manifests for stores with no games
                        return null;
                    }

                    if (JsonObject.TryParse(jsonContent, out JsonObject root))
                    {
                        return root.TryGetValue("gameCache", out IJsonValue gameCache) && gameCache.ValueType == JsonValueType.Object
                            ? gameCache.GetObject()
                            : null;
                    }

                    // Invalid JSON usually means the file was caught half-written
                    System.Diagnostics.Debug.WriteLine($"Manifest {manifestFileName} is not valid JSON (attempt {attempt})");
                }
                catch (Exception ex)
                {
                    // Typically a sharing violation while the Xbox app writes the file
                    System.Diagnostics.Debug.WriteLine($"Could not read {manifestFileName} (attempt {attempt}): {ex.Message}");
                }

                await Task.Delay(300 * attempt);
            }

            return null;
        }

        /// <summary>
        /// Builds a game entry from one manifest entry. Game names are resolved separately.
        /// </summary>
        private async Task<GameEntry> CreateGameEntryAsync(StorageFolder folder, GamePlatform platform, JsonObject entryObject)
        {
            // Get the ID from the "id" property (not from the key)
            string entryId = GetJsonString(entryObject, "id");

            if (string.IsNullOrEmpty(entryId))
            {
                return null;
            }

            // addedDate is normally a string, but accept a number too
            long.TryParse(GetJsonString(entryObject, "addedDate"), out long timestamp);

            string imageFilePath = null;
            StorageFolder imageFolder = null;

            if (GamePlatformHelper.IsCustomLibrary(platform)) // Custom games and apps store the full image path
            {
                imageFilePath = GetJsonString(entryObject, "imagePath");

                if (!string.IsNullOrEmpty(imageFilePath))
                {
                    try
                    {
                        imageFolder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(imageFilePath));
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Image folder for custom game {entryId} is not accessible: {ex.Message}");
                    }
                }
            }
            else // Image filename is based on ID
            {
                imageFilePath = Path.Combine(ThirdPartyLibrariesPath, folder.Name, await ResolveCoverFileNameAsync(folder, entryId.Replace(":", "_")));
                imageFolder = folder;
            }

            string imageFileName = string.IsNullOrEmpty(imageFilePath) ? "No image path" : Path.GetFileName(imageFilePath);
            bool hasImage = false;
            bool hasBackup = false;
            bool isCustomised = false;

            if (imageFolder != null)
            {
                isCustomised = await imageFolder.TryGetItemAsync(GetSiblingFileName(imageFileName, newImageExtension)) != null;
                hasBackup = await imageFolder.TryGetItemAsync(GetSiblingFileName(imageFileName, backupImageExtension)) != null;

                if (await imageFolder.TryGetItemAsync(imageFileName) is StorageFile imageFile)
                {
                    try
                    {
                        hasImage = await HasPictureAsync(imageFile);
                    }
                    catch (Exception ex)
                    {
                        // Locked or corrupt image - still list the game so it can be fixed
                        System.Diagnostics.Debug.WriteLine($"Could not load image {imageFileName}: {ex.Message}");
                    }
                }
                else
                {
                    imageFileName = "Not found";
                }
            }

            string gameName = unknownName;
            string xboxPlatformId;
            string externalPlatformId;

            if (GamePlatformHelper.IsCustomLibrary(platform))
            {
                gameName = GetJsonString(entryObject, "title") ?? unknownName;
                xboxPlatformId = entryId;
                externalPlatformId = Path.Combine(GetJsonString(entryObject, "installLocation") ?? string.Empty, GetJsonString(entryObject, "executableName") ?? string.Empty);
            }
            else
            {
                xboxPlatformId = entryId.Substring(entryId.IndexOf(':') + 1);
                externalPlatformId = xboxPlatformId;

                if (platform == GamePlatform.Epic)
                {
                    // For Epic, entryId format is "epic:namespace:ID"
                    string[] parts = entryId.Split(':');

                    if (parts.Length >= 3)
                    {
                        externalPlatformId = parts[2];
                    }
                }
            }

            return new GameEntry
            {
                Name = gameName,
                XboxPlatformId = xboxPlatformId,
                ExternalPlatformId = externalPlatformId,
                ImageFileName = imageFileName,
                ImageFilePath = imageFilePath,
                ImageFolder = imageFolder,
                Platform = platform,
                AddedDate = DateTimeOffset.FromUnixTimeMilliseconds(timestamp).LocalDateTime,
                HasImage = hasImage,
                HasBackup = hasBackup,
                IsCustomised = isCustomised
            };
        }
    }
}
