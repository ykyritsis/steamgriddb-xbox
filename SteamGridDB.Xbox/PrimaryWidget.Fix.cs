using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    /// <summary>
    /// Fix: one press repairs everything that is wrong. Which games the Xbox app really shows comes from its
    /// own catalog (XboxCatalog), not from its lists. It only asks before it removes a
    /// game that is not installed, or a copy that just has the same name.
    /// </summary>
    public sealed partial class PrimaryWidget
    {
        // Whether the Xbox app shows Steam games at all
        private bool xboxShowsSteam;

        // One Fix at a time: it goes through several steps that each wait for the library
        private bool fixing;

        // EA's games that come and go, and the games from Ubisoft Connect the Xbox app has not read yet
        private bool eaIsLate, ubisoftRestartTried;
        private int ubisoftNotShown;
        private List<string> eaHidden = new List<string>();

        // Games the Xbox app does not know yet, so they are in none of its lists. Fix brings them in
        private readonly List<GameEntry> notKnownYet = new List<GameEntry>();

        private IEnumerable<GameEntry> ComingBack => notKnownYet.Where(g => g.Platform != GamePlatform.Ubisoft || !ubisoftRestartTried);

        /// <summary>
        /// Marks each game by whether the Xbox app shows it. A list changed after the catalog was written is not judged:
        /// the Xbox app may simply not have caught up yet.
        /// </summary>
        private async Task MarkShownAsync(List<GameEntry> games)
        {
            XboxCatalog catalog = await XboxCatalog.ReadAsync();
            xboxShowsSteam = catalog.ShowsAnySteam;
            eaIsLate = await Launchers.IsEaLateAsync();
            eaHidden = await Launchers.GetHiddenEaGamesAsync();
            List<string> ubisoft = !catalog.IsKnown ? new List<string>() : (await Task.Run(() => LauncherLibraries.Read()))
                .Where(g => g.StoreIds.Any(id => id.StartsWith("ubi:", StringComparison.Ordinal)) && !g.StoreIds.Any(catalog.Shows))
                .Select(g => g.RawName).ToList();
            ubisoftNotShown = ubisoft.Count;
            notKnownYet.Clear();
            await FindGamesToAddAsync(games, catalog);

            foreach (GameEntry missing in ubisoft.Select(n => new GameEntry { Name = n, Platform = GamePlatform.Ubisoft, NotShown = true })
                .Concat(eaHidden.Select(n => new GameEntry { Name = n, Platform = GamePlatform.EA, NotShown = true })))
            {
                // Still in the Xbox app's own list from before: one row is enough
                GameEntry listed = games.FirstOrDefault(g => g.Platform == missing.Platform && string.Equals(g.Name, missing.Name, StringComparison.CurrentCultureIgnoreCase));

                if (listed != null)
                {
                    listed.NotShown = true;
                }
                else
                {
                    notKnownYet.Add(missing);
                }
            }

            ubisoftRestartTried &= ubisoftNotShown > 0;
            bool addedJudged = catalog.IsUpToDateWith(XboxCatalog.GamesManifestPath);
            bool steamJudged = catalog.IsUpToDateWith(XboxCatalog.SteamManifestPath);

            // Uninstalled, and the Xbox app does not show it either: nothing to see and nothing to do
            if (catalog.IsKnown && steamJudged)
            {
                games.RemoveAll(g => g.Platform == GamePlatform.Steam && g.IsMissing && !catalog.ShowsSteam(g.ExternalPlatformId));
            }

            foreach (GameEntry game in games.Where(g => !g.IsMissing && !g.IsPendingInXboxApp))
            {
                if (game.Platform == GamePlatform.Custom && addedJudged)
                {
                    game.NotShown = !catalog.ShowsAdded(game.XboxPlatformId);
                }
                else if (game.Platform == GamePlatform.Steam && steamJudged && !string.IsNullOrEmpty(game.ExternalPlatformId))
                {
                    game.NotShown = !catalog.ShowsSteam(game.ExternalPlatformId);
                }
            }
        }

        private List<GameEntry> NotShownSteamGames() => GameEntries
            .Where(g => g.Platform == GamePlatform.Steam && g.NotShown && !g.IsMissing && !string.IsNullOrEmpty(g.ExternalPlatformId))
            .ToList();

        /// <summary>
        /// Whether the Xbox app finds this game by itself when it starts again: it reads Steam only then. One it read and
        /// still left out has nothing it could start, and another restart does not change that.
        /// </summary>
        private bool RestartShows(GameEntry game) => !steamUnreadable && (!xboxShowsSteam || game.IsPendingInXboxApp && !AppSettings.SteamGamesLeftOut.Contains(game.ExternalPlatformId));

        private int UbisoftReturning => ubisoftRestartTried ? 0 : ubisoftNotShown;

        private List<KeyValuePair<string, JsonObject>> LostStillInstalled() => lostAddedGames.Where(g => AddedGamesWatch.ProgramExists(g.Value)).ToList();

        /// <summary>What Fix can put right, in a few words each. Nothing that it would not change.</summary>
        private List<string> WhatIsWrong()
        {
            // A game the Xbox app read and leaves out is its own choice, not something to fix
            int notShown = NotShownSteamGames().Count(RestartShows) + UbisoftReturning + eaHidden.Count + LostStillInstalled().Count;
            var wrong = new List<string>();

            if (notShown > 0)
            {
                wrong.Add($"{notShown} missing");
            }

            if (doubles.Count > 0)
            {
                wrong.Add(Count(doubles.Count, "double"));
            }

            int moved = movedGames.Count;

            if (moved > 0)
            {
                wrong.Add($"{moved} moved");
            }

            if (gamesToAdd.Count > 0)
            {
                wrong.Add($"{gamesToAdd.Count} to add");
            }

            if (missingGames.Count > moved)
            {
                wrong.Add($"{missingGames.Count - moved} not installed");
            }

            int bare = GameEntries.Count(LacksCoverToFind);

            if (bare > 0)
            {
                wrong.Add($"{bare} without a cover");
            }

            if (Launchers.RepairsOff)
            {
                wrong.Add("repairs are off");
            }

            if (eaIsLate)
            {
                wrong.Add("EA games come and go");
            }

            return wrong;
        }

        /// <summary>The Xbox app takes a few seconds to read Steam after it opened.</summary>
        private static async Task<bool> SteamShownAsync()
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                await Task.Delay(1000);

                if ((await XboxCatalog.ReadAsync()).ShowsAnySteam)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Reads the library again after a step, so the next one sees what the Xbox app shows now.</summary>
        private async Task ReadAgainAsync()
        {
            for (int i = 0; i < 150 && IsBusy; i++)
            {
                await Task.Delay(200);
            }

            await LoadGameEntriesAsync();
        }

        private static string Count(int count, string what) => $"{count} {what}{(count == 1 ? string.Empty : "s")}";

        /// <summary>
        /// Everything that is wrong, one after the other. Games come back first, because only then it shows which copies
        /// are not needed any more. Covers are last, once the games they are for are in.
        /// </summary>
        private async Task FixEverythingAsync()
        {
            var done = new List<string>();
            int moved = movedGames.Count;

            // First, so they do not count as gone below
            if (moved > 0)
            {
                await StepAsync($"Finding {Count(moved, "moved game")} again...", done, async () =>
                {
                    int repaired = await RepairMovedAsync();

                    return repaired > 0 ? $"{Count(repaired, "moved game")} found again" : null;
                });

                await ReadAgainAsync();
            }

            List<RemovalRow> gone = missingGames.ToList();

            // The one thing that is asked: such a game may be on a drive that is not connected now
            if (gone.Count > 0)
            {
                ContentDialog ask = CreateDialog(
                    $"Remove {Count(gone.Count, "game")} too?",
                    string.Join("\n", gone.Take(6).Select(r => r.Title)) + (gone.Count > 6 ? $"\nand {gone.Count - 6} more" : string.Empty) +
                        "\n\nThe program they start is not on this device any more.",
                    "Remove");
                ask.CloseButtonText = "Keep";

                if (!await ConfirmAsync(ask))
                {
                    gone.Clear();
                }
            }

            List<KeyValuePair<string, JsonObject>> back = LostStillInstalled();

            // Asked, because the Xbox app does not say whether it or the player took them out
            if (back.Count > 0)
            {
                ContentDialog ask = CreateDialog(
                    $"Put back {Count(back.Count, "game")}?",
                    string.Join("\n", back.Take(6).Select(g => g.Value.GetNamedString("title", "Unknown"))) + (back.Count > 6 ? $"\nand {back.Count - 6} more" : string.Empty) +
                        "\n\nYou added these, and they are not in the Xbox app any more.",
                    "Put back");
                ask.CloseButtonText = "Leave out";

                if (!await ConfirmAsync(ask))
                {
                    await AddedGamesWatch.ForgetAsync(back.Select(g => g.Key));
                    lostAddedGames = lostAddedGames.Except(back).ToList();
                    back.Clear();
                }
            }

            if (back.Count > 0)
            {
                await StepAsync($"Putting back {Count(back.Count, "game")}...", done, async () =>
                {
                    // Games whose files are gone stay out: the Xbox app would remove them again
                    await AddedGamesWatch.ForgetAsync(lostAddedGames.Except(back).Select(g => g.Key));
                    int restored = await CustomLibraryWriter.RestoreEntriesAsync(back);

                    return restored > 0 ? $"{Count(restored, "game")} put back" : null;
                });
            }

            List<ScannedGame> extra = await AskAboutGamesToAddAsync();

            if (extra.Count > 0)
            {
                await StepAsync($"Adding {Count(extra.Count, "game")}...", done, async () =>
                {
                    int added = await AddGamesAsync(extra);

                    return added > 0 ? $"{Count(added, "game")} added" : "the Xbox app did not take the games: close it and press Fix again";
                });
            }

            List<string> steam = NotShownSteamGames().Where(RestartShows).Select(g => g.ExternalPlatformId).Distinct().ToList();
            int eaGames = eaHidden.Count;

            if (eaGames > 0)
            {
                await StepAsync($"{Count(eaGames, "EA game")} to bring back. Windows may ask for permission...", done, async () =>
                {
                    if (!await CustomLibraryWriter.MakeEaPlacesAsync())
                    {
                        eaGames = 0;

                        return "EA games left out: Windows did not get permission";
                    }

                    return null;
                });
            }

            int missing = steam.Count + UbisoftReturning + eaGames;
            bool ea = eaIsLate, restarted = false;

            if (missing > 0 || ea)
            {
                await StepAsync(missing > 0 ? $"The Xbox app is looking for {Count(missing, "missing game")}..." : "Connecting EA to the Xbox app...", done, async () =>
                {
                    ubisoftRestartTried |= UbisoftReturning > 0;
                    restarted = await CustomLibraryWriter.RestartXboxAppAsync(ea) != null;

                    if (restarted && steam.Count > 0)
                    {
                        await SteamShownAsync();
                    }

                    if (restarted && ea)
                    {
                        await Task.Delay(1500);
                        await Launchers.StartHelperAsync(true);
                    }

                    return restarted && ea ? "EA games stay now" : null;
                });
            }

            if (restarted || back.Count + extra.Count > 0)
            {
                await ReadAgainAsync();
            }

            if (restarted && missing > 0)
            {
                List<string> still = NotShownSteamGames().Select(g => g.ExternalPlatformId).ToList();
                int found = Math.Max(0, missing - steam.Count(still.Contains) - ubisoftNotShown - (eaGames > 0 ? eaHidden.Count : 0));

                if (found > 0)
                {
                    done.Insert(0, $"{Count(found, "missing game")} found");
                }

                // Read by the Xbox app and left out: asking it again at every Fix would only close it for nothing
                if (xboxShowsSteam && !steamUnreadable)
                {
                    AppSettings.SteamGamesLeftOut = AppSettings.SteamGamesLeftOut.Union(steam.Where(still.Contains)).ToList();
                    ShowState();
                }
            }

            List<DoubleGame> twice = await AskAboutDoublesAsync();

            if (twice.Count > 0)
            {
                await StepAsync($"Showing {Count(twice.Count, "game")} once...", done, async () =>
                {
                    foreach (DoubleGame pair in twice)
                    {
                        await KeepCoverOfAddedAsync(pair);
                    }

                    int removed = await CustomLibraryWriter.RemoveEntriesAsync(twice.Select(d => d.Added.XboxPlatformId).ToList());

                    return removed > 0 ? $"{Count(removed, "double")} removed" : null;
                });
            }

            if (gone.Count > 0)
            {
                await StepAsync($"Removing {Count(gone.Count, "game")}...", done, async () =>
                {
                    int removed = await CustomLibraryWriter.RemoveEntriesAsync(gone.Select(r => r.Id).ToList());

                    return removed > 0 ? $"{removed} not installed removed" : null;
                });
            }

            if (twice.Count + gone.Count > 0)
            {
                await ReadAgainAsync();
            }

            if (GameEntries.Any(LacksCoverToFind))
            {
                int before = GameEntries.Count(LacksCover);
                await FixLibraryAsync(false, true);
                int covers = before - GameEntries.Count(LacksCover);

                if (covers > 0)
                {
                    done.Add($"{Count(covers, "cover")} found");
                }
            }

            int steamListed = GameEntries.Count(g => g.Platform == GamePlatform.Steam && !g.IsPendingInXboxApp);

            // The Xbox app shows none of it before it starts again. Not now if it would drop the Steam games then
            if (XboxAppIsBehind && !(steamUnreadable && steamListed > 0))
            {
                await RefreshXboxAppAsync();
                await ReadAgainAsync();
            }

            if (steamUnreadable && NotShownSteamGames().Count > 0)
            {
                done.Add("the Xbox app cannot read Steam yet: start Steam once, then press Fix again");
            }

            string summary = done.Count > 0 ? string.Join(", ", done) : "Nothing to fix. The Xbox app has your games";
            StatusText.Text = char.ToUpper(summary[0]) + summary.Substring(1);
        }

        private static bool LacksCover(GameEntry game) => !game.HasImage && game.Platform != GamePlatform.App && !game.IsMissing;

        /// <summary>One there may still be a cover for: it has a place to go and no site said it has none.</summary>
        private static bool LacksCoverToFind(GameEntry game) => LacksCover(game) && !game.IsCustomised && !game.HasBackup && game.ImageFolder != null &&
            (game.HasSteamGridDBMatch || (AppSettings.UseStoreSources && game.Name != unknownName)) && !AppSettings.CoversNotFound.Contains(CoverKey(game));

        /// <summary>One step. If it fails the others still run, and the last line says so.</summary>
        private async Task StepAsync(string text, List<string> done, Func<Task<string>> run)
        {
            StatusText.Text = text;
            IsBusy = true;

            try
            {
                if (await run() is string result)
                {
                    done.Add(result);
                }
            }
            catch (Exception ex)
            {
                done.Add("one step failed: " + ex.Message);
                System.Diagnostics.Debug.WriteLine($"Fix '{text}' failed: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task StartFixAsync()
        {
            if (IsBusy || fixing)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            if (!await ExplainFixAsync())
            {
                return;
            }

            fixing = true;
            ShowState();

            try
            {
                await FixEverythingAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not finish: {ex.Message}";
            }
            finally
            {
                fixing = false;
                ShowState();
                StateButton.Focus(FocusState.Programmatic);

                // Read again at the end of each step already: only what changed since
                string result = StatusText.Text;
                await ReloadIfManifestsChangedAsync();
                StatusText.Text = result;
            }
        }

        private async void FindCovers_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy || fixing)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            await FixLibraryAsync();
        }
    }
}
