using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;

namespace SteamGridDB.Xbox
{
    // Which covers are unpacked in memory: those of the rows on screen and a few around them. The small copies on disk
    // (ThumbnailCache) bring the rest back in a moment, and nothing is kept while another tab is open.
    public sealed partial class PrimaryWidget
    {
        private const int picturesKept = 30;

        private readonly HashSet<GameEntry> onScreen = new HashSet<GameEntry>();
        private readonly List<GameEntry> offScreen = new List<GameEntry>();   // longest ago first
        private readonly HashSet<GameEntry> loadingPicture = new HashSet<GameEntry>();
        private DispatcherTimer letGoTimer;

        /// <summary>
        /// Whether a cover file holds a picture. One that was shrunk before does, so only new files are opened.
        /// </summary>
        private static async Task<bool> HasPictureAsync(StorageFile file)
        {
            if (File.Exists(await ThumbnailCache.PathForAsync(file)))
            {
                return true;
            }

            await LoadBitmapAsync(file);

            return true;
        }

        private async void GameEntriesListView_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (!(args.Item is GameEntry game))
            {
                return;
            }

            if (!args.InRecycleQueue)
            {
                onScreen.Add(game);
                offScreen.Remove(game);
                await ShowPictureAsync(game);

                return;
            }

            onScreen.Remove(game);
            offScreen.Remove(game);
            offScreen.Add(game);

            // Under Add games the list of added games shows covers as well
            while (offScreen.Count > picturesKept && selectedTab != LibraryTab.AddGames)
            {
                if (offScreen[0] != CurrentSelectedGame)
                {
                    offScreen[0].ShowPicture(null);
                }

                offScreen.RemoveAt(0);
            }
        }

        /// <summary>Unpacks a game's cover when it is not there yet.</summary>
        internal async Task ShowPictureAsync(GameEntry game)
        {
            if (game == null || !game.HasImage || game.Image != null || game.ImageFolder == null || !loadingPicture.Add(game))
            {
                return;
            }

            try
            {
                if (await game.ImageFolder.TryGetItemAsync(Path.GetFileName(game.ImageFilePath ?? string.Empty)) is StorageFile file)
                {
                    BitmapImage picture = await LoadBitmapAsync(file);

                    // A new cover can have been chosen in the meantime
                    if (game.HasImage && game.Image == null)
                    {
                        game.ShowPicture(picture);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not show the cover of {game.Name}: {ex.Message}");
            }
            finally
            {
                loadingPicture.Remove(game);
            }
        }

        internal async Task ShowPicturesAsync(IEnumerable<GameEntry> games)
        {
            foreach (GameEntry game in games.ToList())
            {
                await ShowPictureAsync(game);
            }
        }

        private async void LibraryShown()
        {
            letGoTimer?.Stop();
            await ShowPicturesAsync(selectedTab == LibraryTab.AddGames ? AddGames.AddedGames.Concat(onScreen) : onScreen);
        }

        /// <summary>Another tab is open or the widget is hidden. Not at once: going back and forth between tabs should cost nothing.</summary>
        private void LibraryHidden()
        {
            if (letGoTimer == null)
            {
                letGoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                letGoTimer.Tick += (s, e) =>
                {
                    letGoTimer.Stop();

                    // A cover is being picked or work is going on: that stays as it is
                    if (IsBusy || IsInTheMiddle)
                    {
                        return;
                    }

                    foreach (GameEntry game in GameEntries)
                    {
                        game.ShowPicture(null);
                    }

                    offScreen.Clear();

                    // The garbage collector does not see how big the unpacked pictures are
                    var _ = Task.Run(() => GC.Collect());
                };
            }

            letGoTimer.Start();
        }
    }
}
