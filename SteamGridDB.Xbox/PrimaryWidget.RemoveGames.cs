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
    // Taking several added games and apps out of the Xbox app at once, whatever launcher they start with.
    public sealed partial class PrimaryWidget
    {
        private sealed class RemovalRow
        {
            public string Id, Title, Detail;
            public bool IsApp, IsMissing;
            public CheckBox Box;
        }

        private async void RemoveGames_Click(object sender, RoutedEventArgs e) => await RemoveGamesAsync();

        internal async Task RemoveGamesAsync()
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            List<RemovalRow> rows;

            try
            {
                rows = await GetRemovableAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not read the added games: {ex.Message}";

                return;
            }

            if (rows.Count == 0)
            {
                StatusText.Text = "There are no added games to remove";

                return;
            }

            await ChooseAndRemoveAsync("Remove games", rows, null, false);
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
            MissingNote.Visibility = missing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            MissingText.Text = missing.Count == 1 ? $"{missing[0].Title} is not installed any more" : $"{missing.Count} games are not installed any more";
        }

        private async void Missing_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";
            }
            else if (missingGames.Count > 0)
            {
                await ChooseAndRemoveAsync("Not installed any more", missingGames, "These games cannot start from the Xbox app any more. Untick a game to keep it.", true);
            }
        }

        private async Task ChooseAndRemoveAsync(string title, List<RemovalRow> rows, string explanation, bool ticked)
        {
            ContentDialog dialog = CreateDialog(title, null, "Remove");
            dialog.Content = BuildRemovalList(rows, dialog, explanation, ticked);

            if (!await ConfirmAsync(dialog))
            {
                return;
            }

            List<RemovalRow> chosen = rows.Where(r => r.Box.IsChecked == true).ToList();

            if (chosen.Count == 0)
            {
                return;
            }

            string what = chosen.Count == 1 ? chosen[0].Title : $"{chosen.Count} {(chosen.All(r => r.IsApp) ? "apps" : chosen.Any(r => r.IsApp) ? "games and apps" : "games")}";

            await RunRemovalAsync(what, async () =>
            {
                int removed = 0;

                // Games and apps are two separate lists in the Xbox app
                foreach (IGrouping<bool, RemovalRow> list in chosen.GroupBy(r => r.IsApp))
                {
                    removed += await CustomLibraryWriter.RemoveEntriesAsync(list.Select(r => r.Id).ToList(), list.Key);
                }

                return removed;
            });
        }

        /// <summary>
        /// Shows what the Xbox app dropped by itself: games the player added, and Steam games it cannot see since a Steam
        /// update changed where Steam keeps its game details.
        /// </summary>
        private void ShowXboxLostNotes(int unseenSteamGames)
        {
            int lost = lostAddedGames.Count;

            LostNote.Visibility = lost > 0 ? Visibility.Visible : Visibility.Collapsed;
            LostText.Text = lost == 1
                ? $"The Xbox app removed {lostAddedGames[0].Value.GetNamedString("title", "a game you added")}"
                : $"The Xbox app removed {lost} games you added";

            SteamLostNote.Visibility = unseenSteamGames > 0 ? Visibility.Visible : Visibility.Collapsed;
            SteamLostText.Text = $"The Xbox app can't see {unseenSteamGames} Steam game{(unseenSteamGames == 1 ? string.Empty : "s")} since a Steam update";
        }

        private void SteamLostNote_Click(object sender, RoutedEventArgs e)
        {
            AddGamesTab_Click(sender, e);
            StatusText.Text = "Steam moved a file the Xbox app reads, so it lists no Steam games. Add them here as your own games: they stay, and start through Steam";
        }

        private async void LostNote_Click(object sender, RoutedEventArgs e) => await PutBackLostGamesAsync();

        /// <summary>
        /// Lets the player choose which dropped games go back. A game whose files are gone is offered unticked: the Xbox
        /// app would only drop it again. Those not chosen are forgotten.
        /// </summary>
        private async Task PutBackLostGamesAsync()
        {
            if (IsBusy || lostAddedGames.Count == 0)
            {
                return;
            }

            var games = lostAddedGames.ToList();
            var rows = games.Select(g =>
            {
                bool there = AddedGamesWatch.ProgramExists(g.Value);

                return new RemovalRow
                {
                    Id = g.Key,
                    Title = g.Value.GetNamedString("title", "Game"),
                    Detail = there ? "Still installed" : "Its files are gone, so the Xbox app would remove it again",
                    IsMissing = !there
                };
            }).OrderBy(r => r.IsMissing ? 1 : 0).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

            ContentDialog dialog = CreateDialog("Put back games?", null, "Put back");
            dialog.Content = BuildRemovalList(rows, dialog,
                "The Xbox app removed these and said they were uninstalled. Tick the ones to put back. The others are forgotten.",
                false, "Put back", "Forget them");

            foreach (RemovalRow row in rows)
            {
                row.Box.IsChecked = !row.IsMissing;
            }

            dialog.PrimaryButtonText = rows.Any(r => !r.IsMissing) ? $"Put back {rows.Count(r => !r.IsMissing)}" : "Forget them";

            if (!await ConfirmAsync(dialog))
            {
                return;
            }

            List<string> chosen = rows.Where(r => r.Box.IsChecked == true).Select(r => r.Id).ToList();
            await AddedGamesWatch.ForgetAsync(rows.Where(r => r.Box.IsChecked != true).Select(r => r.Id));

            IsBusy = true;

            try
            {
                int restored = chosen.Count == 0 ? 0 : await CustomLibraryWriter.RestoreEntriesAsync(games.Where(g => chosen.Contains(g.Key)).ToList());

                StatusText.Text = restored == 0 ? "Nothing put back" : $"Put back {restored} game{(restored == 1 ? string.Empty : "s")} in the Xbox app";
                loadedManifestSignature = null;
                manifestReloadPending = true;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not put the games back: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }

            ReloadIfPending();
        }

        private async Task<List<RemovalRow>> GetRemovableAsync()
        {
            List<RemovalRow> rows = await CheckAddedGamesAsync(await GetKnownSteamIdsAsync());

            rows.AddRange(GameEntries.Where(g => g.Platform == GamePlatform.App).Select(a => new RemovalRow { Id = a.XboxPlatformId, Title = a.Name, Detail = "App", IsApp = true }));

            return rows.OrderBy(r => r.IsMissing ? 0 : r.IsApp ? 2 : 1).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static async Task<List<RemovalRow>> CheckAddedGamesAsync(HashSet<string> steam)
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
            List<AddedGame> games = AddedGameChecker.Check(await CustomLibraryWriter.GetEntriesAsync(), recomps?.Count > 0 ? recomps : null);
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
                    Detail = problem ?? LaunchTarget.Describe(game.Entry),
                    // A game on a drive that is unplugged right now is not gone
                    IsMissing = problem != null && !problem.EndsWith("is not connected", StringComparison.Ordinal)
                });
            }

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

        private static UIElement BuildRemovalList(List<RemovalRow> rows, ContentDialog dialog, string explanation = null, bool ticked = false, string verb = "Remove", string noneVerb = null)
        {
            int missing = rows.Count(r => r.IsMissing);
            var list = new StackPanel { Spacing = 4 };

            void Count()
            {
                int chosen = rows.Count(r => r.Box.IsChecked == true);
                dialog.PrimaryButtonText = chosen == 0 ? noneVerb ?? verb : $"{verb} {chosen}";
                dialog.IsPrimaryButtonEnabled = chosen > 0 || noneVerb != null;
            }

            foreach (RemovalRow row in rows)
            {
                var text = new StackPanel { Margin = new Thickness(4, 0, 0, 0) };
                text.Children.Add(new TextBlock { Text = row.Title, FontSize = 14, FontWeight = Windows.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock { Text = row.Detail, FontSize = 12, Foreground = Palette.Get(row.IsMissing ? "Amber" : "Muted"), TextTrimming = TextTrimming.CharacterEllipsis });

                row.Box = new CheckBox { IsChecked = ticked, Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 0, 0) };
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(row.Box, $"{row.Title}, {row.Detail}");
                row.Box.Click += (s, e) => Count();
                list.Children.Add(new Border { Background = Palette.Get("Row"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 7), Child = row.Box });
            }

            var picks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 10) };

            void AddPick(string label, Func<RemovalRow, bool> pick)
            {
                var button = new Button { Content = label, Style = Palette.Style("SecondaryButton"), Height = 32, Padding = new Thickness(14, 0, 14, 0) };
                button.Click += (s, e) =>
                {
                    foreach (RemovalRow row in rows)
                    {
                        row.Box.IsChecked = pick(row);
                    }

                    Count();
                };
                picks.Children.Add(button);
            }

            AddPick($"All ({rows.Count})", r => true);

            if (missing > 0)
            {
                AddPick($"Missing ({missing})", r => r.IsMissing);
            }

            AddPick("None", r => false);

            var note = new TextBlock
            {
                Text = explanation ?? "Nothing gets uninstalled. Games the Xbox app finds by itself are not listed: it adds them again while they are installed.",
                FontSize = 12,
                Foreground = Palette.Get("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };

            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.Children.Add(note);
            Grid.SetRow(picks, 1);
            content.Children.Add(picks);
            var scroller = new ScrollViewer { Content = list, HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 360 };
            Grid.SetRow(scroller, 2);
            content.Children.Add(scroller);
            Count();

            return content;
        }
    }
}
