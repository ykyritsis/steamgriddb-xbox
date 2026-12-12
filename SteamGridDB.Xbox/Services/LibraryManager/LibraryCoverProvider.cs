using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Web.Http;

using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.SteamGridDB.Models;
using SteamGridDB.Xbox.Services.Stores;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// Finds and saves a square cover for a game that is about to be added.
    /// </summary>
    public static class LibraryCoverProvider
    {
        private static readonly HttpClient httpClient = new HttpClient();

        /// <summary>
        /// Saves the best cover into the Xbox app's images folder: SteamGridDB, then the console stores, then the
        /// launcher's own cover, then a tile made from the program's icon.
        /// </summary>
        /// <param name="online">False to only use the program's icon.</param>
        /// <returns>The image path, or an empty string when there is nothing to use.</returns>
        public static async Task<string> SaveCoverAsync(string title, string launcherCoverUrl, string exePath, bool online, SteamGridDbClient client, StorageFolder imagesFolder)
        {
            IBuffer cover = null;

            if (online)
            {
                cover = await TryAsync(async () => await DownloadAsync(await FindSteamGridDbCoverAsync(title, client)));

                if (cover == null && AppSettings.UseStoreSources)
                {
                    cover = await TryAsync(async () => await DownloadAsync((await StoreArtworkClient.FindExactMatchAsync(title))?.Url));
                }

                if (cover == null)
                {
                    cover = await TryAsync(() => DownloadAsync(launcherCoverUrl));
                }
            }

            string id = Guid.NewGuid().ToString("N");

            if (cover == null && !string.IsNullOrEmpty(exePath))
            {
                // The Xbox app can hide games that have no cover at all
                cover = await TryAsync(async () =>
                {
                    AppIconTile tile = (await AppIconTiles.CreateTilesAsync(id, exePath)).FirstOrDefault();

                    return tile == null ? null : await AppIconTiles.ReadTileAsync(tile.Uri);
                });
            }

            if (cover == null)
            {
                return string.Empty;
            }

            // Covers with this prefix are deleted together with their entry
            StorageFile file = await imagesFolder.CreateFileAsync($"sgdbx-lib-{id}.png", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBufferAsync(file, cover);

            return file.Path;
        }

        private static async Task<string> FindSteamGridDbCoverAsync(string title, SteamGridDbClient client)
        {
            SteamGridDbGame game = client == null ? null : await client.FindGameByExactNameAsync(title);

            if (game == null)
            {
                return null;
            }

            List<SteamGridDbGrid> grids = await client.GetSquareGridsByGameIdAsync(game.Id);

            return grids.OrderByDescending(g => g.Score).FirstOrDefault()?.Url;
        }

        private static async Task<IBuffer> DownloadAsync(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri address) || address.Scheme != "https")
            {
                return null;
            }

            using (HttpResponseMessage response = await httpClient.GetAsync(address))
            {
                return response.IsSuccessStatusCode ? await ArtworkImageConverter.ToSquareImageAsync(await response.Content.ReadAsBufferAsync(), false) : null;
            }
        }

        private static async Task<IBuffer> TryAsync(Func<Task<IBuffer>> getCover)
        {
            try
            {
                return await getCover();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not get a cover: {ex.Message}");

                return null;
            }
        }
    }
}
