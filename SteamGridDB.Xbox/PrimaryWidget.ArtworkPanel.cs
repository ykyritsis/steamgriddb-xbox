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
    // The artwork selection panel.
    public sealed partial class PrimaryWidget
    {
        /// <summary>
        /// Handle edit button click to show grid selection panel
        /// </summary>
        private async void EditGameImage_Click(object sender, RoutedEventArgs e)
        {
            FrameworkElement source = sender as FrameworkElement;

            if (source?.Tag is GameEntry gameEntry)
            {
                await EditArtworkAsync(gameEntry, sender as Button);
            }
        }

        /// <summary>
        /// Opens the artwork panel for a game.
        /// </summary>
        /// <param name="opener">Gets the focus back when the panel closes.</param>
        internal async Task EditArtworkAsync(GameEntry game, Button opener)
        {
            lastFocusedButton = opener;
            openedWith = opener?.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
            CurrentSelectedGame = game;

            await LoadGridSelectionPanelAsync(game);
        }

        /// <summary>
        /// Load and display available grids for the selected game
        /// </summary>
        private async Task LoadGridSelectionPanelAsync(GameEntry game)
        {
            GridPanelHeaderText = game.Name;
            RenameButton.Visibility = GamePlatformHelper.IsCustomLibrary(game.Platform) ? Visibility.Visible : Visibility.Collapsed;

            await FindArtworkAsync(
                game.Name ?? $"{game.Platform} / {game.XboxPlatformId}",
                client => FindSteamGridDbArtworkAsync(client, game),
                // Game stores only return unrelated games for app names
                game.Platform == GamePlatform.App ? null : game.Name,
                GamePlatformHelper.IsCustomLibrary(game.Platform) ? game : null);
        }

        private sealed class FoundArtwork
        {
            public List<SteamGridDbGrid> Grids = new List<SteamGridDbGrid>(), Icons = new List<SteamGridDbGrid>();
            public DateTime At = DateTime.UtcNow;
        }

        // What SteamGridDB had for a game: opening the panel again should not ask again
        private static readonly Dictionary<string, FoundArtwork> foundArtwork = new Dictionary<string, FoundArtwork>();

        private async Task<FoundArtwork> FindSteamGridDbArtworkAsync(SteamGridDbClient client, GameEntry game)
        {
            if (!GamePlatformHelper.IsCustomLibrary(game.Platform) || game.SteamGridDbGameId.HasValue)
            {
                return await BothAsync(CoverKey(game) + game.SteamGridDbGameId, () => GetSquareGridsAsync(client, game), () => GetSquareIconsAsync(client, game));
            }

            // An added Steam game is known by its number, which is exact and saves looking up its name first
            if (game.Platform == GamePlatform.Custom && (await CustomLibraryWriter.GetEntriesAsync()).FirstOrDefault(e => e.Id == game.XboxPlatformId) is CustomGameEntry entry && SteamIdOf(entry) is string id)
            {
                string platform = GamePlatformHelper.GamePlatformToSGDBApiString(GamePlatform.Steam);
                FoundArtwork found = await BothAsync("steam:" + id, () => client.GetSquareGridsByPlatformIdAsync(platform, id), () => client.GetSquareIconsByPlatformIdAsync(platform, id));

                if (found.Grids.Count + found.Icons.Count > 0)
                {
                    return found;
                }
            }

            if (game.Name == unknownName || string.IsNullOrWhiteSpace(game.Name) || !((await client.SearchGameByNameAsync(game.Name)).FirstOrDefault() is SteamGridDbGame closest))
            {
                return new FoundArtwork();
            }

            if (CurrentSelectedGame == game)
            {
                GridPanelHeaderText = $"{game.Name} (closest match: {closest.Name})";
            }

            return await ArtworkOfAsync(client, closest.Id);
        }

        private static Task<FoundArtwork> ArtworkOfAsync(SteamGridDbClient client, int id) => BothAsync("sgdb:" + id, () => client.GetSquareGridsByGameIdAsync(id), () => client.GetSquareIconsByGameIdAsync(id));

        private static async Task<FoundArtwork> BothAsync(string key, Func<Task<List<SteamGridDbGrid>>> findGrids, Func<Task<List<SteamGridDbGrid>>> findIcons)
        {
            if (foundArtwork.TryGetValue(key, out FoundArtwork known) && DateTime.UtcNow - known.At < TimeSpan.FromMinutes(30))
            {
                return known;
            }

            Task<List<SteamGridDbGrid>> grids = findGrids(), icons = findIcons();
            await Task.WhenAll(grids, icons);
            var found = new FoundArtwork { Grids = grids.Result, Icons = icons.Result };

            // Nothing at all can also be a connection that failed
            if (found.Grids.Count + found.Icons.Count > 0)
            {
                foundArtwork[key] = found;
            }

            return found;
        }

        /// <summary>
        /// Opens the panel and asks every site at the same time. What has arrived is shown at once and stays where it is, so a
        /// cover never moves while somebody is about to press it: later ones go below.
        /// </summary>
        /// <param name="search">Asks SteamGridDB; null when it is not to be asked.</param>
        /// <param name="storeTitle">The title to look for in the stores, or null.</param>
        /// <param name="custom">The added game or app whose own icon is offered as well, or null.</param>
        private async Task FindArtworkAsync(string title, Func<SteamGridDbClient, Task<FoundArtwork>> search, string storeTitle, GameEntry custom)
        {
            int requestId = ++gridPanelRequestId;

            try
            {
                GridLoadingRing.IsActive = true;
                GridImagesView.Items.Clear();
                GridPanelStatus.Text = $"Looking for covers of {title}...";
                var opening = ShowGridPanelAsync();

                bool searchStores = AppSettings.UseStoreSources && !string.IsNullOrEmpty(storeTitle) && storeTitle != unknownName;
                int gridCount = 0, iconCount = 0, storeCount = 0, appIconCount = 0;
                var steamGridDbShown = new TaskCompletionSource<bool>();

                // The best ones are usually there, so the stores let it go first, but not for long
                Task first = Task.WhenAny(steamGridDbShown.Task, Task.Delay(1500));

                async Task SteamGridDbAsync()
                {
                    try
                    {
                        using (SteamGridDbClient client = search == null ? null : CreateSteamGridDbClient())
                        {
                            FoundArtwork found = client == null ? new FoundArtwork() : await search(client);

                            if (requestId == gridPanelRequestId)
                            {
                                gridCount = found.Grids.Count;
                                iconCount = found.Icons.Count;
                                AddSteamGridDbArtwork(found.Grids, found.Icons);
                            }
                        }
                    }
                    finally
                    {
                        steamGridDbShown.TrySetResult(true);
                    }
                }

                async Task AppIconsAsync()
                {
                    // Covers built from the program's own icon - always available, even when no site knows the app
                    List<AppIconTile> tiles = await AppIconTiles.CreateTilesAsync(custom.XboxPlatformId, custom.ExternalPlatformId);

                    // For apps the icon tile is usually the best choice, so it is shown first
                    if (custom.Platform != GamePlatform.App)
                    {
                        await first;
                    }

                    if (requestId == gridPanelRequestId)
                    {
                        appIconCount = tiles.Count;
                        AddArtwork(tiles.Select(t => new GridImageItem { Url = t.Uri, ThumbUrl = t.Uri, Author = $"{t.Style} background", Style = t.Style, Source = AppIconTiles.SourceName }));
                    }
                }

                async Task StoreArrivedAsync(List<StoreArtwork> artworks)
                {
                    await first;

                    if (requestId == gridPanelRequestId)
                    {
                        storeCount += artworks.Count;
                        AddArtwork(artworks.OrderByDescending(a => a.MatchScore).Select(a => new GridImageItem { Url = a.Url, ThumbUrl = a.ThumbUrl, Author = a.Title, Style = "store", Source = a.Source }));
                    }
                }

                Task steamGridDb = SteamGridDbAsync();

                await Task.WhenAll(
                    steamGridDb,
                    custom == null ? Task.CompletedTask : AppIconsAsync(),
                    searchStores ? StoreArtworkClient.SearchAllAsync(storeTitle, arrived: StoreArrivedAsync) : Task.CompletedTask,
                    opening);

                if (requestId == gridPanelRequestId)
                {
                    ShowFound(gridCount, iconCount, storeCount, appIconCount, searchStores);
                }
            }
            catch (Exception ex)
            {
                if (requestId == gridPanelRequestId)
                {
                    GridPanelStatus.Text = $"Error: {ex.Message}";
                }

                System.Diagnostics.Debug.WriteLine($"Error loading artworks: {ex.Message}");
            }
            finally
            {
                if (requestId == gridPanelRequestId)
                {
                    GridLoadingRing.IsActive = false;
                }
            }
        }

        private void AddArtwork(IEnumerable<GridImageItem> items)
        {
            bool wasEmpty = GridImagesView.Items.Count == 0;

            foreach (GridImageItem item in items)
            {
                GridImagesView.Items.Add(item);
            }

            if (wasEmpty && GridImagesView.Items.Count > 0)
            {
                FocusFirstArtwork();
            }
        }

        /// <summary>
        /// Adds SteamGridDB grids and icons to the selection panel, highest score first.
        /// </summary>
        private void AddSteamGridDbArtwork(IList<SteamGridDbGrid> grids, IList<SteamGridDbGrid> icons)
        {
            IEnumerable<SteamGridDbGrid> sortedArtworks = (grids ?? new List<SteamGridDbGrid>())
                .Concat(icons ?? new List<SteamGridDbGrid>())
                .OrderByDescending(g => g.Score);

            AddArtwork(sortedArtworks.Select(artwork => new GridImageItem
            {
                Id = artwork.Id,
                Url = artwork.Url,
                ThumbUrl = artwork.Thumb ?? artwork.Url,
                Author = artwork.Author?.Name ?? unknownName,
                Style = artwork.Style ?? "default",
                Score = artwork.Score,
                Source = steamGridDbSource
            }));
        }

        private void ShowFound(int gridCount, int iconCount, int storeCount, int appIconCount, bool searchedStores)
        {
            string problem = AppSettings.SteamGridDbApiKey == null ? "No SteamGridDB key is saved - add one in Settings for many more covers"
                : gridCount + iconCount == 0 ? SteamGridDbClient.Problem : null;

            if (problem != null)
            {
                GridPanelStatus.Text = problem;

                return;
            }

            string appIconText = appIconCount > 0 ? $"{appIconCount} made from the app's icon, " : string.Empty;

            if (gridCount + iconCount + storeCount + appIconCount == 0)
            {
                GridPanelStatus.Text = "No artworks found for this game";

                return;
            }

            string summary = $"{appIconText}found {gridCount} grid{(gridCount == 1 ? "" : "s")} and {iconCount} icon{(iconCount == 1 ? "" : "s")} on SteamGridDB" +
                (searchedStores ? $", {storeCount} from stores" : string.Empty);

            GridPanelStatus.Text = char.ToUpper(summary[0]) + summary.Substring(1);
        }

        private void FocusFirstArtwork()
        {
            // Focus the first artwork for controller navigation
            var _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (GridImagesView.Items.Count > 0)
                {
                    // Force layout update so containers are realised
                    GridImagesView.UpdateLayout();

                    // Get the first item container and focus it
                    GridViewItem firstContainer = GridImagesView.ContainerFromIndex(0) as GridViewItem;

                    firstContainer?.Focus(FocusState.Programmatic);
                }
            });
        }

        /// <summary>
        /// Handles grid image selection. Downloads and replaces the game's image.
        /// </summary>
        private async void GridImage_Click(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is GridImageItem gridItem && CurrentSelectedGame != null)
            {
                await DownloadAndReplaceImageAsync(gridItem);
            }
        }

        /// <summary>
        /// Downloads selected grid and replaces the game's image file.
        /// </summary>
        private async Task DownloadAndReplaceImageAsync(GridImageItem gridItem)
        {
            GameEntry game = CurrentSelectedGame;

            await ApplyPanelArtworkAsync("Downloading image...", () => DownloadAndReplaceImageCoreAsync(game, gridItem.Url));
        }

        /// <summary>
        /// Opens the search panel for the game in the artwork panel, e.g. when the closest match is the wrong game.
        /// </summary>
        private async void SearchOtherName_Click(object sender, RoutedEventArgs e)
        {
            GameEntry game = CurrentSelectedGame;
            Button opener = lastFocusedButton;

            if (game == null)
            {
                return;
            }

            // Keep the game selected and the original button to return focus to after the search
            lastFocusedButton = null;
            await HideGridPanelAsync();

            lastFocusedButton = opener;
            CurrentSelectedGame = game;

            await ShowSearchPanelAsync();
        }

        /// <summary>
        /// Uses artwork from any image link the user pastes.
        /// </summary>
        private async void UseImageLink_Click(object sender, RoutedEventArgs e)
        {
            GameEntry game = CurrentSelectedGame;

            if (game == null)
            {
                return;
            }

            TextBox linkBox = new TextBox
            {
                Header = "Link to an image (PNG, JPEG, WebP...) - it will be cropped to a square",
                PlaceholderText = "https://"
            };
            linkBox.GotFocus += GameSearchBox_GotFocus;
            linkBox.LostFocus += GameSearchBox_LostFocus;

            if (await CreateDialog("Use an image link", linkBox, "Use image").ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            if (!Uri.TryCreate(linkBox.Text?.Trim(), UriKind.Absolute, out Uri link) || (link.Scheme != "https" && link.Scheme != "http"))
            {
                GridPanelStatus.Text = "That is not a valid web link";

                return;
            }

            await ApplyPanelArtworkAsync("Downloading image...", () => DownloadAndReplaceImageCoreAsync(game, link.AbsoluteUri));
        }

        /// <summary>
        /// Uses an image file from this PC.
        /// </summary>
        private async void UseImageFile_Click(object sender, RoutedEventArgs e)
        {
            GameEntry game = CurrentSelectedGame;

            if (game == null)
            {
                return;
            }

            Windows.Storage.Pickers.FileOpenPicker picker = new Windows.Storage.Pickers.FileOpenPicker
            {
                ViewMode = Windows.Storage.Pickers.PickerViewMode.Thumbnail,
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary
            };

            foreach (string extension in new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".ico" })
            {
                picker.FileTypeFilter.Add(extension);
            }

            StorageFile file;

            try
            {
                file = await picker.PickSingleFileAsync();
            }
            catch (Exception ex)
            {
                // Pickers are not available in every Game Bar context
                GridPanelStatus.Text = "The file picker is not available here - use an image link instead";

                System.Diagnostics.Debug.WriteLine($"File picker failed: {ex.Message}");

                return;
            }

            if (file == null)
            {
                return;
            }

            await ApplyPanelArtworkAsync("Applying image...", async () => await ReplaceImageCoreAsync(game, await FileIO.ReadBufferAsync(file)));
        }

        /// <summary>
        /// Runs an artwork change from the artwork panel, showing progress and closing the panel when it succeeds.
        /// </summary>
        private async Task ApplyPanelArtworkAsync(string progressText, Func<Task<bool>> applyArtwork)
        {
            try
            {
                GridPanelStatus.Text = progressText;
                GridLoadingRing.IsActive = true;

                bool success = await applyArtwork();

                if (success)
                {
                    GridPanelStatus.Text = "Image updated successfully";

                    // Close panel after short delay
                    await Task.Delay(250);

                    await HideGridPanelAsync();
                }
                else
                {
                    GridPanelStatus.Text = CurrentSelectedGame != null && !CanReplaceImage(CurrentSelectedGame)
                        ? "The Xbox app image location for this game is not accessible"
                        : "Failed to download or save image";
                }

                GridLoadingRing.IsActive = false;
            }
            catch (Exception ex)
            {
                GridPanelStatus.Text = $"Error: {ex.Message}";
                GridLoadingRing.IsActive = false;
                System.Diagnostics.Debug.WriteLine($"Error downloading image: {ex.Message}");
            }
        }

        /// <summary>
        /// Show the grid selection panel with animation
        /// </summary>
        private async Task ShowGridPanelAsync()
        {
            GridSelectionPanel.Visibility = Visibility.Visible;

            // Slide up from bottom animation (like Xbox notifications)
            DoubleAnimation animation = new DoubleAnimation
            {
                From = 800,  // Start below screen
                To = 0,      // End at normal position
                Duration = TimeSpan.FromMilliseconds(250),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            Storyboard storyboard = new Storyboard();
            storyboard.Children.Add(animation);
            Storyboard.SetTarget(animation, GridPanelTransform);
            Storyboard.SetTargetProperty(animation, "Y");  // Animate Y instead of X

            storyboard.Begin();

            await Task.Delay(250);
        }

        /// <summary>
        /// Hide the grid selection panel with animation.
        /// </summary>
        private async Task HideGridPanelAsync()
        {
            // Discard any artwork still being loaded for this panel
            gridPanelRequestId++;

            // Slide down animation (reverse)
            DoubleAnimation animation = new DoubleAnimation
            {
                From = 0,
                To = 800,  // Slide below screen
                Duration = TimeSpan.FromMilliseconds(200),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };

            Storyboard storyboard = new Storyboard();
            storyboard.Children.Add(animation);
            Storyboard.SetTarget(animation, GridPanelTransform);
            Storyboard.SetTargetProperty(animation, "Y");  // Animate Y instead of X

            storyboard.Begin();

            await Task.Delay(200);

            GridSelectionPanel.Visibility = Visibility.Collapsed;
            GridImagesView.Items.Clear();
            GridLoadingRing.IsActive = false;
            CurrentSelectedGame = null;

            // Restore focus to the button that opened this panel
            lastFocusedButton?.Focus(openedWith);
            lastFocusedButton = null;

            // Apply a library change that arrived while the panel was open
            ReloadIfPending();
        }

        /// <summary>
        /// Handles close button click.
        /// </summary>
        private async void CloseGridPanel_Click(object sender, RoutedEventArgs e)
        {
            await HideGridPanelAsync();
        }

        /// <summary>
        /// Loads grid selection panel for a game by its SteamGridDB ID (or store artwork only for the synthetic result).
        /// </summary>
        private async Task LoadGridSelectionByGameIdAsync(SteamGridDbGame game)
        {
            GridPanelHeaderText = game.Name;
            RenameButton.Visibility = Visibility.Collapsed;

            await FindArtworkAsync(game.Name, game.IsStoreSearchOnly ? (Func<SteamGridDbClient, Task<FoundArtwork>>)null : client => ArtworkOfAsync(client, game.Id), game.Name, null);
        }
    }
}
