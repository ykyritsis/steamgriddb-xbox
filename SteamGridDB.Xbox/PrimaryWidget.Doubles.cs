using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Stores;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // Games that are in the Xbox app twice: once added by the player, once found by the Xbox app itself in a launcher.
    public sealed partial class PrimaryWidget
    {
        private sealed class DoubleGame
        {
            public GameEntry Added, Store;
        }

        private List<DoubleGame> doubles = new List<DoubleGame>();

        /// <summary>
        /// Finds them. Where the Xbox app shows only the added one, the other is left out here as well. Only when it shows
        /// both is there a second one to remove. What it shows is in a list it keeps; without that list everything stays.
        /// </summary>
        private async Task SortOutDoublesAsync(List<GameEntry> games)
        {
            var found = new List<DoubleGame>();

            try
            {
                string path = CustomLibraryWriter.LocalStatePath + @"\catalog\third-party.json";
                HashSet<string> shown = await Task.Run(() => ReadShownGames(NativeFiles.ReadText(path)));

                if (shown.Count > 0)
                {
                    List<CustomGameEntry> entries = (await CustomLibraryWriter.GetEntriesAsync()).Where(e => shown.Contains(e.Id) && !StreamLink.IsStreamed(e)).ToList();
                    List<ScannedGame> installed = entries.Count == 0 ? new List<ScannedGame>() : await Task.Run(() => LauncherLibraries.Read());

                    foreach (CustomGameEntry entry in entries)
                    {
                        // Only an added game that does nothing but start this very game of the launcher
                        if (!(StoreIdOf(entry, installed, shown) is string storeId))
                        {
                            continue;
                        }

                        int colon = storeId.IndexOf(':');
                        GamePlatform platform = GamePlatformHelper.FromXboxDirectory(storeId.Substring(0, colon));
                        string id = storeId.Substring(colon + 1);
                        GameEntry added = games.FirstOrDefault(g => g.Platform == GamePlatform.Custom && string.Equals(g.XboxPlatformId, entry.Id, StringComparison.OrdinalIgnoreCase));
                        GameEntry store = games.FirstOrDefault(g => g.Platform == platform && string.Equals(g.ExternalPlatformId, id, StringComparison.OrdinalIgnoreCase));

                        if (added == null || store == null)
                        {
                            continue;
                        }

                        if (shown.Contains(storeId))
                        {
                            found.Add(new DoubleGame { Added = added, Store = store });
                        }
                        else
                        {
                            games.Remove(store);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not look for double games: {ex.Message}");
            }

            doubles = found;
        }

        /// <summary>
        /// The launcher's game an added entry starts, as "steam:730"; null when it starts something else. An entry without a
        /// link starts a program: that is the same game only in that game's folder and with its title, as a mod can be there too.
        /// </summary>
        private static string StoreIdOf(CustomGameEntry entry, List<ScannedGame> installed, HashSet<string> shown)
        {
            if (Launchers.StoreIdOfLink(entry.ExecutableCommandArgs) is string linked)
            {
                return linked;
            }

            string program = LaunchTarget.GetFile(entry);
            ScannedGame game = string.IsNullOrEmpty(program) ? null : installed.FirstOrDefault(g => g.StoreIds.Any(Launchers.IsFoundByXboxApp) && LauncherLibraries.IsInside(program, g.InstallFolder) &&
                StoreArtworkClient.NormaliseTitle(g.RawName) == StoreArtworkClient.NormaliseTitle(entry.Title));

            return game?.StoreIds.FirstOrDefault(shown.Contains) ?? game?.StoreIds.FirstOrDefault(Launchers.IsFoundByXboxApp);
        }

        /// <summary>The Steam game an added entry starts; null when it starts something else.</summary>
        private static string SteamIdOf(CustomGameEntry entry)
        {
            string id = Launchers.StoreIdOfLink(entry.ExecutableCommandArgs);

            return id != null && id.StartsWith("steam:", StringComparison.Ordinal) ? id.Substring("steam:".Length) : null;
        }

        private static HashSet<string> ReadShownGames(string json)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (JsonObject.TryParse(json ?? string.Empty, out JsonObject root) && root.TryGetValue("items", out IJsonValue items) && items.ValueType == JsonValueType.Array)
            {
                foreach (JsonObject item in items.GetArray().Where(i => i.ValueType == JsonValueType.Object).Select(i => i.GetObject()))
                {
                    if (GetJsonString(item, "storeId") is string id)
                    {
                        ids.Add(id);
                    }
                }
            }

            return ids;
        }

        /// <summary>The cover of the copy that goes moves to the one that stays, unless that has one the player chose.</summary>
        private async Task KeepCoverOfAddedAsync(DoubleGame pair)
        {
            if (!pair.Added.HasImage || pair.Added.ImageFolder == null || pair.Store.IsCustomised || pair.Store.HasBackup || pair.Store.HasImage && !pair.Added.IsCustomised)
            {
                return;
            }

            try
            {
                if (await pair.Added.ImageFolder.TryGetItemAsync(Path.GetFileName(pair.Added.ImageFilePath ?? string.Empty)) is StorageFile cover)
                {
                    await ReplaceImageCoreAsync(pair.Store, await FileIO.ReadBufferAsync(cover), false);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not keep the cover of {pair.Added.Name}: {ex.Message}");
            }
        }
    }
}
