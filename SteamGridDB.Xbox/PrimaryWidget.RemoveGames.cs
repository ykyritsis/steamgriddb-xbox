using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Steam;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // Finding the games that are not installed any more.
    public sealed partial class PrimaryWidget
    {
        private sealed class RemovalRow
        {
            public string Id, Title;
            public bool IsMissing;
        }

        private List<RemovalRow> missingGames = new List<RemovalRow>();

        /// <summary>
        /// Marks the games that are not installed any more, and offers to remove the ones the player added. The Xbox app takes
        /// those it found itself off its list on its own.
        /// </summary>
        private async Task MarkMissingAsync(List<GameEntry> games)
        {
            var missing = new List<RemovalRow>();

            try
            {
                HashSet<string> steam = await GetKnownSteamIdsAsync();

                foreach (RemovalRow row in (await CheckAddedGamesAsync(steam)).Where(r => r.IsMissing))
                {
                    GameEntry game = games.FirstOrDefault(g => g.Platform == GamePlatform.Custom && string.Equals(g.XboxPlatformId?.Trim('{', '}'), row.Id.Trim('{', '}'), StringComparison.OrdinalIgnoreCase));

                    if (game != null)
                    {
                        game.IsMissing = true;
                        missing.Add(row);
                    }
                }

                foreach (GameEntry game in games.Where(g => steam != null && g.Platform == GamePlatform.Steam && !g.IsPendingInXboxApp && !string.IsNullOrEmpty(g.ExternalPlatformId) && !steam.Contains(g.ExternalPlatformId)))
                {
                    game.IsMissing = true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not look for uninstalled games: {ex.Message}");
            }

            missingGames = missing.OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private async Task<List<RemovalRow>> CheckAddedGamesAsync(HashSet<string> steam)
        {
            List<ScannedGame> recomps = await Task.Run(() =>
            {
                try
                {
                    return RecompLauncherLibrary.IsInstalled ? RecompLauncherLibrary.Read(out List<string> _) : null;
                }
                catch (Exception)
                {
                    return null;
                }
            });

            // No games at all is more likely a list that could not be read
            List<AddedGame> games = AddedGameChecker.Check(await CustomLibraryWriter.GetEntriesAsync(), recomps?.Count > 0 ? recomps : null, await ReadExtraGamesAsync());
            var rows = new List<RemovalRow>();

            foreach (AddedGame game in games)
            {
                string problem = game.Problem;

                if (problem == null && steam != null && SteamIdOf(game.Entry) is string id && !steam.Contains(id))
                {
                    problem = "no longer installed in Steam";
                }

                rows.Add(new RemovalRow
                {
                    Id = game.Entry.Id,
                    Title = game.Entry.Title,
                    // A game on a drive that is unplugged right now is not gone
                    IsMissing = problem != null && !problem.EndsWith("is not connected", StringComparison.Ordinal)
                });
            }

            await Task.Run(() => FindMoved(games, recomps));

            return rows;
        }

        /// <summary>App IDs Steam has, or null when Steam's list could not be read (then nothing is called missing).</summary>
        private static async Task<HashSet<string>> GetKnownSteamIdsAsync()
        {
            try
            {
                StorageFolder folder = await SteamLibraryScanner.FindSteamFolderAsync(AppSettings.SteamPath);

                return folder == null ? null : await SteamLibraryScanner.GetKnownIdsAsync(folder);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
