using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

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

            ContentDialog dialog = CreateDialog("Remove games", null, "Remove");
            dialog.Content = BuildRemovalList(rows, dialog);

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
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

        private async Task<List<RemovalRow>> GetRemovableAsync()
        {
            List<AddedGame> games = AddedGameChecker.Check(await CustomLibraryWriter.GetEntriesAsync(), null);
            HashSet<string> steam = await GetInstalledSteamIdsAsync();
            var rows = new List<RemovalRow>();

            foreach (AddedGame game in games)
            {
                string args = game.Entry.ExecutableCommandArgs ?? string.Empty;
                string problem = game.Problem;

                if (problem == null && steam != null && args.StartsWith(CustomLibraryWriter.SteamLaunchPrefix, StringComparison.OrdinalIgnoreCase) &&
                    !steam.Contains(args.Substring(CustomLibraryWriter.SteamLaunchPrefix.Length).Trim().TrimEnd('/')))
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

            rows.AddRange(GameEntries.Where(g => g.Platform == GamePlatform.App).Select(a => new RemovalRow { Id = a.XboxPlatformId, Title = a.Name, Detail = "App", IsApp = true }));

            return rows.OrderBy(r => r.IsMissing ? 0 : r.IsApp ? 2 : 1).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>App IDs installed in Steam, or null when Steam's list could not be read (then nothing is called missing).</summary>
        private static async Task<HashSet<string>> GetInstalledSteamIdsAsync()
        {
            try
            {
                StorageFolder folder = await SteamLibraryScanner.FindSteamFolderAsync(AppSettings.SteamPath);
                List<InstalledSteamGame> installed = folder == null ? null : await SteamLibraryScanner.GetInstalledGamesAsync(folder);

                return installed == null || installed.Count == 0 ? null : new HashSet<string>(installed.Select(g => g.AppId));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static UIElement BuildRemovalList(List<RemovalRow> rows, ContentDialog dialog, string explanation = null, bool ticked = false)
        {
            int missing = rows.Count(r => r.IsMissing);
            var list = new StackPanel { Spacing = 4 };

            void Count()
            {
                int chosen = rows.Count(r => r.Box.IsChecked == true);
                dialog.PrimaryButtonText = chosen == 0 ? "Remove" : $"Remove {chosen}";
                dialog.IsPrimaryButtonEnabled = chosen > 0;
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
