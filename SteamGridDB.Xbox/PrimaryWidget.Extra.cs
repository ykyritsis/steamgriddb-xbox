using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.UI.Xaml.Controls;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.Stores;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    /// <summary>
    /// Epic, GOG, Amazon, Heroic and Irori games as games of one's own in the Xbox app (see ExtraLaunchers). Off until turned on.
    /// </summary>
    public sealed partial class PrimaryWidget
    {
        // Installed games of those launchers that are not in the Xbox app. Fix offers them
        private List<ScannedGame> gamesToAdd = new List<ScannedGame>();

        private static Task<List<ScannedGame>> ReadExtraGamesAsync() => AppSettings.UseExtraLaunchers
            ? Task.Run(() => ExtraLaunchers.Read(RecompLauncherLibrary.UserProfile, ApplicationData.Current.LocalCacheFolder.Path))
            : Task.FromResult(new List<ScannedGame>());

        /// <summary>Short and the same every time: Windows keeps at most 8 KB of it.</summary>
        private static string ShortKey(ScannedGame game)
        {
            uint hash = 2166136261;

            foreach (char c in game.Key.ToLowerInvariant())
            {
                hash = unchecked((hash ^ c) * 16777619);
            }

            return hash.ToString("x8");
        }

        private async Task FindGamesToAddAsync(List<GameEntry> games, XboxCatalog catalog)
        {
            gamesToAdd = new List<ScannedGame>();

            if (!AppSettings.UseExtraLaunchers)
            {
                return;
            }

            try
            {
                List<ScannedGame> installed = await ReadExtraGamesAsync();
                List<CustomGameEntry> entries = await CustomLibraryWriter.GetEntriesAsync();
                var titles = new HashSet<string>(games.Where(g => g.Platform != GamePlatform.App && !g.IsMissing)
                    .Select(g => StoreArtworkClient.NormaliseTitle(g.Name)).Where(t => t.Length > 0));

                // One that was uninstalled since counts as new when it comes back
                List<string> answered = AppSettings.ExtraGamesAnswered, still = answered.Intersect(installed.Select(ShortKey)).ToList();

                if (installed.Count > 0 && still.Count < answered.Count)
                {
                    AppSettings.ExtraGamesAnswered = still;
                }

                gamesToAdd = installed.Where(g => !still.Contains(ShortKey(g)) && !g.StoreIds.Any(catalog.Shows) &&
                        !entries.Any(e => ExtraLaunchers.Starts(e, g)) && !titles.Contains(StoreArtworkClient.NormaliseTitle(g.RawName)))
                    .OrderBy(g => g.RawName, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not look for games of other launchers: {ex.Message}");
            }
        }

        /// <summary>Asks whether to add them. An answer counts for good, also when the player removes the game later.</summary>
        private async Task<List<ScannedGame>> AskAboutGamesToAddAsync()
        {
            List<ScannedGame> games = gamesToAdd.ToList();

            if (games.Count == 0)
            {
                return games;
            }

            ContentDialog ask = CreateDialog(
                $"Add {Count(games.Count, "game")}?",
                string.Join("\n", games.Take(6).Select(g => $"{g.RawName} ({g.Source})")) + (games.Count > 6 ? $"\nand {games.Count - 6} more" : string.Empty) +
                    "\n\nThe Xbox app can't find these itself, so they are added as games of your own. Experimental.",
                "Add");
            ask.CloseButtonText = "Leave out";

            if (!await ConfirmAsync(ask))
            {
                RememberAnswer(games);
                games.Clear();
            }

            return games;
        }

        private void RememberAnswer(List<ScannedGame> games)
        {
            AppSettings.ExtraGamesAnswered = AppSettings.ExtraGamesAnswered.Union(games.Select(ShortKey)).ToList();
            gamesToAdd = gamesToAdd.Except(games).ToList();
        }

        /// <returns>The number of games that are in the Xbox app's list now.</returns>
        private async Task<int> AddGamesAsync(List<ScannedGame> games)
        {
            StorageFolder images = await CustomLibraryWriter.GetImagesFolderAsync();
            var entries = new List<CustomGameEntry>();

            using (SteamGridDbClient client = CreateSteamGridDbClient())
            {
                foreach (ScannedGame game in games)
                {
                    StatusText.Text = $"Finding a cover for {game.RawName} ({entries.Count + 1}/{games.Count})...";
                    ExeCandidate program = game.LauncherPath == null ? game.Executables.FirstOrDefault() : null;
                    var entry = new CustomGameEntry { Title = game.RawName };

                    if (LaunchTarget.Apply(entry, program?.Path ?? game.LauncherPath, program != null ? program.Arguments : game.LauncherArguments))
                    {
                        // Before the entry, so the Xbox app has the cover as soon as it reads the game
                        entry.ImagePath = await LibraryCoverProvider.SaveCoverAsync(game, game.RawName, program?.Path, true, client, images);
                        entries.Add(entry);
                    }
                }
            }

            StatusText.Text = $"Adding {Count(entries.Count, "game")}...";
            List<string> added = await CustomLibraryWriter.AddEntriesAsync(entries);

            // The Xbox app can save its own list over it within seconds
            await Task.Delay(3000);
            int kept = await CustomLibraryWriter.CountEntriesAsync(added);

            if (kept == games.Count)
            {
                RememberAnswer(games);
            }

            return kept;
        }

        /// <summary>The switch in Settings. Turning it on again is also how to be asked again.</summary>
        internal async Task UseExtraLaunchersAsync(bool on)
        {
            AppSettings.UseExtraLaunchers = on;
            AppSettings.ExtraGamesAnswered = new List<string>();
            await ReadAgainAsync();
        }
    }
}
