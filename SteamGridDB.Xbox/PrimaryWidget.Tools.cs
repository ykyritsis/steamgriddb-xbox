using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.Stores;

namespace SteamGridDB.Xbox
{
    // Finding covers for many games at once, what pressing a game does, and controller shortcuts.
    public sealed partial class PrimaryWidget
    {
        /// <summary>
        /// Finds the best cover for each eligible game, shows the changes for review, then applies them. Every game
        /// keeps its old cover, so each one can be put back.
        /// </summary>
        private async Task FixLibraryAsync(bool review = true, bool onlyMissing = false)
        {
            IsBusy = true;

            try
            {
                bool useStores = AppSettings.UseStoreSources;

                // Eligible games: not modified yet, writable, and something to match on
                List<GameEntry> eligibleGames = GameEntries
                    .Where(g => (!onlyMissing || LacksCover(g)) && !g.HasBackup && !g.IsCustomised && g.ImageFolder != null && g.Platform != GamePlatform.App && (g.HasSteamGridDBMatch || (useStores && g.Name != unknownName)))
                    .ToList();

                if (eligibleGames.Count == 0)
                {
                    StatusText.Text = "Nothing to change: your games have covers you chose, or no match was found";

                    return;
                }

                // Step 1: find the covers without changing anything yet
                StatusText.Text = $"Finding covers for {eligibleGames.Count} games...";

                int notFoundCount = 0;
                int errorCount = 0;
                List<KeyValuePair<GameEntry, string>> planned = new List<KeyValuePair<GameEntry, string>>();

                using (SteamGridDbClient client = CreateSteamGridDbClient())
                using (SemaphoreSlim throttle = new SemaphoreSlim(fixLibraryConcurrency))
                {
                    // A few games at a time: most of the time is spent waiting on downloads
                    await Task.WhenAll(eligibleGames.Select(async game =>
                    {
                        await throttle.WaitAsync();

                        try
                        {
                            StatusText.Text = $"Finding a cover for {game.Name} ({planned.Count + notFoundCount + errorCount + 1}/{eligibleGames.Count})...";

                            string artworkUrl = await FindBestArtworkUrlAsync(client, game, useStores);

                            if (artworkUrl == null)
                            {
                                notFoundCount++;
                                AppSettings.CoversNotFound = AppSettings.CoversNotFound.Union(new[] { CoverKey(game) }).ToList();
                            }
                            else
                            {
                                planned.Add(new KeyValuePair<GameEntry, string>(game, artworkUrl));
                            }
                        }
                        catch (Exception ex)
                        {
                            errorCount++;

                            System.Diagnostics.Debug.WriteLine($"Error processing {game.Name}: {ex.Message}");
                        }
                        finally
                        {
                            throttle.Release();
                        }
                    }));
                }

                if (planned.Count == 0)
                {
                    StatusText.Text = $"No covers to change ({notFoundCount} had no artwork available)";

                    return;
                }

                // Step 2: let the user review the changes
                planned.Sort((a, b) => string.Compare(a.Key.Name, b.Key.Name, StringComparison.OrdinalIgnoreCase));

                string preview = string.Join("\n", planned.Take(12).Select(p => $"- {p.Key.Name} ({SourceNameFor(p.Value)})"));

                if (planned.Count > 12)
                {
                    preview += $"\n...and {planned.Count - 12} more";
                }

                ContentDialog confirm = CreateDialog(
                    $"Change {planned.Count} cover{(planned.Count == 1 ? string.Empty : "s")}?",
                    $"{preview}\n\nTo go back, press a game and choose Restore original cover.",
                    "Change covers");

                // Fix already asked
                if (review && !await ConfirmAsync(confirm))
                {
                    StatusText.Text = "Nothing was changed";

                    return;
                }

                // Step 3: apply them. Each game keeps its old cover next to the new one
                StatusText.Text = $"Applying {planned.Count} covers...";

                int successCount = 0;

                using (SemaphoreSlim throttle = new SemaphoreSlim(fixLibraryConcurrency))
                {
                    await Task.WhenAll(planned.Select(async item =>
                    {
                        await throttle.WaitAsync();

                        try
                        {
                            if (await DownloadAndReplaceImageCoreAsync(item.Key, item.Value, false))
                            {
                                successCount++;
                            }
                            else
                            {
                                errorCount++;
                            }
                        }
                        catch (Exception ex)
                        {
                            errorCount++;

                            System.Diagnostics.Debug.WriteLine($"Error applying cover for {item.Key.Name}: {ex.Message}");
                        }
                        finally
                        {
                            throttle.Release();
                        }
                    }));
                }

                StatusText.Text = Count(successCount, "cover") + " changed" + (notFoundCount > 0 ? $", none found for {notFoundCount}" : string.Empty) + (errorCount > 0 ? $", {errorCount} failed" : string.Empty);
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Error fixing library: {ex.Message}";

                System.Diagnostics.Debug.WriteLine($"Error in FixLibraryAsync: {ex.Message}");
            }
            finally
            {
                IsBusy = false;

                RefreshDisplayedEntries();

                // Pick up a library change that arrived while busy (no-op when nothing changed)
                ReloadIfPending();
            }
        }

        private void SearchGamesBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!pageReady)
            {
                return;
            }

            RefreshDisplayedEntries();
        }

        /// <summary>
        /// Pressing a game shows what can be done with it. With only one thing to do, that opens at once.
        /// </summary>
        private async void Game_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;

            if (!(button.Tag is GameEntry game))
            {
                return;
            }

            if (ComingBack.Contains(game))
            {
                await StartFixAsync();

                return;
            }

            var menu = new MenuFlyout();

            void Add(string text, RoutedEventHandler click)
            {
                var item = new MenuFlyoutItem { Text = text };
                item.Click += (s, a) => click(button, a);
                menu.Items.Add(item);
            }

            Add("Change cover", ChangeCover_Click);

            if (game.HasBackup)
            {
                Add("Restore original cover", RestoreBackup_Click);
            }

            if (GamePlatformHelper.IsCustomLibrary(game.Platform))
            {
                Add("Change name", async (s, a) => await RenameAsync(game));
                Add("Remove from the Xbox app", RemoveCustomEntry_Click);
            }

            if (menu.Items.Count == 1)
            {
                ChangeCover_Click(button, e);
            }
            else
            {
                menu.ShowAt(button);
            }
        }

        /// <summary>
        /// Opens the covers for a matched or added game, or a search when the game has no match.
        /// </summary>
        private void ChangeCover_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is GameEntry entry))
            {
                return;
            }

            if (entry.EditButtonVisibility == Visibility.Visible)
            {
                EditGameImage_Click(sender, e);
            }
            else if (entry.SearchButtonVisibility == Visibility.Visible)
            {
                SearchGameImage_Click(sender, e);
            }
        }

        // Right goes from a game to its Edit button and Left back, whatever the list makes of these keys
        private void Game_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (IsRight(e.Key) && ((Grid)((Button)sender).Parent).Children[1] is Button edit && edit.Visibility == Visibility.Visible)
            {
                e.Handled = edit.Focus(FocusState.Keyboard);
            }
        }

        private void Edit_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (IsLeft(e.Key))
            {
                e.Handled = ((Button)((Grid)((Button)sender).Parent).Children[0]).Focus(FocusState.Keyboard);
            }
            else if (IsRight(e.Key))
            {
                e.Handled = true;   // nothing further to the right
            }
        }

        private static bool IsRight(VirtualKey key) => key == VirtualKey.GamepadDPadRight || key == VirtualKey.GamepadLeftThumbstickRight || key == VirtualKey.Right;

        private static bool IsLeft(VirtualKey key) => key == VirtualKey.GamepadDPadLeft || key == VirtualKey.GamepadLeftThumbstickLeft || key == VirtualKey.Left;

        private void Edit_GotFocus(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;

            if (button.FocusState == FocusState.Keyboard)
            {
                button.Background = Palette.Get("Accent");
                button.Foreground = Palette.Get("Surface");
                onEdit = true;
                HubPage.Current?.ShowHints();
            }
        }

        private void Edit_LostFocus(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            button.Background = Palette.Get("Row");
            button.Foreground = Palette.Get("Soft");

            if (onEdit)
            {
                onEdit = false;
                HubPage.Current?.ShowHints();
            }
        }

        /// <summary>The triggers change between games and apps. Asked before the list, which would turn a page with them.</summary>
        private void Page_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if ((e.Key == VirtualKey.GamepadLeftTrigger || e.Key == VirtualKey.GamepadRightTrigger) && !IsInTheMiddle && AppsTab.Visibility == Visibility.Visible)
            {
                e.Handled = true;

                if (!e.KeyStatus.WasKeyDown)
                {
                    SelectTab(e.Key == VirtualKey.GamepadRightTrigger ? LibraryTab.Apps : LibraryTab.Games);
                }
            }
        }

        /// <summary>
        /// Controller shortcuts: Y presses the button at the top, X restarts the Xbox app, View searches and B closes the editor.
        /// </summary>
        private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // Ignore presses while a dialog is open: a second ContentDialog cannot be shown
            if (e.Handled || Windows.UI.Xaml.Media.VisualTreeHelper.GetOpenPopups(Window.Current).Count > 0)
            {
                return;
            }

            if (IsInTheMiddle)
            {
                if (e.Key == VirtualKey.GamepadB || e.Key == VirtualKey.Escape)
                {
                    e.Handled = true;

                    if (GridSelectionPanel.Visibility == Visibility.Visible)
                    {
                        CloseGridPanel_Click(this, new RoutedEventArgs());
                    }
                    else
                    {
                        CloseSearchPanel_Click(this, new RoutedEventArgs());
                    }
                }

                return;
            }

            if (IsBusy || fixing)
            {
                return;
            }

            switch (e.Key)
            {
                case VirtualKey.GamepadY when FixLibraryButton.Visibility == Visibility.Visible:
                    e.Handled = true;
                    FixLibraryButton_Click(FixLibraryButton, new RoutedEventArgs());
                    break;
                case VirtualKey.GamepadX:
                    e.Handled = true;
                    ForceRestartButton_Click(this, new RoutedEventArgs());
                    break;
                case VirtualKey.GamepadView:
                    e.Handled = true;
                    ShowSearch(SearchGamesBox.Visibility == Visibility.Collapsed);
                    break;
            }
        }

        /// <summary>
        /// Shows a confirmation dialog. Returns true only when the primary button was pressed. If another dialog is
        /// already open, Windows refuses a second one, so this returns false instead of crashing the widget.
        /// </summary>
        private static async Task<bool> ConfirmAsync(ContentDialog dialog)
        {
            try
            {
                return await dialog.ShowAsync() == ContentDialogResult.Primary;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        /// <summary>
        /// Name of the store or site a cover was downloaded from, judged by its address.
        /// </summary>
        public static string SourceNameFor(string url)
        {
            string address = (url ?? string.Empty).ToLowerInvariant();

            if (address.StartsWith(AppIconTiles.AppDataPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return "app icon";
            }

            if (address.Contains("steamgriddb"))
            {
                return "SteamGridDB";
            }

            if (address.Contains("microsoft"))
            {
                return StoreArtworkClient.XboxSource;
            }

            if (address.Contains("playstation"))
            {
                return StoreArtworkClient.PlayStationSource;
            }

            if (address.Contains("nintendo"))
            {
                return StoreArtworkClient.NintendoSource;
            }

            if (address.Contains("ign"))
            {
                return StoreArtworkClient.IgnSource;
            }

            return "the web";
        }
    }
}
