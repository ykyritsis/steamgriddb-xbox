using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Search;
using Windows.Storage.Streams;
using Windows.UI.ViewManagement.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Web.Http;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.SteamGridDB.Models;
using SteamGridDB.Xbox.Services.Steam;
using SteamGridDB.Xbox.Services.Stores;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // Applying, restoring and bulk-fixing artwork.
    public sealed partial class PrimaryWidget
    {
        // The Xbox app reads a cover only when it starts, and covers are overwritten in place. Once a cover has changed,
        // the Force restart button is highlighted until the Xbox app is restarted to show it
        private static bool artworkChangedSinceXboxRestart;

        /// <summary>
        /// Closes and reopens the Xbox app so it reads the current covers. Only runs when the user asks for it.
        /// </summary>
        private async void ForceRestartButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            // A restart is when the Xbox app looks at Steam again, and right now it would find nothing there
            int steamListed = GameEntries.Count(g => g.Platform == GamePlatform.Steam && !g.IsPendingInXboxApp);

            ContentDialog confirm = steamUnreadable && steamListed > 0
                ? CreateDialog(
                    "Refresh the Xbox app?",
                    $"A Steam update moved a file the Xbox app reads. When the Xbox app restarts it will drop your {steamListed} Steam game{(steamListed == 1 ? string.Empty : "s")} and say they were uninstalled. They stay installed. " +
                    "To keep them in the Xbox app, add them as your own games in Add games after the refresh.",
                    "Refresh anyway")
                : CreateDialog(
                    "Refresh the Xbox app?",
                    "The Xbox app closes and reopens so it shows the current covers. Anything open in it will close.",
                    "Refresh");

            if (!await ConfirmAsync(confirm))
            {
                return;
            }

            IsBusy = true;

            try
            {
                StatusText.Text = "Refreshing the Xbox app...";

                // Games removed while it was open go at the same time
                bool? restarted = await CustomLibraryWriter.ApplyWaitingRemovalsAsync() && CustomLibraryWriter.LastCommitReopenedXboxApp
                    ? true
                    : await CustomLibraryWriter.RestartXboxAppAsync();
                bool closed = restarted.HasValue;

                // Without the helper Windows is asked to do it
                if (!closed)
                {
                    closed = await CustomLibraryWriter.TryCloseXboxAppAsync() || await CustomLibraryWriter.TryCloseXboxAppAsync();
                }

                bool launched = restarted ?? await CustomLibraryWriter.TryLaunchXboxAppAsync();

                if (!closed)
                {
                    StatusText.Text = "The Xbox app did not close, so it may still show the old covers. Restart the device to be sure";

                    return;
                }

                artworkChangedSinceXboxRestart = false;
                StatusText.Text = launched
                    ? "The Xbox app refreshed and is showing the current covers"
                    : "The Xbox app could not be reopened - open it from the Start menu";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not refresh the Xbox app: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
                UpdateForceRestartButton();
            }
        }

        /// <summary>
        /// Highlights the Force restart button while covers have changed since the Xbox app last started.
        /// </summary>
        private void UpdateForceRestartButton()
        {
            ForceRestartButton.Style = Palette.Style(artworkChangedSinceXboxRestart || WaitingRemovals.Count + WaitingRemovals.CoverCount > 0 ? "AttentionButton" : "SecondaryButton");
            ShowCard();
        }

        /// <summary>
        /// Handles fix library button click to automatically download artwork for all eligible games.
        /// </summary>
        private async void FixLibraryButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            ContentDialog confirmDialog = CreateDialog(
                "Fix my library",
                "This will automatically download the highest-scored artwork from SteamGridDB for all games that have a SteamGridDB match and have not been manually modified yet." +
                (AppSettings.UseStoreSources ? " Games without SteamGridDB artwork will use Xbox Store, PlayStation Store, Nintendo eShop or IGN cover art when the title matches exactly." : string.Empty) + "\n\n" +
                "Original images will be backed up and can be restored later.\n\n" +
                "Do you want to continue?",
                "Fix my library");

            ContentDialogResult result = await confirmDialog.ShowAsync();

            // Only proceed if user clicked the primary button
            if (result == ContentDialogResult.Primary)
            {
                await FixLibraryAsync();
            }
        }

        private async void RestoreChangesButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            ContentDialog confirmDialog = CreateDialog(
                "Re-apply my covers",
                "This puts back every cover you chose with this widget (useful if the Xbox app reset them).\n\n" +
                "Do you want to continue?",
                "Re-apply my covers");

            ContentDialogResult result = await confirmDialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                await RestoreAllChangesAsync();
            }
        }

        /// <summary>
        /// Automatically downloads the best artwork for games with a match and no backup.
        /// </summary>
        /// <summary>
        /// Picks artwork automatically: highest-scored SteamGridDB grid, then icon, then exact-title store art.
        /// </summary>
        private async Task<string> FindBestArtworkUrlAsync(SteamGridDbClient client, GameEntry game, bool useStores)
        {
            if (client != null && game.HasSteamGridDBMatch)
            {
                List<SteamGridDbGrid> grids = await GetSquareGridsAsync(client, game);

                if (grids.Count > 0)
                {
                    return grids.OrderByDescending(g => g.Score).First().Url;
                }

                List<SteamGridDbGrid> icons = await GetSquareIconsAsync(client, game);

                if (icons.Count > 0)
                {
                    return icons.OrderByDescending(i => i.Score).First().Url;
                }
            }

            if (useStores && game.Name != unknownName)
            {
                StoreArtwork storeArtwork = await StoreArtworkClient.FindExactMatchAsync(game.Name);

                return storeArtwork?.Url;
            }

            return null;
        }

        /// <summary>
        /// Square grids for a game, by SteamGridDB game ID when known (works for every platform), otherwise by platform ID.
        /// </summary>
        private static async Task<List<SteamGridDbGrid>> GetSquareGridsAsync(SteamGridDbClient client, GameEntry game)
        {
            if (game.SteamGridDbGameId.HasValue)
            {
                return await client.GetSquareGridsByGameIdAsync(game.SteamGridDbGameId.Value);
            }

            string platformString = GamePlatformHelper.GamePlatformToSGDBApiString(game.Platform);

            // Use the external ID - for Epic the Xbox ID also contains the namespace, which SteamGridDB does not know
            return string.IsNullOrEmpty(platformString)
                ? new List<SteamGridDbGrid>()
                : await client.GetSquareGridsByPlatformIdAsync(platformString, game.ExternalPlatformId);
        }

        private static async Task<List<SteamGridDbGrid>> GetSquareIconsAsync(SteamGridDbClient client, GameEntry game)
        {
            if (game.SteamGridDbGameId.HasValue)
            {
                return await client.GetSquareIconsByGameIdAsync(game.SteamGridDbGameId.Value);
            }

            string platformString = GamePlatformHelper.GamePlatformToSGDBApiString(game.Platform);

            return string.IsNullOrEmpty(platformString)
                ? new List<SteamGridDbGrid>()
                : await client.GetSquareIconsByPlatformIdAsync(platformString, game.ExternalPlatformId);
        }

        /// <summary>
        /// Restores artwork customisation by using saved .new files to replace current images - for cases when customisation was overwritten externally, for example, by the Xbox app.
        /// </summary>
        private async Task RestoreAllChangesAsync()
        {
            IsBusy = true;

            try
            {
                StatusText.Text = "Re-applying your covers...";

                int successCount = 0;
                int noArtworkCount = 0;
                int errorCount = 0;

                foreach (GameEntry game in GameEntries.ToList())
                {
                    string imageFileName = Path.GetFileName(game.ImageFilePath ?? string.Empty);
                    string gameName = game.Name == unknownName ? imageFileName : game.Name;

                    try
                    {
                        StatusText.Text = $"Restoring {gameName} ({successCount + noArtworkCount + errorCount + 1}/{GameEntries.Count})...";

                        bool custom = GamePlatformHelper.IsCustomLibrary(game.Platform);

                        if ((!custom && (game.ImageFolder == null || string.IsNullOrEmpty(imageFileName))) ||
                            !(await FindChosenCoverAsync(game, imageFileName) is IBuffer imageBytes))
                        {
                            noArtworkCount++;
                            System.Diagnostics.Debug.WriteLine($"Skipping {gameName} for restoration: no saved cover found");

                            continue;
                        }

                        // An added game gets its cover in a file of the widget's own, and is pointed at it
                        if (custom)
                        {
                            if (await ReplaceImageCoreAsync(game, imageBytes, false))
                            {
                                successCount++;
                            }
                            else
                            {
                                errorCount++;
                            }

                            continue;
                        }

                        string extension = Path.GetExtension(imageFileName).ToLowerInvariant();

                        // Re-encode through the converter so covers saved by older versions (some only 128 px, which the
                        // Xbox app ignores) are brought up to the minimum size
                        imageBytes = await ArtworkImageConverter.ToSquareImageAsync(imageBytes, extension == ".jpg" || extension == ".jpeg");

                        await WriteArtworkFileAsync(game.ImageFolder, imageFileName, imageBytes);
                        await FileIO.WriteBufferAsync(await game.ImageFolder.CreateFileAsync(GetSiblingFileName(imageFileName, newImageExtension), CreationCollisionOption.ReplaceExisting), imageBytes);
                        await KeepCoverAsync(game, imageFileName, imageBytes);

                        game.Image = await CreateBitmapAsync(imageBytes);
                        game.ImageFileName = imageFileName;

                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        errorCount++;

                        System.Diagnostics.Debug.WriteLine($"Error restoring changes for {gameName}: {ex.Message}");
                    }
                }

                if (successCount == 0 && errorCount == 0)
                {
                    StatusText.Text = "No covers of yours to re-apply";
                }
                else
                {
                    StatusText.Text = $"Done: {successCount} re-applied, {noArtworkCount} had no cover of yours saved, {errorCount} error{(errorCount == 1 ? string.Empty : "s")}" +
                        (successCount > 0 ? $" - {restartHint}" : string.Empty);
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Error restoring changes: {ex.Message}";

                System.Diagnostics.Debug.WriteLine($"Error in RestoreAllChangesAsync: {ex.Message}");
            }
            finally
            {
                IsBusy = false;

                // Shows the empty-tab hint now that loading has finished
                RefreshDisplayedEntries();

                // Pick up a library change that arrived while busy (no-op when nothing changed)
                ReloadIfPending();
            }
        }

        /// <summary>
        /// Downloads and replaces an image for a specific game.
        /// </summary>
        /// <param name="game">The game to update</param>
        /// <param name="imageUrl">The URL of the image to download</param>
        /// <param name="updateStatusText">Whether to update the main status text</param>
        /// <returns>True if successful, false otherwise</returns>
        private async Task<bool> DownloadAndReplaceImageCoreAsync(GameEntry game, string imageUrl, bool updateStatusText = true)
        {
            if (game == null || !CanReplaceImage(game))
            {
                return false;
            }

            try
            {
                bool replaced;

                // Tiles made from an app's icon are files in the widget's own storage, not web downloads
                if (imageUrl.StartsWith(AppIconTiles.AppDataPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    replaced = await ReplaceImageCoreAsync(game, await AppIconTiles.ReadTileAsync(imageUrl), updateStatusText);

                    return await RecordCoverSourceAsync(game, imageUrl, replaced);
                }

                IBuffer downloadedBytes;

                using (HttpResponseMessage response = await sharedHttpClient.GetAsync(new Uri(imageUrl)))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        System.Diagnostics.Debug.WriteLine($"Download of {imageUrl} failed: {response.StatusCode}");

                        return false;
                    }

                    downloadedBytes = await response.Content.ReadAsBufferAsync();
                }

                replaced = await ReplaceImageCoreAsync(game, downloadedBytes, updateStatusText);

                return await RecordCoverSourceAsync(game, imageUrl, replaced);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error downloading artwork for {game.Name}: {ex.Message}");

                return false;
            }
        }

        /// <summary>
        /// Remembers where a cover came from once it has really been saved, so the list never names a source for a failed change.
        /// </summary>
        private static async Task<bool> RecordCoverSourceAsync(GameEntry game, string imageUrl, bool replaced)
        {
            if (replaced)
            {
                try
                {
                    await CoverSourceStore.SetAsync(CoverSourceStore.KeyFor(game.Platform, game.XboxPlatformId), SourceNameFor(imageUrl));
                }
                catch (Exception ex)
                {
                    // The cover itself is saved; only the label would be missing
                    System.Diagnostics.Debug.WriteLine($"Could not record cover source: {ex.Message}");
                }

                game.NotifyArtworkChanged();
            }

            return replaced;
        }

        /// <summary>
        /// Whether the widget can write artwork for this game. Custom games without an image get one created for them.
        /// </summary>
        private static bool CanReplaceImage(GameEntry game)
        {
            return GamePlatformHelper.IsCustomLibrary(game.Platform) || (game.ImageFolder != null && !string.IsNullOrEmpty(game.ImageFilePath));
        }

        /// <summary>
        /// Replaces a game's artwork with the given image (any common format; it is converted to a square image first).
        /// </summary>
        private async Task<bool> ReplaceImageCoreAsync(GameEntry game, IBuffer sourceImage, bool updateStatusText = true)
        {
            try
            {
                // A custom game gets a file of the widget's own. The Xbox app makes a picture from the game's icon when it has
                // none, and makes it again: a cover written into that file was shown in the widget, never in the Xbox app
                if (GamePlatformHelper.IsCustomLibrary(game.Platform) && (game.ImageFolder == null || !IsOwnCover(game.ImageFilePath)))
                {
                    return await CreateCustomGameImageAsync(game, sourceImage, updateStatusText);
                }

                if (game.ImageFolder == null || string.IsNullOrEmpty(game.ImageFilePath))
                {
                    return false;
                }

                IBuffer downloadedBytes = sourceImage;

                // Generate the filenames
                string imageFileName = Path.GetFileName(game.ImageFilePath);
                string backupFileName = GetSiblingFileName(imageFileName, backupImageExtension);
                string newFileName = GetSiblingFileName(imageFileName, newImageExtension);
                string extension = Path.GetExtension(imageFileName).ToLowerInvariant();

                // Always write a real, square image in the format the file name says
                IBuffer imageBytes = await ArtworkImageConverter.ToSquareImageAsync(downloadedBytes, extension == ".jpg" || extension == ".jpeg");

                // Create backup of ORIGINAL image ONLY if backup doesn't already exist
                bool backupExists = await game.ImageFolder.TryGetItemAsync(backupFileName) != null;

                if (!backupExists && await game.ImageFolder.TryGetItemAsync(imageFileName) is StorageFile existingImageFile)
                {
                    // Backup the ORIGINAL image by copying to preserve it
                    IBuffer existingBuffer = await FileIO.ReadBufferAsync(existingImageFile);
                    StorageFile backupFile = await game.ImageFolder.CreateFileAsync(backupFileName, CreationCollisionOption.ReplaceExisting);

                    await FileIO.WriteBufferAsync(backupFile, existingBuffer);

                    backupExists = true;
                }

                // Save the new image (replaces current)
                await WriteArtworkFileAsync(game.ImageFolder, imageFileName, imageBytes);

                // Xbox app versions differ in the name they read (steam_730.png or steam_730_v2.png): when the Xbox app has
                // both, both get the cover. A new name is never made, or the widget would read that one next time
                if (!GamePlatformHelper.IsCustomLibrary(game.Platform) && await game.ImageFolder.TryGetItemAsync(TwinCoverName(imageFileName)) is StorageFile)
                {
                    await WriteArtworkFileAsync(game.ImageFolder, TwinCoverName(imageFileName), imageBytes);
                }

                // Save a copy of the new image as .new file
                StorageFile newFile = await game.ImageFolder.CreateFileAsync(newFileName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBufferAsync(newFile, imageBytes);
                await KeepCoverAsync(game, imageFileName, imageBytes);

                // Reload the image in the UI
                game.Image = await CreateBitmapAsync(imageBytes);
                game.ImageFileName = imageFileName;
                game.HasBackup = backupExists;

                if (updateStatusText)
                {
                    StatusText.Text = (game.Name == unknownName ? $"Artwork {imageFileName} updated successfully" : $"Artwork for {game.Name} updated successfully") + $" - {restartHint}";
                }

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in ReplaceImageCoreAsync for {game.Name}: {ex.Message}");

                return false;
            }
        }

        /// <summary>A cover file this widget made, which the Xbox app never writes itself.</summary>
        private static bool IsOwnCover(string path) => Path.GetFileName(path ?? string.Empty).StartsWith("sgdbx-", StringComparison.OrdinalIgnoreCase);

        /// <summary>The other name the same cover goes by: steam_730.png for steam_730_v2.png and the other way round.</summary>
        private static string TwinCoverName(string imageFileName) =>
            GetLegacyCoverFileName(imageFileName) ?? Path.GetFileNameWithoutExtension(imageFileName) + "_v2" + Path.GetExtension(imageFileName);

        /// <summary>
        /// Gives a custom game that has no image its first cover: saves it to the Xbox app's custom images folder and
        /// records the path in the custom library (the Xbox app must be closed for that, as when adding games).
        /// </summary>
        private async Task<bool> CreateCustomGameImageAsync(GameEntry game, IBuffer sourceImage, bool updateStatusText)
        {
            StorageFolder imagesFolder = await CustomLibraryWriter.GetImagesFolderAsync();
            string safeId = new string(game.XboxPlatformId.Where(char.IsLetterOrDigit).ToArray());
            string imageFileName = $"sgdbx-custom-{safeId}.png";
            IBuffer imageBytes = await ArtworkImageConverter.ToSquareImageAsync(sourceImage, false);

            await WriteArtworkFileAsync(imagesFolder, imageFileName, imageBytes);

            StorageFile newFile = await imagesFolder.CreateFileAsync(GetSiblingFileName(imageFileName, newImageExtension), CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBufferAsync(newFile, imageBytes);
            await KeepCoverAsync(game, imageFileName, imageBytes);

            string imagePath = Path.Combine(imagesFolder.Path, imageFileName);

            // Only the custom library needs updating if it does not point at this file yet
            if (!string.Equals(await CustomLibraryWriter.GetImagePathAsync(game.XboxPlatformId, game.Platform == GamePlatform.App), imagePath, StringComparison.OrdinalIgnoreCase))
            {
                // The Xbox app is restarted around the change (it is reopened afterwards if it was open)
                if (!CustomLibraryWriter.IsHelperAvailable && !await EnsureXboxAppClosedAsync())
                {
                    StatusText.Text = $"The cover for {game.Name} was not added";

                    return false;
                }

                if (!await CustomLibraryWriter.SetImagePathAsync(game.XboxPlatformId, imagePath, game.Platform == GamePlatform.App))
                {
                    StatusText.Text = $"{game.Name} is no longer in the Xbox app's custom library";

                    return false;
                }

                if (CustomLibraryWriter.LastChangeWaits)
                {
                    // Shown in the widget at once; in the Xbox app after Refresh Xbox app
                    loadedManifestSignature = null;
                }
                else if (!CustomLibraryWriter.LastCommitUsedHelper)
                {
                    await ReopenXboxAppAsync();
                }

                if (!CustomLibraryWriter.LastChangeWaits)
                {
                    await Task.Delay(3000);
                }

                // The Xbox app's background helper can undo edits from its memory; say so rather than claim success
                if (!string.Equals(await CustomLibraryWriter.GetImagePathAsync(game.XboxPlatformId, game.Platform == GamePlatform.App), imagePath, StringComparison.OrdinalIgnoreCase))
                {
                    StatusText.Text = $"The Xbox app undid the cover for {game.Name} - restart the PC, then try again";

                    return false;
                }

                manifestReloadPending = true;
            }

            game.ImageFolder = imagesFolder;
            game.ImageFilePath = imagePath;
            game.Image = await CreateBitmapAsync(imageBytes);
            game.ImageFileName = imageFileName;

            if (updateStatusText)
            {
                StatusText.Text = $"Cover added for {game.Name}";
            }

            return true;
        }

        /// <summary>
        /// Writes the image the Xbox app displays, clearing and re-applying the read-only protection around the write.
        /// </summary>
        private static async Task WriteArtworkFileAsync(StorageFolder folder, string imageFileName, IBuffer imageBytes)
        {
            artworkChangedSinceXboxRestart = true;

            string imagePath = Path.Combine(folder.Path, imageFileName);

            // Write to a temporary file and swap it in only once it is complete: writing in place could leave an empty,
            // locked cover behind if the write was interrupted (seen on one game), which the Xbox app then shows as blank
            StorageFile tempFile = await folder.CreateFileAsync(imageFileName + ".sgdbtmp", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBufferAsync(tempFile, imageBytes);

            if ((await tempFile.GetBasicPropertiesAsync()).Size != imageBytes.Length)
            {
                await tempFile.DeleteAsync();

                throw new IOException($"The new artwork for {imageFileName} was not written completely");
            }

            ArtworkFileLock.Unlock(imagePath);

            await tempFile.MoveAsync(folder, imageFileName, NameCollisionOption.ReplaceExisting);

            if (AppSettings.LockArtwork)
            {
                ArtworkFileLock.Lock(imagePath);
            }
        }

        /// <summary>
        /// Handle restore backup button click
        /// </summary>
        private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
        {
            FrameworkElement source = sender as FrameworkElement;

            if (source?.Tag is GameEntry gameEntry)
            {
                await RestoreBackupAsync(gameEntry);

                ReloadIfPending();
            }
        }

        /// <summary>
        /// Restore image from backup file
        /// </summary>
        private async Task RestoreBackupAsync(GameEntry game)
        {
            string imageFileName = Path.GetFileName(game.ImageFilePath ?? string.Empty);
            string backupGameName = game.Name != unknownName ? game.Name : imageFileName;

            try
            {
                if (game.ImageFolder == null || string.IsNullOrEmpty(imageFileName))
                {
                    StatusText.Text = $"The image location for {backupGameName} is not accessible";

                    return;
                }

                StatusText.Text = $"Restoring the original cover for {backupGameName}...";

                string backupFileName = GetSiblingFileName(imageFileName, backupImageExtension);
                string newFileName = GetSiblingFileName(imageFileName, newImageExtension);

                if (!(await game.ImageFolder.TryGetItemAsync(backupFileName) is StorageFile backupFile))
                {
                    StatusText.Text = $"Backup file not found for {backupGameName}";

                    return;
                }

                // The original artwork goes back under the Xbox app's control, so remove the protection
                ArtworkFileLock.Unlock(Path.Combine(game.ImageFolder.Path, imageFileName));

                // Delete the current and saved custom images if they exist
                if (await game.ImageFolder.TryGetItemAsync(imageFileName) is StorageFile currentImageFile)
                {
                    await currentImageFile.DeleteAsync();
                }

                if (await game.ImageFolder.TryGetItemAsync(newFileName) is StorageFile newImageFile)
                {
                    await newImageFile.DeleteAsync();
                }

                // The other name the Xbox app may read gets the original too
                string twin = TwinCoverName(imageFileName);

                if (!GamePlatformHelper.IsCustomLibrary(game.Platform) && await game.ImageFolder.TryGetItemAsync(twin) is StorageFile)
                {
                    await WriteArtworkFileAsync(game.ImageFolder, twin, await FileIO.ReadBufferAsync(backupFile));
                    ArtworkFileLock.Unlock(Path.Combine(game.ImageFolder.Path, twin));
                }

                // Rename backup to become the main image
                await backupFile.RenameAsync(imageFileName, NameCollisionOption.ReplaceExisting);
                artworkChangedSinceXboxRestart = true;

                // The player wants the Xbox app's cover now, so do not put the chosen one back later
                await CoverVault.RemoveAsync(CoverKey(game));

                // Reload the image in the UI
                StorageFile imageFile = await game.ImageFolder.GetFileAsync(imageFileName);

                game.Image = await LoadBitmapAsync(imageFile);
                game.ImageFileName = imageFileName;
                game.HasBackup = false; // Backup no longer exists
                game.IsCustomised = false;

                StatusText.Text = $"Original cover restored for {backupGameName}";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Error restoring backup for {backupGameName}: {ex.Message}";

                System.Diagnostics.Debug.WriteLine($"Error in RestoreBackupAsync for {backupGameName}: {ex.Message}");
            }
        }
    }
}
