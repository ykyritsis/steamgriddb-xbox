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
    // Fix my library with a review step and undo, cover checks, the game list filter and sort, and controller shortcuts.
    public sealed partial class PrimaryWidget
    {
        /// <summary>
        /// Finds the best cover for each eligible game, shows the changes for review, then applies them after saving the
        /// current covers so the run can be undone.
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
                    StatusText.Text = "No eligible artworks to fix (all games either were already modified or have no match)";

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
                    $"{preview}\n\nYour current covers are saved first, so you can undo this from the More menu.",
                    "Change covers");

                // Fix my library already asked
                if (review && !await ConfirmAsync(confirm))
                {
                    StatusText.Text = "Nothing was changed";

                    return;
                }

                // Step 3: save the current covers, then apply the new ones
                await FixUndoJournal.BeginAsync();

                foreach (KeyValuePair<GameEntry, string> item in planned)
                {
                    string currentFile = Path.GetFileName(item.Key.ImageFilePath ?? string.Empty);

                    if (!string.IsNullOrEmpty(currentFile))
                    {
                        await FixUndoJournal.RecordAsync(item.Key.ImageFolder, currentFile, item.Key.Name);
                    }
                }

                await FixUndoJournal.SaveAsync();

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

                StatusText.Text = $"Fixing library is complete: {successCount} updated, {notFoundCount} had no artwork available, {errorCount} error{(errorCount == 1 ? string.Empty : "s")}" +
                    (successCount > 0 ? $" - {restartHint}" : string.Empty);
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

        /// <summary>
        /// Puts back the covers the last "Fix my library" run changed.
        /// </summary>
        private async void UndoFixLibrary_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            List<FixUndoJournal.UndoEntry> entries;

            try
            {
                entries = await FixUndoJournal.LoadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not read the undo information: {ex.Message}";

                return;
            }

            if (entries.Count == 0)
            {
                StatusText.Text = "Nothing to undo - run Fix my library first";

                return;
            }

            ContentDialog confirm = CreateDialog(
                "Undo the last Fix my library?",
                $"{entries.Count} cover{(entries.Count == 1 ? string.Empty : "s")} go back to how {(entries.Count == 1 ? "it was" : "they were")} before that run.",
                "Undo");

            if (!await ConfirmAsync(confirm))
            {
                return;
            }

            IsBusy = true;

            int restored = 0;
            int failed = 0;

            try
            {
                foreach (FixUndoJournal.UndoEntry entry in entries)
                {
                    try
                    {
                        StorageFolder folder = await StorageFolder.GetFolderFromPathAsync(entry.FolderPath);
                        IBuffer bytes = await FixUndoJournal.ReadSnapshotAsync(entry);

                        await WriteArtworkFileAsync(folder, entry.FileName, bytes);

                        // Keep the .new copy in step, so Re-apply my covers does not bring the change back
                        StorageFile newCopy = await folder.CreateFileAsync(GetSiblingFileName(entry.FileName, newImageExtension), CreationCollisionOption.ReplaceExisting);

                        await FileIO.WriteBufferAsync(newCopy, bytes);

                        GameEntry match = GameEntries.FirstOrDefault(g => g.ImageFolder != null &&
                            string.Equals(g.ImageFolder.Path, entry.FolderPath, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(Path.GetFileName(g.ImageFilePath ?? string.Empty), entry.FileName, StringComparison.OrdinalIgnoreCase));

                        if (match != null)
                        {
                            match.Image = await CreateBitmapAsync(bytes);
                            await KeepCoverAsync(match, entry.FileName, bytes);
                        }

                        restored++;
                    }
                    catch (Exception ex)
                    {
                        failed++;

                        System.Diagnostics.Debug.WriteLine($"Could not undo {entry.Name}: {ex.Message}");
                    }
                }

                // Keep the journal if anything failed, so the undo can be tried again
                if (failed == 0)
                {
                    await FixUndoJournal.ClearAsync();
                }

                StatusText.Text = $"Undo complete: {restored} cover{(restored == 1 ? string.Empty : "s")} restored" +
                    (failed > 0 ? $", {failed} could not be restored" : string.Empty) + $" - {restartHint}";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Undo failed: {ex.Message}";
            }
            finally
            {
                IsBusy = false;

                RefreshDisplayedEntries();
                ReloadIfPending();
            }
        }

        /// <summary>
        /// Lists custom covers that are missing, unreadable or suspiciously small (the Xbox app shows those as blank).
        /// </summary>
        private async void CheckCoversButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            IsBusy = true;

            try
            {
                StatusText.Text = "Checking covers...";

                List<string> problems = new List<string>();

                foreach (GameEntry game in GameEntries.ToList())
                {
                    string fileName = Path.GetFileName(game.ImageFilePath ?? string.Empty);

                    if (game.ImageFolder == null || string.IsNullOrEmpty(fileName))
                    {
                        problems.Add($"{game.Name}: no cover file");

                        continue;
                    }

                    if (!(await game.ImageFolder.TryGetItemAsync(fileName) is StorageFile file))
                    {
                        problems.Add($"{game.Name}: cover file is missing");

                        continue;
                    }

                    BasicProperties properties = await file.GetBasicPropertiesAsync();

                    if (properties.Size < 2048)
                    {
                        problems.Add($"{game.Name}: cover is only {properties.Size} bytes and may show blank");
                    }
                }

                if (problems.Count == 0)
                {
                    StatusText.Text = $"All {GameEntries.Count} covers look fine";

                    return;
                }

                string list = string.Join("\n", problems.Take(25));

                if (problems.Count > 25)
                {
                    list += $"\n...and {problems.Count - 25} more";
                }

                ContentDialog dialog = CreateDialog($"{problems.Count} cover problem{(problems.Count == 1 ? string.Empty : "s")}", list, "OK");

                await ConfirmAsync(dialog);

                StatusText.Text = $"{problems.Count} cover problem{(problems.Count == 1 ? string.Empty : "s")} found - Fix my library or Change cover can replace them";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not check covers: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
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

        private int sortIndex;

        private void Sort_Click(object sender, RoutedEventArgs e)
        {
            SetSort(int.Parse((string)((FrameworkElement)sender).Tag));
        }

        /// <summary>Name, store, or games without a cover first; the menu ticks the one in use.</summary>
        private void SetSort(int sort)
        {
            sortIndex = Math.Max(0, Math.Min(2, sort));
            SortName.IsChecked = sortIndex == 0;
            SortPlatform.IsChecked = sortIndex == 1;
            SortMissing.IsChecked = sortIndex == 2;

            if (pageReady)
            {
                AppSettings.LibrarySort = sortIndex;
                RefreshDisplayedEntries();
            }
        }

        /// <summary>
        /// The row's pencil icon: edits a matched or custom game's cover, or searches for one when the game has no match.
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

        /// <summary>
        /// Controller shortcuts: Y presses the green button at the bottom, X refreshes the Xbox app, View jumps to the filter box.
        /// </summary>
        private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // Ignore presses while a dialog is open: a second ContentDialog cannot be shown
            if (e.Handled || IsBusy || fixing || Windows.UI.Xaml.Media.VisualTreeHelper.GetOpenPopups(Window.Current).Count > 0)
            {
                return;
            }

            switch (e.Key)
            {
                case VirtualKey.GamepadY:
                    e.Handled = true;

                    // The green button at the bottom of the tab
                    if (selectedTab != LibraryTab.AddGames)
                    {
                        FixLibraryButton_Click(FixLibraryButton, new RoutedEventArgs());
                    }
                    else if (AddGamesButton.IsEnabled)
                    {
                        AddGamesButton_Click(AddGamesButton, new RoutedEventArgs());
                    }

                    break;
                case VirtualKey.GamepadX:
                    e.Handled = true;
                    ForceRestartButton_Click(ForceRestartButton, new RoutedEventArgs());
                    break;
                case VirtualKey.GamepadView when selectedTab != LibraryTab.AddGames:
                    e.Handled = true;
                    SearchGamesBox.Focus(FocusState.Programmatic);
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
