using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.System;
using Windows.System.Diagnostics;

namespace SteamGridDB.Xbox.Services.Xbox
{
    /// <summary>
    /// A custom game entry to add to the Xbox app library.
    /// </summary>
    public class CustomGameEntry
    {
        /// <summary>Key in the library; null for an entry that has not been added yet.</summary>
        public string Id { get; set; }
        public string Title { get; set; }
        public string InstallLocation { get; set; }
        public string ExecutableName { get; set; }
        public string ExecutableCommandArgs { get; set; }
        public string ImagePath { get; set; }
    }

    /// <summary>
    /// Adds entries to the Xbox app's custom library - the same manifest its "Add games to library" feature writes.
    /// </summary>
    /// <remarks>
    /// Format and pitfalls as documented by https://github.com/izzyjade06/xbox-rom-manager:
    /// - entries are keyed by a braced GUID and need id, title, installLocation, executableName,
    ///   executableCommandArgs, imagePath and addedDate;
    /// - every entry must have imagePath (an empty string is fine), otherwise the Xbox app ignores the whole custom library;
    /// - the Xbox app keeps the library in memory and saves over the file, so it must not be running while writing.
    /// </remarks>
    public static class CustomLibraryWriter
    {
        public const string XboxAppPackageFamilyName = "Microsoft.GamingApp_8wekyb3d8bbwe";

        private const string customFolderName = "CustomLibraryManagement";
        private const string backupFolderName = "CustomLibraryBackups";
        private const int backupsToKeep = 10;

        // Every change reads, edits and writes back the whole library
        private static readonly SemaphoreSlim writeGate = new SemaphoreSlim(1, 1);

        private static async Task<T> RunExclusiveAsync<T>(Func<Task<T>> change)
        {
            await writeGate.WaitAsync();

            try
            {
                return await change();
            }
            finally
            {
                writeGate.Release();
            }
        }

        public static string LocalStatePath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            @"AppData\Local\Packages", XboxAppPackageFamilyName, "LocalState");

        /// <summary>
        /// Folder where the Xbox app keeps images for custom library entries.
        /// </summary>
        public static async Task<StorageFolder> GetImagesFolderAsync()
        {
            StorageFolder localState = await StorageFolder.GetFolderFromPathAsync(LocalStatePath);
            StorageFolder customFolder = await localState.CreateFolderAsync(customFolderName, CreationCollisionOption.OpenIfExists);

            return await customFolder.CreateFolderAsync("Images", CreationCollisionOption.OpenIfExists);
        }

        /// <summary>
        /// Reads every custom entry's launch arguments, to find entries that already exist.
        /// </summary>
        public static async Task<List<string>> GetExistingLaunchArgumentsAsync()
        {
            JsonObject gameCache = GetGameCache(await ReadManifestAsync());

            return gameCache
                .Where(e => e.Key != "version" && e.Value.ValueType == JsonValueType.Object)
                .Select(e => e.Value.GetObject().GetNamedString("executableCommandArgs", string.Empty))
                .ToList();
        }

        /// <summary>
        /// Reads every custom game (title, program and launch arguments), to recognise games that were added before.
        /// </summary>
        public static async Task<List<CustomGameEntry>> GetEntriesAsync(bool apps = false)
        {
            JsonObject gameCache = GetGameCache(await ReadManifestAsync(apps));

            return gameCache
                .Where(e => e.Key != "version" && e.Value.ValueType == JsonValueType.Object)
                .Select(e => ReadEntry(e.Key, e.Value.GetObject()))
                .ToList();
        }

        /// <summary>
        /// Adds the entries to the manifest, backing the current file up first. Returns the IDs of the added entries.
        /// </summary>
        public static Task<List<string>> AddEntriesAsync(IEnumerable<CustomGameEntry> entries, bool apps = false) => RunExclusiveAsync(() => AddEntriesCoreAsync(entries, apps));

        private static async Task<List<string>> AddEntriesCoreAsync(IEnumerable<CustomGameEntry> entries, bool apps)
        {
            StorageFolder folder = await GetManifestFolderAsync(apps);
            JsonObject root = await ReadManifestAsync(apps) ?? CreateEmptyManifest();

            await BackupManifestAsync(folder, apps);

            if (!root.ContainsKey("gameCache") || root["gameCache"].ValueType != JsonValueType.Object)
            {
                root["gameCache"] = new JsonObject { ["version"] = JsonValue.CreateNumberValue(1) };
            }

            JsonObject gameCache = root.GetNamedObject("gameCache");
            var addedIds = new List<string>();

            foreach (CustomGameEntry entry in entries)
            {
                string id = "{" + Guid.NewGuid().ToString() + "}";

                gameCache[id] = new JsonObject
                {
                    ["id"] = JsonValue.CreateStringValue(id),
                    ["title"] = JsonValue.CreateStringValue(entry.Title),
                    ["installLocation"] = JsonValue.CreateStringValue(entry.InstallLocation),
                    ["executableName"] = JsonValue.CreateStringValue(entry.ExecutableName),
                    ["executableCommandArgs"] = JsonValue.CreateStringValue(entry.ExecutableCommandArgs ?? string.Empty),
                    ["imagePath"] = JsonValue.CreateStringValue(entry.ImagePath ?? string.Empty),
                    ["addedDate"] = JsonValue.CreateStringValue(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString())
                };

                addedIds.Add(id);
            }

            // One entry without imagePath makes the Xbox app drop the whole custom library
            foreach (KeyValuePair<string, IJsonValue> existing in gameCache)
            {
                if (existing.Value.ValueType == JsonValueType.Object && !existing.Value.GetObject().ContainsKey("imagePath"))
                {
                    existing.Value.GetObject()["imagePath"] = JsonValue.CreateStringValue(string.Empty);
                }
            }

            await CommitAsync(folder, root, apps);

            return addedIds;
        }

        /// <summary>
        /// Puts back games the Xbox app dropped, exactly as they were (same id, cover, play time), backing the manifest up
        /// first. Games still there are left alone.
        /// </summary>
        /// <returns>The number put back.</returns>
        public static Task<int> RestoreEntriesAsync(List<KeyValuePair<string, JsonObject>> entries) => RunExclusiveAsync(async () =>
        {
            StorageFolder folder = await GetManifestFolderAsync();
            JsonObject root = await ReadManifestAsync() ?? CreateEmptyManifest();

            if (!root.ContainsKey("gameCache") || root["gameCache"].ValueType != JsonValueType.Object)
            {
                root["gameCache"] = new JsonObject { ["version"] = JsonValue.CreateNumberValue(1) };
            }

            JsonObject gameCache = root.GetNamedObject("gameCache");
            int restored = 0;

            foreach (KeyValuePair<string, JsonObject> entry in entries.Where(e => !gameCache.ContainsKey(e.Key)))
            {
                JsonObject game = JsonObject.Parse(entry.Value.Stringify());

                // One entry without imagePath makes the Xbox app drop the whole custom library
                if (!game.ContainsKey("imagePath"))
                {
                    game["imagePath"] = JsonValue.CreateStringValue(string.Empty);
                }

                gameCache[entry.Key] = game;
                restored++;
            }

            if (restored > 0)
            {
                await BackupManifestAsync(folder);
                await CommitAsync(folder, root, false);
            }

            return restored;
        });

        private static CustomGameEntry ReadEntry(string id, JsonObject entry) => new CustomGameEntry
        {
            Id = id,
            Title = entry.GetNamedString("title", string.Empty),
            InstallLocation = entry.GetNamedString("installLocation", string.Empty),
            ExecutableName = entry.GetNamedString("executableName", string.Empty),
            ExecutableCommandArgs = entry.GetNamedString("executableCommandArgs", string.Empty)
        };

        /// <summary>
        /// Changes the title and program of existing custom games, backing the manifest up first. Everything else in
        /// the entries (cover, play time, date added) is kept.
        /// </summary>
        /// <returns>The number of entries that were found and changed.</returns>
        public static Task<int> UpdateEntriesAsync(List<CustomGameEntry> changes) => RunExclusiveAsync(() => UpdateEntriesCoreAsync(changes));

        private static async Task<int> UpdateEntriesCoreAsync(List<CustomGameEntry> changes)
        {
            StorageFolder folder = await GetManifestFolderAsync();
            JsonObject root = await ReadManifestAsync();
            JsonObject gameCache = GetGameCache(root);
            int changed = 0;

            foreach (CustomGameEntry change in changes)
            {
                JsonObject entry = FindEntry(gameCache, change.Id);

                if (entry == null)
                {
                    continue;
                }

                entry["title"] = JsonValue.CreateStringValue(change.Title);
                entry["installLocation"] = JsonValue.CreateStringValue(change.InstallLocation);
                entry["executableName"] = JsonValue.CreateStringValue(change.ExecutableName);
                entry["executableCommandArgs"] = JsonValue.CreateStringValue(change.ExecutableCommandArgs ?? string.Empty);
                changed++;
            }

            if (changed > 0)
            {
                await BackupManifestAsync(folder);
                await CommitAsync(folder, root, false);
            }

            return changed;
        }

        /// <summary>
        /// Whether the library still holds the given changes (the Xbox app can undo them from its memory).
        /// </summary>
        public static async Task<bool> HasEntriesAsync(List<CustomGameEntry> expected)
        {
            List<CustomGameEntry> current = await GetEntriesAsync();

            return expected.All(e => current.Any(c => c.Id == e.Id && c.Title == e.Title && c.InstallLocation == e.InstallLocation &&
                c.ExecutableName == e.ExecutableName && c.ExecutableCommandArgs == (e.ExecutableCommandArgs ?? string.Empty)));
        }

        /// <summary>
        /// Points an existing custom entry at a new image file, backing the manifest up first.
        /// </summary>
        /// <returns>False if no entry with that ID exists.</returns>
        /// <param name="apps">True for an entry in the custom apps list, false for the custom games list.</param>
        public static Task<bool> SetImagePathAsync(string entryId, string imagePath, bool apps = false) => RunExclusiveAsync(() => SetImagePathCoreAsync(entryId, imagePath, apps));

        private static async Task<bool> SetImagePathCoreAsync(string entryId, string imagePath, bool apps)
        {
            StorageFolder folder = await GetManifestFolderAsync(apps);
            JsonObject root = await ReadManifestAsync(apps);
            JsonObject entry = FindEntry(GetGameCache(root), entryId);

            if (entry == null)
            {
                return false;
            }

            LastChangeWaits = false;

            // Not in front of the player: the Xbox app gets it with its next restart
            if (IsHelperAvailable && await GetRunningProcessCountAsync() != 0)
            {
                string key = GetGameCache(root).FirstOrDefault(e => e.Value.ValueType == JsonValueType.Object && e.Value.GetObject() == entry).Key ?? entryId;

                await WaitingRemovals.SetPathAsync(key, imagePath, apps);
                LastChangeWaits = true;

                return true;
            }

            await BackupManifestAsync(folder, apps);

            entry["imagePath"] = JsonValue.CreateStringValue(imagePath);

            await CommitAsync(folder, root, apps);

            return true;
        }

        /// <summary>
        /// Removes custom entries, backing the manifest up first, and deletes the cover files this widget created for
        /// them (names starting with sgdbx-). Covers the Xbox app made itself are left alone.
        /// </summary>
        /// <param name="entryIds">IDs of the entries to remove.</param>
        /// <param name="apps">True for the custom apps list, false for the custom games list.</param>
        /// <returns>The number of entries removed.</returns>
        public static async Task<int> RemoveEntriesAsync(IEnumerable<string> entryIds, bool apps = false)
        {
            HashSet<string> wanted = new HashSet<string>(entryIds, StringComparer.OrdinalIgnoreCase);

            return await RemoveWhereAsync((key, entry) => wanted.Contains(key) || wanted.Contains(entry.GetNamedString("id", string.Empty)), apps);
        }

        /// <summary>
        /// Launch arguments of the custom games this widget adds for Steam games.
        /// </summary>
        public const string SteamLaunchPrefix = "steam://rungameid/";

        private static Task<int> RemoveWhereAsync(Func<string, JsonObject, bool> shouldRemove, bool apps) => RunExclusiveAsync(() => RemoveWhereCoreAsync(shouldRemove, apps));

        private static async Task<int> RemoveWhereCoreAsync(Func<string, JsonObject, bool> shouldRemove, bool apps)
        {
            StorageFolder folder = await GetManifestFolderAsync(apps);
            JsonObject root = await ReadManifestAsync(apps);
            JsonObject gameCache = GetGameCache(root);

            List<KeyValuePair<string, JsonObject>> doomed = gameCache
                .Where(e => e.Key != "version" && e.Value.ValueType == JsonValueType.Object)
                .Select(e => new KeyValuePair<string, JsonObject>(e.Key, e.Value.GetObject()))
                .Where(e => shouldRemove(e.Key, e.Value))
                .ToList();

            if (doomed.Count == 0)
            {
                return 0;
            }

            LastRemovalWaits = false;

            // Removed on purpose, so never offered back as lost
            if (!apps)
            {
                await AddedGamesWatch.ForgetAsync(doomed.Select(e => e.Key));
            }

            // -1 means it cannot be told: then it may be open
            if (IsHelperAvailable && await GetRunningProcessCountAsync() != 0)
            {
                await WaitingRemovals.AddAsync(doomed.Select(e => new KeyValuePair<string, string>(e.Key, e.Value.GetNamedString("imagePath", string.Empty))), apps);
                LastRemovalWaits = true;

                return doomed.Count;
            }

            await BackupManifestAsync(folder, apps);

            foreach (KeyValuePair<string, JsonObject> entry in doomed)
            {
                gameCache.Remove(entry.Key);
            }

            await CommitAsync(folder, root, apps);

            foreach (KeyValuePair<string, JsonObject> entry in doomed)
            {
                await DeleteCoverAsync(entry.Value.GetNamedString("imagePath", string.Empty));
            }

            return doomed.Count;
        }

        /// <summary>Whether the last cover change is still to reach the Xbox app, because that was open.</summary>
        public static bool LastChangeWaits { get; private set; }

        /// <summary>Whether the last removal is still to be done in the Xbox app itself, because that was open.</summary>
        public static bool LastRemovalWaits { get; private set; }

        /// <summary>
        /// Takes the games removed earlier out of the Xbox app's own lists. Restarts the Xbox app when it is open, so only
        /// call this when the player asked for that or when it is closed.
        /// </summary>
        /// <returns>True when that happened, false when there was nothing to do or it did not work.</returns>
        public static Task<bool> ApplyWaitingRemovalsAsync() => RunExclusiveAsync(async () =>
        {
            await WaitingRemovals.EnsureLoadedAsync();
            bool done = false;

            foreach (bool apps in new[] { false, true })
            {
                if (WaitingRemovals.CountOf(apps) == 0)
                {
                    continue;
                }

                StorageFolder folder = await GetManifestFolderAsync(apps);
                JsonObject root = await ReadManifestAsync(apps);

                if (root != null)
                {
                    await BackupManifestAsync(folder, apps);
                    await CommitAsync(folder, root, apps);
                    done |= LastCommitUsedHelper;
                }
            }

            return done;
        });

        /// <summary>Only covers this widget made: the Xbox app's own files are not ours to remove.</summary>
        private static async Task DeleteCoverAsync(string imagePath)
        {
            if (string.IsNullOrEmpty(imagePath) || !System.IO.Path.GetFileName(imagePath).StartsWith("sgdbx-", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            foreach (string extension in new[] { System.IO.Path.GetExtension(imagePath), ".new", ".bak" })
            {
                string path = System.IO.Path.ChangeExtension(imagePath, extension);

                try
                {
                    Artwork.ArtworkFileLock.Unlock(path);
                    StorageFile file = await StorageFile.GetFileFromPathAsync(path);
                    await file.DeleteAsync();
                }
                catch (Exception)
                {
                    // Already gone
                }
            }
        }

        /// <summary>
        /// Returns the image path currently stored for a custom entry, or null if the entry does not exist.
        /// </summary>
        public static async Task<string> GetImagePathAsync(string entryId, bool apps = false)
        {
            JsonObject entry = FindEntry(GetGameCache(await ReadManifestAsync(apps)), entryId);

            return entry?.GetNamedString("imagePath", string.Empty);
        }

        /// <summary>
        /// Finds an entry by key, or by its "id" field (entries the Xbox app creates use unbraced GUIDs, ours braced ones).
        /// </summary>
        private static JsonObject FindEntry(JsonObject gameCache, string entryId)
        {
            if (string.IsNullOrEmpty(entryId))
            {
                return null;
            }

            if (gameCache.TryGetValue(entryId, out IJsonValue byKey) && byKey.ValueType == JsonValueType.Object)
            {
                return byKey.GetObject();
            }

            return gameCache
                .Where(e => e.Value.ValueType == JsonValueType.Object)
                .Select(e => e.Value.GetObject())
                .FirstOrDefault(e => string.Equals(e.GetNamedString("id", string.Empty), entryId, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Returns how many of the given entry IDs are currently in the manifest (to check the Xbox app did not save over them).
        /// </summary>
        public static async Task<int> CountEntriesAsync(IEnumerable<string> ids, bool apps = false)
        {
            JsonObject gameCache = GetGameCache(await ReadManifestAsync(apps));

            return ids.Count(id => gameCache.ContainsKey(id));
        }

        // Processes of the Xbox app's package that serve Game Bar rather than the app itself. They run whenever Game Bar
        // is open, so they never stay closed and must not be counted as "the Xbox app is still running".
        // XboxPcAppFT is restarted by Windows on demand. It keeps the custom library in memory once the Xbox app has
        // run: entries added to the file are picked up anyway, but edits and removals are undone from that memory
        // unless it is restarted before writing (tested on Xbox app 2612).
        private static readonly HashSet<string> gameBarHelperProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "XboxGameBarWidgets.exe",
            "XboxPcAppFT.exe"
        };

        private const string helperFolderName = "XboxLibraryHelper";
        private const string helperResultFileName = "result.txt";

        /// <summary>
        /// Whether Windows can run the XboxLibraryHelper companion (desktop editions of Windows).
        /// </summary>
        public static bool IsHelperAvailable => Windows.Foundation.Metadata.ApiInformation.IsApiContractPresent("Windows.ApplicationModel.FullTrustAppContract", 1, 0);

        /// <summary>
        /// Whether the last library change was applied by the companion (which restarts the Xbox app around it).
        /// </summary>
        public static bool LastCommitUsedHelper { get; private set; }

        /// <summary>
        /// Whether the companion left the Xbox app running after the last change.
        /// </summary>
        public static bool LastCommitReopenedXboxApp { get; private set; }

        /// <summary>
        /// Ends the Xbox app and opens it again. True when it is open again, false when it did not open, null when the
        /// companion could not be used and nothing has happened.
        /// </summary>
        /// <param name="connectEaAtStart">Also has the Xbox app connect to EA each time it starts.</param>
        public static Task<bool?> RestartXboxAppAsync(bool connectEaAtStart = false) => RunExclusiveAsync(() => RestartXboxAppCoreAsync(connectEaAtStart));

        private static async Task<bool?> RestartXboxAppCoreAsync(bool connectEaAtStart)
        {
            string text = await AskHelperAsync(20, connectEaAtStart ? new[] { "ea-at-start", "refresh" } : new[] { "refresh" });

            return text != null && text.StartsWith("ok", StringComparison.Ordinal) ? text.Contains("reopened=1") : (bool?)null;
        }

        /// <summary>
        /// Has the helper make EA games findable for the Xbox app (see Helper\Library\EaPlaces.cs). Windows may ask the
        /// player for permission. The Xbox app has to start again after it. False when it was not allowed.
        /// </summary>
        public static Task<bool> MakeEaPlacesAsync() => RunExclusiveAsync(async () => await AskHelperAsync(150, "ea-places") == "ok");

        /// <summary>Where the helper puts the installed apps and their icons, in the widget's own storage.</summary>
        public const string AppsFolder = helperFolderName + "/apps";

        /// <summary>Has the helper list the installed apps (see Helper\Library\InstalledApps.cs). Null when it did not.</summary>
        public static Task<StorageFolder> ListInstalledAppsAsync() => RunExclusiveAsync(async () =>
            await AskHelperAsync(45, "list-apps") != "ok" ? null : await StorageFolder.GetFolderFromPathAsync(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, AppsFolder.Replace('/', '\\'))));

        /// <summary>What the helper answers to these requests, or null when it does not.</summary>
        private static async Task<string> AskHelperAsync(int seconds, params string[] requests)
        {
            if (!IsHelperAvailable)
            {
                return null;
            }

            try
            {
                StorageFolder work = await ApplicationData.Current.LocalFolder.CreateFolderAsync(helperFolderName, CreationCollisionOption.OpenIfExists);

                if (await work.TryGetItemAsync(helperResultFileName) is StorageFile oldResult)
                {
                    await oldResult.DeleteAsync();
                }

                foreach (string request in requests)
                {
                    await work.CreateFileAsync(request, CreationCollisionOption.ReplaceExisting);
                }

                await Windows.ApplicationModel.FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync("Library");

                for (int attempt = 0; attempt < seconds * 4; attempt++)
                {
                    await Task.Delay(250);

                    if (await work.TryGetItemAsync(helperResultFileName) is StorageFile result)
                    {
                        string text;

                        try
                        {
                            text = await FileIO.ReadTextAsync(result);
                        }
                        catch (Exception)
                        {
                            continue;   // still being written
                        }

                        if (text.Length > 0)
                        {
                            return text;
                        }
                    }
                }

                foreach (string request in requests)
                {
                    if (await work.TryGetItemAsync(request) is StorageFile unread)
                    {
                        await unread.DeleteAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"The helper did not do '{string.Join(", ", requests)}': {ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// Saves a custom library manifest. The Xbox app keeps the library in memory in a background process
        /// (XboxPcAppFT) and saves that copy over the file, so the change only survives if the app and that process are
        /// restarted around it. The sandboxed widget cannot end them; the full-trust XboxLibraryHelper companion does,
        /// swapping the new file in and reopening the Xbox app if it was open. Falls back to writing directly.
        /// </summary>
        private static async Task CommitAsync(StorageFolder manifestFolder, JsonObject root, bool apps)
        {
            LastCommitUsedHelper = false;
            LastCommitReopenedXboxApp = false;

            string json = root.Stringify();

            if (IsHelperAvailable)
            {
                StorageFile pending = null;

                try
                {
                    StorageFolder work = await ApplicationData.Current.LocalFolder.CreateFolderAsync(helperFolderName, CreationCollisionOption.OpenIfExists);

                    if (await work.TryGetItemAsync(helperResultFileName) is StorageFile oldResult)
                    {
                        await oldResult.DeleteAsync();
                    }

                    pending = await work.CreateFileAsync(apps ? "apps.manifest" : "games.manifest", CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteTextAsync(pending, json);

                    await Windows.ApplicationModel.FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync("Library");

                    // The companion normally finishes in about a second
                    for (int attempt = 0; attempt < 80; attempt++)
                    {
                        await Task.Delay(250);

                        if (!(await work.TryGetItemAsync(helperResultFileName) is StorageFile result))
                        {
                            continue;
                        }

                        string text;

                        try
                        {
                            text = await FileIO.ReadTextAsync(result);
                        }
                        catch (Exception)
                        {
                            // Still being written
                            continue;
                        }

                        if (text.StartsWith("ok", StringComparison.Ordinal))
                        {
                            LastCommitUsedHelper = true;
                            LastCommitReopenedXboxApp = text.Contains("reopened=1");

                            foreach (string cover in await WaitingRemovals.DoneAsync(apps))
                            {
                                await DeleteCoverAsync(cover);
                            }

                            return;
                        }

                        System.Diagnostics.Debug.WriteLine($"XboxLibraryHelper reported: {text}");

                        break;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Could not use XboxLibraryHelper: {ex.Message}");
                }

                // Never leave a pending change behind for a later run to apply unexpectedly
                try
                {
                    if (pending != null)
                    {
                        await pending.DeleteAsync();
                    }
                }
                catch (Exception)
                {
                    // Already applied and removed by the companion
                }
            }

            StorageFile manifest = await manifestFolder.CreateFileAsync($"{customFolderName}.manifest", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(manifest, json);
        }

        private const string widgetsHostProcess = "XboxGameBarWidgets.exe";
        private const string xboxAppId = "Microsoft.Xbox.App";

        /// <summary>
        /// Opens the Xbox app again after its library was updated.
        /// </summary>
        public static async Task<bool> TryLaunchXboxAppAsync()
        {
            try
            {
                if (await AppDiagnosticInfo.RequestAccessAsync() == DiagnosticAccessStatus.Allowed)
                {
                    IList<AppDiagnosticInfo> infos = await AppDiagnosticInfo.RequestInfoForPackageAsync(XboxAppPackageFamilyName);
                    AppDiagnosticInfo app = infos.FirstOrDefault(i => (i.AppInfo?.AppUserModelId ?? string.Empty).EndsWith("!" + xboxAppId, StringComparison.OrdinalIgnoreCase));

                    if (app != null)
                    {
                        AppActivationResult result = await app.LaunchAsync();

                        if (result.ExtendedError == null)
                        {
                            return true;
                        }

                        System.Diagnostics.Debug.WriteLine($"Could not launch the Xbox app directly: {result.ExtendedError.Message}");
                    }
                }

                // The Xbox app registers this protocol; works without diagnostic access
                return await Launcher.LaunchUriAsync(new Uri("msxbox:"));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not reopen the Xbox app: {ex.Message}");

                return false;
            }
        }

        /// <summary>
        /// Whether a process is part of the Xbox app proper (window, tray icon...), which must be closed before writing.
        /// Anything not known to be a Game Bar helper counts, so a renamed app process is never ignored by mistake.
        /// </summary>
        private static bool IsLibraryProcess(ProcessDiagnosticInfo process)
        {
            return !gameBarHelperProcesses.Contains(process.ExecutableFileName ?? string.Empty);
        }

        /// <summary>
        /// Number of running Xbox app processes that must be closed (Game Bar helpers excluded), or -1 when that cannot
        /// be determined (no diagnostic access).
        /// </summary>
        public static async Task<int> GetRunningProcessCountAsync()
        {
            try
            {
                if (await AppDiagnosticInfo.RequestAccessAsync() != DiagnosticAccessStatus.Allowed)
                {
                    return -1;
                }

                IList<AppDiagnosticInfo> infos = await AppDiagnosticInfo.RequestInfoForPackageAsync(XboxAppPackageFamilyName);

                return infos.SelectMany(i => i.GetResourceGroups()).Sum(g => g.GetProcessDiagnosticInfos().Count(IsLibraryProcess));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not check whether the Xbox app is running: {ex.Message}");

                return -1;
            }
        }

        /// <summary>
        /// Tries to close the Xbox app so it does not overwrite the manifest. Needs the user to allow diagnostic access.
        /// </summary>
        /// <returns>True when the Xbox app is not running afterwards.</returns>
        public static async Task<bool> TryCloseXboxAppAsync()
        {
            try
            {
                if (await AppDiagnosticInfo.RequestAccessAsync() != DiagnosticAccessStatus.Allowed)
                {
                    return false;
                }

                IList<AppDiagnosticInfo> infos = await AppDiagnosticInfo.RequestInfoForPackageAsync(XboxAppPackageFamilyName);

                foreach (AppDiagnosticInfo info in infos)
                {
                    foreach (AppResourceGroupInfo group in info.GetResourceGroups())
                    {
                        // Restart the background helper as well (see gameBarHelperProcesses); only the process that
                        // hosts Xbox's own Game Bar widgets is left alone when it is in a group of its own
                        if (!group.GetProcessDiagnosticInfos().Any(p => !string.Equals(p.ExecutableFileName, widgetsHostProcess, StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }

                        AppExecutionStateChangeResult result = await group.StartTerminateAsync();

                        if (result.ExtendedError != null)
                        {
                            System.Diagnostics.Debug.WriteLine($"Could not close part of the Xbox app: {result.ExtendedError.Message}");
                        }
                    }
                }

                // A successful terminate request does not mean the processes are gone. The Xbox app runs several
                // (XboxPcAppCE, XboxPcTray...) and any one left running can save over the library, so only report
                // success once none are left.
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    if (await GetRunningProcessCountAsync() == 0)
                    {
                        return true;
                    }

                    await Task.Delay(500);
                }

                return false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not close the Xbox app: {ex.Message}");

                return false;
            }
        }

        /// <summary>
        /// Folder holding the custom apps list (the Xbox app's "Apps" tab). It is separate from the custom games list,
        /// which lives under ThirdPartyLibraries, but uses the same format and the same images folder.
        /// </summary>
        public static async Task<StorageFolder> GetAppsFolderAsync()
        {
            return await GetManifestFolderAsync(true);
        }

        private static async Task<StorageFolder> GetManifestFolderAsync(bool apps = false)
        {
            StorageFolder localState = await StorageFolder.GetFolderFromPathAsync(LocalStatePath);

            if (apps)
            {
                return await localState.CreateFolderAsync(customFolderName, CreationCollisionOption.OpenIfExists);
            }

            StorageFolder thirdParty = await localState.CreateFolderAsync("ThirdPartyLibraries", CreationCollisionOption.OpenIfExists);

            return await thirdParty.CreateFolderAsync(customFolderName, CreationCollisionOption.OpenIfExists);
        }

        private static async Task<JsonObject> ReadManifestAsync(bool apps = false)
        {
            StorageFolder folder = await GetManifestFolderAsync(apps);

            if (await folder.TryGetItemAsync($"{customFolderName}.manifest") is StorageFile file)
            {
                string json = await FileIO.ReadTextAsync(file);

                if (string.IsNullOrWhiteSpace(json))
                {
                    return null;
                }

                if (JsonObject.TryParse(json, out JsonObject root))
                {
                    // What the player removed is gone for the widget, and every change writes the list without it
                    await WaitingRemovals.EnsureLoadedAsync();
                    JsonObject games = GetGameCache(root);

                    foreach (string key in games.Keys.Where(k => WaitingRemovals.Contains(k, apps)).ToList())
                    {
                        games.Remove(key);
                    }

                    foreach (KeyValuePair<string, IJsonValue> entry in games.Where(e => e.Value.ValueType == JsonValueType.Object).ToList())
                    {
                        if (WaitingRemovals.PathFor(entry.Key, apps) is string path)
                        {
                            entry.Value.GetObject()["imagePath"] = JsonValue.CreateStringValue(path);
                        }
                    }

                    return root;
                }

                // Never overwrite a manifest we cannot understand
                throw new InvalidOperationException("The Xbox app's custom library file could not be read. Try again in a moment.");
            }

            return null;
        }

        private static JsonObject GetGameCache(JsonObject root)
        {
            if (root != null && root.TryGetValue("gameCache", out IJsonValue value) && value.ValueType == JsonValueType.Object)
            {
                return value.GetObject();
            }

            return new JsonObject();
        }

        private static JsonObject CreateEmptyManifest()
        {
            return new JsonObject
            {
                ["version"] = JsonValue.CreateNumberValue(1),
                ["provider"] = new JsonObject
                {
                    ["version"] = JsonValue.CreateNumberValue(1),
                    ["enabled"] = JsonValue.CreateBooleanValue(true)
                },
                ["gameCache"] = new JsonObject { ["version"] = JsonValue.CreateNumberValue(1) }
            };
        }

        /// <summary>
        /// Copies the current manifest into the widget's own storage, keeping the last few copies.
        /// </summary>
        private static async Task BackupManifestAsync(StorageFolder manifestFolder, bool apps = false)
        {
            if (!(await manifestFolder.TryGetItemAsync($"{customFolderName}.manifest") is StorageFile manifest))
            {
                return;
            }

            StorageFolder backups = await ApplicationData.Current.LocalFolder.CreateFolderAsync(backupFolderName, CreationCollisionOption.OpenIfExists);
            string prefix = apps ? "CustomApps" : customFolderName;

            await manifest.CopyAsync(backups, $"{prefix}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.manifest", NameCollisionOption.ReplaceExisting);

            IReadOnlyList<StorageFile> existing = await backups.GetFilesAsync();

            foreach (StorageFile old in existing.Where(f => f.Name.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.Name).Skip(backupsToKeep))
            {
                await old.DeleteAsync();
            }
        }
    }
}
