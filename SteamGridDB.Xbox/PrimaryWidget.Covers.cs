using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Steam;
using SteamGridDB.Xbox.Services.Xbox;
using SteamGridDB.Xbox.Services.SteamGridDB;

namespace SteamGridDB.Xbox
{
    // Looking after covers without being asked: putting back the ones the Xbox app reset and filling in games that have
    // none. Also the filter above the list.
    public sealed partial class PrimaryWidget
    {
        private const string coverTriesFile = "cover-tries.json";
        private const int maxCoversToFill = 12;

        private DateTime coversChecked = DateTime.MinValue;

        private static string CoverKey(GameEntry game) => CoverSourceStore.KeyFor(game.Platform, game.XboxPlatformId);

        /// <summary>
        /// Keeps a copy of a chosen cover in the widget's own storage. The cover itself is already in place, so a problem
        /// here must not count as a failed change.
        /// </summary>
        private static async Task KeepCoverAsync(GameEntry game, string coverFile, IBuffer image)
        {
            game.IsCustomised = true;

            try
            {
                await CoverVault.SaveAsync(CoverKey(game), coverFile, image);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not keep a copy of the cover for {game.Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// The player's cover for a game: the copy next to it or, when the Xbox app wiped its folder, the widget's own.
        /// Null when the game has none.
        /// </summary>
        private async Task<IBuffer> FindChosenCoverAsync(GameEntry game, string coverFile)
        {
            if (game.ImageFolder != null && !string.IsNullOrEmpty(coverFile) &&
                await game.ImageFolder.TryGetItemAsync(GetSiblingFileName(coverFile, newImageExtension)) is StorageFile newFile)
            {
                IBuffer image = await FileIO.ReadBufferAsync(newFile);

                if (image.Length > 0)
                {
                    return image;
                }
            }

            CoverVault.Entry kept = CoverVault.Find(CoverKey(game));

            return kept == null || await IsOtherPictureAsync(game, coverFile, kept) ? null : await CoverVault.ReadAsync(CoverKey(game));
        }

        /// <summary>
        /// A custom game names its own picture file. Another file can mean the player picked a new picture in the Xbox app,
        /// but an Xbox app update also points games at an icon it made itself, or at nothing. Only a real picture counts
        /// as the player's choice: an icon-sized file, an empty path or a missing file is the Xbox app resetting it.
        /// </summary>
        private static async Task<bool> IsOtherPictureAsync(GameEntry game, string coverFile, CoverVault.Entry kept)
        {
            const ulong biggestIcon = 200000;   // real covers are many times this

            if (!GamePlatformHelper.IsCustomLibrary(game.Platform) || string.IsNullOrEmpty(coverFile) || game.ImageFolder == null ||
                string.Equals(kept.CoverFile, coverFile, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return await game.ImageFolder.TryGetItemAsync(coverFile) is StorageFile shown && (await shown.GetBasicPropertiesAsync()).Size > biggestIcon;
        }

        /// <summary>
        /// Puts back covers the Xbox app reset and finds one for games that have none, unless that is switched off.
        /// Returns what was done in words, or null when there was nothing to do. The caller has set IsBusy.
        /// </summary>
        private async Task<string> LookAfterCoversAsync()
        {
            coversChecked = DateTime.UtcNow;

            int putBack = 0;
            int filled = 0;

            try
            {
                await CoverVault.EnsureLoadedAsync();

                foreach (GameEntry game in GameEntries.ToList())
                {
                    try
                    {
                        if (await PutBackCoverAsync(game))
                        {
                            putBack++;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Could not check the cover for {game.Name}: {ex.Message}");
                    }
                }

                if (AppSettings.LookAfterCovers)
                {
                    filled = await FillMissingCoversAsync() + await ReplaceLauncherIconsAsync();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not look after the covers: {ex.Message}");
            }

            List<string> done = new List<string>();

            if (putBack > 0)
            {
                done.Add($"Put back {putBack} cover{(putBack == 1 ? string.Empty : "s")} the Xbox app had reset");
            }

            if (filled > 0)
            {
                done.Add($"{(putBack > 0 ? "found" : "Found")} covers for {filled} game{(filled == 1 ? string.Empty : "s")} without a good one");
            }

            return done.Count == 0 ? null : $"{string.Join(" and ", done)} - {restartHint}";
        }

        /// <summary>
        /// Makes sure the widget has its own copy of the cover chosen for a game, and puts it back when the Xbox app
        /// shows another one. Returns true when the cover was put back.
        /// </summary>
        private async Task<bool> PutBackCoverAsync(GameEntry game)
        {
            string coverFile = Path.GetFileName(game.ImageFilePath ?? string.Empty);
            bool custom = GamePlatformHelper.IsCustomLibrary(game.Platform);

            // An added game the Xbox app left without a picture can still get its cover back; a store game cannot
            if (!custom && (game.ImageFolder == null || string.IsNullOrEmpty(coverFile)))
            {
                return false;
            }

            string key = CoverKey(game);
            CoverVault.Entry kept = CoverVault.Find(key);

            // Covers chosen before the widget kept its own copies, or changed by something else that keeps the copy in step
            if (game.ImageFolder != null && !string.IsNullOrEmpty(coverFile) &&
                await game.ImageFolder.TryGetItemAsync(GetSiblingFileName(coverFile, newImageExtension)) is StorageFile newFile)
            {
                ulong size = (await newFile.GetBasicPropertiesAsync()).Size;

                if (size > 0 && (kept == null || kept.Size != size))
                {
                    await CoverVault.SaveAsync(key, coverFile, await FileIO.ReadBufferAsync(newFile));
                    kept = CoverVault.Find(key);
                }
            }

            if (kept == null)
            {
                return false;
            }

            if (await IsOtherPictureAsync(game, coverFile, kept))
            {
                await CoverVault.RemoveAsync(key);

                return false;
            }

            if (game.ImageFolder != null && !string.IsNullOrEmpty(coverFile) && await game.ImageFolder.TryGetItemAsync(coverFile) is StorageFile shown && (await shown.GetBasicPropertiesAsync()).Size == kept.Size)
            {
                game.IsCustomised = true;

                return false;
            }

            if (!AppSettings.LookAfterCovers || !(await CoverVault.ReadAsync(key) is IBuffer image))
            {
                return false;
            }

            StatusText.Text = $"Putting back your cover for {game.Name}...";

            return await ReplaceImageCoreAsync(game, image, false);
        }

        /// <summary>
        /// Finds a cover for games the Xbox app shows without one. Only empty spots are filled, never an existing cover,
        /// and a game no site has a cover for is tried again after a day.
        /// </summary>
        private async Task<int> FillMissingCoversAsync()
        {
            bool useStores = AppSettings.UseStoreSources;
            JsonObject tries = await LocalJson.ReadObjectAsync(coverTriesFile);
            double now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            List<GameEntry> games = GameEntries
                .Where(g => !g.HasImage && g.ImageFolder != null && !string.IsNullOrEmpty(g.ImageFilePath) && !GamePlatformHelper.IsCustomLibrary(g.Platform)
                    && (g.HasSteamGridDBMatch || (useStores && g.Name != unknownName)) && now - tries.GetNamedNumber(CoverKey(g), 0) > 24 * 3600)
                .Take(maxCoversToFill)
                .ToList();

            if (games.Count == 0)
            {
                return 0;
            }

            int filled = 0;

            using (SteamGridDbClient client = CreateSteamGridDbClient())
            {
                foreach (GameEntry game in games)
                {
                    StatusText.Text = $"Finding a cover for {game.Name}...";
                    tries[CoverKey(game)] = JsonValue.CreateNumberValue(now);

                    try
                    {
                        string url = await FindBestArtworkUrlAsync(client, game, useStores);

                        if (url != null && await DownloadAndReplaceImageCoreAsync(game, url, false))
                        {
                            filled++;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Could not find a cover for {game.Name}: {ex.Message}");
                    }
                }
            }

            await LocalJson.WriteAsync(coverTriesFile, tries.Stringify());

            return filled;
        }

        /// <summary>
        /// Added Steam games no site had a cover for used to get Steam's icon, all the same one. Gives them a cover of their
        /// own. One the player chose is never touched, and a game without a better one is tried again after a day.
        /// </summary>
        private async Task<int> ReplaceLauncherIconsAsync()
        {
            const ulong biggestTile = 200000;   // real covers are many times this

            var suspects = new List<KeyValuePair<GameEntry, string>>();

            foreach (CustomGameEntry entry in await CustomLibraryWriter.GetEntriesAsync())
            {
                GameEntry game = SteamIdOf(entry) == null ? null : FindCustomGame(entry.Id);

                if (game?.ImageFolder != null && game.HasImage && !game.IsCustomised && !game.HasBackup &&
                    await game.ImageFolder.TryGetItemAsync(Path.GetFileName(game.ImageFilePath ?? string.Empty)) is StorageFile file && (await file.GetBasicPropertiesAsync()).Size < biggestTile)
                {
                    suspects.Add(new KeyValuePair<GameEntry, string>(game, SteamIdOf(entry)));
                }
            }

            if (suspects.Count == 0 || !(await SteamLibraryScanner.FindSteamFolderAsync(AppSettings.SteamPath) is StorageFolder steam))
            {
                return 0;
            }

            string launcher = Path.Combine(steam.Path, "steam.exe");
            IBuffer icon = await LibraryCoverProvider.MakeTileAsync("launcher-steam", launcher);

            if (icon == null)
            {
                return 0;
            }

            JsonObject tries = await LocalJson.ReadObjectAsync(coverTriesFile);
            double now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Dictionary<string, string> folders = (await SteamLibraryScanner.GetInstalledGamesAsync(steam)).ToDictionary(g => g.AppId, g => g.InstallFolder);
            int replaced = 0;

            using (SteamGridDbClient client = CreateSteamGridDbClient())
            {
                foreach (KeyValuePair<GameEntry, string> suspect in suspects)
                {
                    GameEntry game = suspect.Key;

                    try
                    {
                        IBuffer cover = await FileIO.ReadBufferAsync(await game.ImageFolder.GetFileAsync(Path.GetFileName(game.ImageFilePath)));

                        if (now - tries.GetNamedNumber(CoverKey(game), 0) < 24 * 3600 || !(await SamePictureAsync(cover, icon)))
                        {
                            continue;
                        }

                        StatusText.Text = $"Finding a cover for {game.Name}...";
                        tries[CoverKey(game)] = JsonValue.CreateNumberValue(now);
                        folders.TryGetValue(suspect.Value, out string folder);

                        var scanned = new ScannedGame { RawName = game.Name, StoreIds = { "steam:" + suspect.Value }, LauncherPath = launcher, InstallFolder = folder };

                        if (await LibraryCoverProvider.FindCoverAsync(scanned, game.Name, true, client) is IBuffer better && await ReplaceImageCoreAsync(game, better, false))
                        {
                            replaced++;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Could not replace the icon of {game.Name}: {ex.Message}");
                    }
                }
            }

            await LocalJson.WriteAsync(coverTriesFile, tries.Stringify());

            return replaced;
        }

        /// <summary>Compared by what is on them: the same picture can be written to a file in more than one way.</summary>
        private static async Task<bool> SamePictureAsync(IBuffer one, IBuffer other)
        {
            byte[] a = await SmallPixelsAsync(one), b = await SmallPixelsAsync(other);

            return a.Zip(b, (x, y) => Math.Abs(x - y)).Average() < 2;
        }

        private static async Task<byte[]> SmallPixelsAsync(IBuffer picture)
        {
            using (InMemoryRandomAccessStream stream = await ToStreamAsync(picture))
            {
                BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
                var small = new BitmapTransform { ScaledWidth = 32, ScaledHeight = 32, InterpolationMode = BitmapInterpolationMode.Fant };

                return (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, small, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
            }
        }

        /// <summary>
        /// The Xbox app can reset covers while the widget is hidden, without changing its list of games.
        /// </summary>
        private async Task CheckCoversWhenShownAsync()
        {
            if (IsBusy || GameEntries.Count == 0 || DateTime.UtcNow - coversChecked < TimeSpan.FromSeconds(60) ||
                GridSelectionPanel.Visibility == Visibility.Visible || GameSearchPanel.Visibility == Visibility.Visible)
            {
                return;
            }

            IsBusy = true;

            string before = StatusText.Text;

            try
            {
                StatusText.Text = await LookAfterCoversAsync() ?? before;
            }
            finally
            {
                IsBusy = false;
                ReloadIfPending();
            }
        }

        // ------------------------------------------------------------------ filter

        private string listFilter = string.Empty;

        private static bool Matches(GameEntry game, string filter)
        {
            switch (filter)
            {
                case "nocover":
                    return !game.HasImage;
                case "mine":
                    return game.HasImage && (game.IsCustomised || game.HasBackup);
                case "xbox":
                    return game.HasImage && !game.IsCustomised && !game.HasBackup;
                case "added":
                    return game.Platform == GamePlatform.Custom || game.Platform == GamePlatform.App;
                case "opti":
                    return !string.IsNullOrEmpty(game.OptiLabel);
                default:
                    return true;
            }
        }

        private void Filter_Click(object sender, RoutedEventArgs e)
        {
            SetFilter((sender as FrameworkElement)?.Tag as string ?? string.Empty);
        }

        private void ClearFilter_Click(object sender, RoutedEventArgs e)
        {
            SetFilter(string.Empty);
        }

        private void SetFilter(string filter)
        {
            listFilter = filter;

            string label = null;

            foreach (ToggleMenuFlyoutItem item in FilterMenu.Items.OfType<ToggleMenuFlyoutItem>().Where(i => i != SortName && i != SortPlatform && i != SortMissing))
            {
                item.IsChecked = (string)item.Tag == filter;

                if (item.IsChecked)
                {
                    label = item.Text;
                }
            }

            FilterGlyph.Foreground = Palette.Get(filter.Length > 0 ? "Accent" : "Soft");
            FilterNote.Visibility = filter.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            FilterNoteText.Text = "Showing: " + label;
            RefreshDisplayedEntries();
        }
    }
}
