using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    /// <summary>
    /// Fix my library: one check for everything that is wrong, one dialog, one button. Which games the Xbox app really
    /// shows comes from its own catalog (XboxCatalog), not from its lists.
    /// </summary>
    public sealed partial class PrimaryWidget
    {
        private sealed class FixItem
        {
            public string Text, Detail;
            public bool Ticked;
            public Func<Task<string>> Run;
            public CheckBox Box;
        }

        // Whether the Xbox app shows Steam games at all, and whether a restart was already tried to make it
        private bool xboxShowsSteam, steamRestartTried;

        /// <summary>
        /// Marks each game by whether the Xbox app shows it. A list changed after the catalog was written is not judged:
        /// the Xbox app may simply not have caught up yet.
        /// </summary>
        private async Task MarkShownAsync(List<GameEntry> games)
        {
            XboxCatalog catalog = await XboxCatalog.ReadAsync();
            xboxShowsSteam = catalog.ShowsAnySteam;
            steamRestartTried &= !xboxShowsSteam;
            bool addedJudged = catalog.IsUpToDateWith(XboxCatalog.GamesManifestPath);
            bool steamJudged = catalog.IsUpToDateWith(XboxCatalog.SteamManifestPath);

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
        /// Whether the Xbox app finds this game by itself when it starts again: it reads Steam only then. Once it has read
        /// Steam and still leaves a game out, or when it cannot read it, only adding the game helps.
        /// </summary>
        private bool RestartShows(GameEntry game) => !steamUnreadable && !steamRestartTried && (!xboxShowsSteam || game.IsPendingInXboxApp);

        private List<KeyValuePair<string, JsonObject>> LostStillInstalled() => lostAddedGames.Where(g => AddedGamesWatch.ProgramExists(g.Value)).ToList();

        /// <summary>One line above the list when something needs fixing, with the one button that fixes it.</summary>
        private void ShowFixNote()
        {
            int notShown = NotShownSteamGames().Count + LostStillInstalled().Count;
            int problems = notShown + doubles.Count + missingGames.Count;

            FixNote.Visibility = problems > 0 ? Visibility.Visible : Visibility.Collapsed;
            FixText.Text = notShown > 0
                ? $"{notShown} game{(notShown == 1 ? " is" : "s are")} missing from the Xbox app"
                : doubles.Count > 0
                    ? $"{doubles.Count} game{(doubles.Count == 1 ? " is" : "s are")} in the Xbox app twice"
                    : $"{missingGames.Count} game{(missingGames.Count == 1 ? " is" : "s are")} not installed any more";
        }

        private List<FixItem> FindFixes()
        {
            var fixes = new List<FixItem>();

            List<KeyValuePair<string, JsonObject>> back = LostStillInstalled();
            List<GameEntry> notShown = NotShownSteamGames();
            int returning = notShown.Count(RestartShows);
            List<string> steam = notShown.Where(g => !RestartShows(g)).Select(g => g.ExternalPlatformId).Distinct().ToList();
            List<DoubleGame> twice = doubles.ToList();
            List<RemovalRow> gone = missingGames.ToList();

            if (back.Count > 0)
            {
                fixes.Add(new FixItem
                {
                    Text = $"Put back {Count(back.Count, "game")} the Xbox app removed",
                    Detail = "Still installed. They come back with their cover and play time.",
                    Ticked = true,
                    Run = async () =>
                    {
                        // Games whose files are gone stay out: the Xbox app would remove them again
                        await AddedGamesWatch.ForgetAsync(lostAddedGames.Except(back).Select(g => g.Key));
                        int restored = await CustomLibraryWriter.RestoreEntriesAsync(back);

                        return restored > 0 ? $"put back {Count(restored, "game")}" : null;
                    }
                });
            }

            if (returning > 0)
            {
                fixes.Add(new FixItem
                {
                    Text = $"Show {Count(returning, "Steam game")} in the Xbox app",
                    Detail = "The Xbox app closes and opens again, and finds them by itself.",
                    Ticked = true,
                    Run = async () =>
                    {
                        steamRestartTried = true;

                        return await CustomLibraryWriter.RestartXboxAppAsync() != null && await SteamShownAsync() ? "the Xbox app shows your Steam games" : null;
                    }
                });
            }

            if (steam.Count > 0)
            {
                fixes.Add(new FixItem
                {
                    Text = $"Add {Count(steam.Count, "Steam game")} the Xbox app leaves out",
                    Detail = "Added as your own games. They start through Steam as usual.",
                    Ticked = true,
                    Run = async () =>
                    {
                        int added = await AddGames.AddSteamGamesAsync(steam);

                        return added > 0 ? $"added {Count(added, "Steam game")}" : null;
                    }
                });
            }

            if (twice.Count > 0)
            {
                fixes.Add(new FixItem
                {
                    Text = $"Show {Count(twice.Count, "game")} once",
                    Detail = "They are in the Xbox app twice. The one from Steam stays, with your cover.",
                    Ticked = true,
                    Run = async () =>
                    {
                        foreach (DoubleGame pair in twice)
                        {
                            await KeepCoverOfAddedAsync(pair);
                        }

                        int removed = await CustomLibraryWriter.RemoveEntriesAsync(twice.Select(d => d.Added.XboxPlatformId).ToList());

                        return removed > 0 ? $"removed {Count(removed, "double")}" : null;
                    }
                });
            }

            if (gone.Count > 0)
            {
                fixes.Add(new FixItem
                {
                    Text = $"Remove {Count(gone.Count, "game")} that {(gone.Count == 1 ? "is" : "are")} not installed",
                    Detail = string.Join(", ", gone.Take(3).Select(r => r.Title)) + (gone.Count > 3 ? $" and {gone.Count - 3} more" : string.Empty),
                    Ticked = false,
                    Run = async () =>
                    {
                        int removed = await CustomLibraryWriter.RemoveEntriesAsync(gone.Select(r => r.Id).ToList());

                        return removed > 0 ? $"removed {Count(removed, "uninstalled game")}" : null;
                    }
                });
            }

            int noCover = GameEntries.Count(g => !g.HasImage && g.Platform != GamePlatform.App && !g.IsMissing);

            fixes.Add(new FixItem
            {
                Text = noCover > 0 ? $"Find covers ({noCover} {(noCover == 1 ? "game has" : "games have")} none)" : "Find better covers",
                Detail = "Only games whose cover you have not chosen yourself. You can undo this from the More menu.",
                Ticked = noCover > 0 || fixes.Count == 0,
                Run = null   // runs last, through the cover finder
            });

            return fixes;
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

        private static string Count(int count, string what) => $"{count} {what}{(count == 1 ? string.Empty : "s")}";

        /// <summary>Everything that is wrong in one list, ticked where it is safe to, and fixed with one button.</summary>
        private async Task FixEverythingAsync()
        {
            List<FixItem> fixes = FindFixes();
            var list = new StackPanel { Spacing = 6 };

            foreach (FixItem fix in fixes)
            {
                var text = new StackPanel { Margin = new Thickness(4, 0, 0, 0) };
                text.Children.Add(new TextBlock { Text = fix.Text, FontSize = 14, FontWeight = Windows.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                text.Children.Add(new TextBlock { Text = fix.Detail, FontSize = 12, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap });

                fix.Box = new CheckBox { IsChecked = fix.Ticked, Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 0, 0, 0) };
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(fix.Box, fix.Text);
                list.Children.Add(new Border { Background = Palette.Get("Row"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Child = fix.Box });
            }

            ContentDialog dialog = CreateDialog("Fix my library", new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, "Fix");

            if (!await ConfirmAsync(dialog))
            {
                return;
            }

            List<FixItem> chosen = fixes.Where(f => f.Box.IsChecked == true).ToList();
            var done = new List<string>();

            foreach (FixItem fix in chosen.Where(f => f.Run != null))
            {
                StatusText.Text = fix.Text + "...";

                try
                {
                    if (await fix.Run() is string result)
                    {
                        done.Add(result);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Fix '{fix.Text}' failed: {ex.Message}");
                }
            }

            if (done.Count > 0)
            {
                loadedManifestSignature = null;
                manifestReloadPending = true;
            }

            // Covers last, once the games they are for are in
            if (chosen.Any(f => f.Run == null))
            {
                if (manifestReloadPending)
                {
                    await ReloadIfManifestsChangedAsync();
                }

                await FixLibraryAsync(false);
            }

            if (done.Count > 0)
            {
                string summary = string.Join(", ", done);
                StatusText.Text = char.ToUpper(summary[0]) + summary.Substring(1);
            }

            ReloadIfPending();
        }

        private async void FixNote_Click(object sender, RoutedEventArgs e) => await StartFixAsync();

        private async Task StartFixAsync()
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            await FixEverythingAsync();
        }
    }
}
