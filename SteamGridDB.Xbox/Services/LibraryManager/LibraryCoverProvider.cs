using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Web.Http;

using SteamGridDB.Xbox.Models;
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
        /// launcher's own cover, then a tile made from the game's icon, and only then one from the launcher's.
        /// </summary>
        /// <param name="online">False to only use the program's icon.</param>
        /// <returns>The image path, or an empty string when there is nothing to use.</returns>
        public static async Task<string> SaveCoverAsync(ScannedGame game, string title, string exePath, bool online, SteamGridDbClient client, StorageFolder imagesFolder)
        {
            IBuffer cover = await FindCoverAsync(game, title, online, client);
            string id = Guid.NewGuid().ToString("N");

            if (cover == null && !string.IsNullOrEmpty(exePath))
            {
                // The Xbox app can hide games that have no cover at all
                cover = await TryAsync(() => MakeTileAsync(id, exePath));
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

        /// <summary>The tile made from a program's icon, or null.</summary>
        public static async Task<IBuffer> MakeTileAsync(string id, string program)
        {
            AppIconTile tile = (await AppIconTiles.CreateTilesAsync(id, program)).FirstOrDefault();

            return tile == null ? null : await AppIconTiles.ReadTileAsync(tile.Uri);
        }

        /// <summary>A cover of the game itself, or null: never one of the launcher that starts it.</summary>
        public static async Task<IBuffer> FindCoverAsync(ScannedGame game, string title, bool online, SteamGridDbClient client)
        {
            IBuffer cover = null;
            string steamId = game.StoreIds.FirstOrDefault(i => i.StartsWith("steam:", StringComparison.Ordinal))?.Substring(6);

            if (online)
            {
                cover = await TryAsync(async () => await DownloadAsync(await FindSteamGridDbCoverAsync(game, title, client)));

                if (cover == null && AppSettings.UseStoreSources)
                {
                    cover = await TryAsync(async () => await DownloadAsync((await StoreArtworkClient.FindExactMatchAsync(title))?.Url));
                }

                if (cover == null)
                {
                    cover = await TryAsync(() => DownloadAsync(game.CoverUrl));
                }

                if (cover == null && steamId != null)
                {
                    cover = await TryAsync(() => DownloadAsync($"https://shared.steamstatic.com/store_item_assets/steam/apps/{steamId}/library_600x900_2x.jpg", titleOnTop));
                }
            }

            if (cover == null && steamId != null && game.LauncherPath != null)
            {
                cover = await TryAsync(() => ReadSteamCoverAsync(System.IO.Path.GetDirectoryName(game.LauncherPath), steamId));
            }

            if (cover == null && game.LauncherPath != null && game.InstallFolder != null)
            {
                cover = await TryAsync(async () =>
                {
                    string program = (await Task.Run(() => GameFolderScanner.ScanGame(game.InstallFolder)))?.Executables.OrderByDescending(e => e.Score).FirstOrDefault()?.Path;

                    return program == null ? null : await MakeTileAsync(Guid.NewGuid().ToString("N"), program);
                });
            }

            return cover;
        }

        // Steam's covers are tall, and most have the title in the upper half
        private const double titleOnTop = 0.23;

        /// <summary>
        /// The cover Steam shows in its own library. It keeps them on disk, newer ones in a folder with a name that says
        /// nothing, and those cannot be asked for online.
        /// </summary>
        private static async Task<IBuffer> ReadSteamCoverAsync(string steamFolder, string id)
        {
            string path = await Task.Run(() =>
            {
                string folder = $@"{steamFolder}\appcache\librarycache\{id}";
                List<FileItem> items = NativeFiles.List(folder) ?? new List<FileItem>();

                return items.Concat(items.Where(i => i.IsFolder).SelectMany(i => NativeFiles.List(i.Path) ?? new List<FileItem>()))
                    .FirstOrDefault(i => !i.IsFolder && (i.Name == "library_600x900.jpg" || i.Name == "library_capsule.jpg"))?.Path;
            });

            return path == null ? null : await ArtworkImageConverter.ToSquareImageAsync(await FileIO.ReadBufferAsync(await StorageFile.GetFileFromPathAsync(path)), false, fromTop: titleOnTop);
        }

        private static async Task<string> FindSteamGridDbCoverAsync(ScannedGame scanned, string title, SteamGridDbClient client)
        {
            if (client == null)
            {
                return null;
            }

            var grids = new List<SteamGridDbGrid>();
            string[] storeId = scanned.StoreIds.FirstOrDefault()?.Split(':');
            string platform = storeId == null ? null : GamePlatformHelper.GamePlatformToSGDBApiString(GamePlatformHelper.FromXboxDirectory(storeId[0]));

            // Exact for a store's own ID; by name when SteamGridDB does not know it
            if (platform != null)
            {
                try
                {
                    grids = await client.GetSquareGridsByPlatformIdAsync(platform, storeId.Last());
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"No cover by ID for {title}: {ex.Message}");
                }
            }

            if (grids.Count == 0)
            {
                SteamGridDbGame game = await client.FindGameByExactNameAsync(title);

                if (game != null)
                {
                    grids = await client.GetSquareGridsByGameIdAsync(game.Id);
                }
            }

            return grids.OrderByDescending(g => g.Score).FirstOrDefault()?.Url;
        }

        private static async Task<IBuffer> DownloadAsync(string url, double fromTop = 0.5)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri address) || address.Scheme != "https")
            {
                return null;
            }

            using (HttpResponseMessage response = await httpClient.GetAsync(address))
            {
                return response.IsSuccessStatusCode ? await ArtworkImageConverter.ToSquareImageAsync(await response.Content.ReadAsBufferAsync(), false, fromTop: fromTop) : null;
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
