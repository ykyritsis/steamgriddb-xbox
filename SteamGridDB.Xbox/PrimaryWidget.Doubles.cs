using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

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

            // Only the name says so: the player is asked before the copy goes
            public bool IsGuess;
        }

        // The same words, also when written together: "TrackmaniaTurbo"
        private const double sameTitle = 0.98;

        private List<DoubleGame> doubles = new List<DoubleGame>();

        /// <summary>
        /// Finds them. Where the Xbox app shows only the added one, the other is left out here as well. Only when it shows
        /// the launcher's own is there a second one to remove. What it shows is in its catalog; without that everything stays.
        /// </summary>
        private async Task SortOutDoublesAsync(List<GameEntry> games)
        {
            var found = new List<DoubleGame>();

            try
            {
                XboxCatalog catalog = await XboxCatalog.ReadAsync();

                if (catalog.IsKnown)
                {
                    List<CustomGameEntry> entries = (await CustomLibraryWriter.GetEntriesAsync()).Where(e => !StreamLink.IsStreamed(e)).ToList();
                    List<ScannedGame> installed = entries.Count == 0 ? new List<ScannedGame>() : await Task.Run(() => LauncherLibraries.Read());
                    List<string> kept = AppSettings.KeptDoubles;

                    foreach (CustomGameEntry entry in entries)
                    {
                        GameEntry added = games.FirstOrDefault(g => g.Platform == GamePlatform.Custom && string.Equals(g.XboxPlatformId, entry.Id, StringComparison.OrdinalIgnoreCase));

                        if (added == null)
                        {
                            continue;
                        }

                        string storeId = StoreIdOf(entry, installed, catalog);
                        GameEntry store = storeId == null ? null : games.FirstOrDefault(g => string.Equals(g.StoreId ?? (g.IsPendingInXboxApp ? "steam:" + g.ExternalPlatformId : null), storeId, StringComparison.OrdinalIgnoreCase));

                        if (store != null && !catalog.Shows(storeId))
                        {
                            games.Remove(store);
                        }
                        else if (store != null)
                        {
                            found.Add(new DoubleGame { Added = added, Store = store });
                        }
                        else if (storeId == null && LaunchTarget.GetFile(entry) != null && !kept.Contains(entry.Id, StringComparer.OrdinalIgnoreCase) &&
                            games.FirstOrDefault(g => g.StoreId != null && catalog.TitleOf(g.StoreId) is string title && TitleMatcher.Score(title, entry.Title) >= sameTitle) is GameEntry namesake)
                        {
                            found.Add(new DoubleGame { Added = added, Store = namesake, IsGuess = true });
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

        /// <summary>Puts the doubles at the top of the list for Fix, once it is known which games are there at all.</summary>
        private void MarkDoubles()
        {
            // Without Steam's details the Xbox app drops its Steam games at the next start, and the copy is all there is
            doubles.RemoveAll(d => d.Store.IsMissing || d.Store.NotShown || steamUnreadable && d.Store.Platform == GamePlatform.Steam);

            foreach (DoubleGame pair in doubles)
            {
                pair.IsGuess &= !pair.Added.IsMissing;
                pair.Added.IsDouble = true;
            }

            missingGames.RemoveAll(m => doubles.Any(d => d.Added.XboxPlatformId == m.Id));
        }

        /// <summary>Asks about copies that only have the same name. One that is kept is not brought up again.</summary>
        private async Task<List<DoubleGame>> AskAboutDoublesAsync()
        {
            var going = new List<DoubleGame>();

            foreach (DoubleGame pair in doubles.ToList())
            {
                if (pair.IsGuess)
                {
                    ContentDialog ask = CreateDialog(
                        $"{pair.Store.Name} is there twice",
                        $"One comes from {pair.Store.PlatformLabel}, the other was added from this device. Remove the added one? No game files are deleted.",
                        "Remove");
                    ask.CloseButtonText = "Keep both";

                    if (!await ConfirmAsync(ask))
                    {
                        AppSettings.KeptDoubles = AppSettings.KeptDoubles.Append(pair.Added.XboxPlatformId).ToList();
                        pair.Added.IsDouble = false;
                        doubles.Remove(pair);

                        continue;
                    }
                }

                going.Add(pair);
            }

            return going;
        }

        /// <summary>
        /// The launcher's game an added entry starts, as "steam:730"; null when it starts something else. An entry without a
        /// link starts a program: that is the same game only in that game's folder and with its title, as a mod can be there too.
        /// </summary>
        private static string StoreIdOf(CustomGameEntry entry, List<ScannedGame> installed, XboxCatalog catalog)
        {
            if (Launchers.StoreIdOfLink(entry.ExecutableCommandArgs) is string linked)
            {
                return linked;
            }

            string program = LaunchTarget.GetFile(entry);
            ScannedGame game = string.IsNullOrEmpty(program) ? null : installed.FirstOrDefault(g => g.StoreIds.Any(Launchers.IsFoundByXboxApp) && LauncherLibraries.IsInside(program, g.InstallFolder) &&
                TitleMatcher.Score(g.RawName, entry.Title) >= sameTitle);

            return game?.StoreIds.FirstOrDefault(catalog.Shows) ?? game?.StoreIds.FirstOrDefault(Launchers.IsFoundByXboxApp);
        }

        /// <summary>The Steam game an added entry starts; null when it starts something else.</summary>
        private static string SteamIdOf(CustomGameEntry entry)
        {
            string id = Launchers.StoreIdOfLink(entry.ExecutableCommandArgs);

            return id != null && id.StartsWith("steam:", StringComparison.Ordinal) ? id.Substring("steam:".Length) : null;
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
