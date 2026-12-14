using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Streams;

using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>
    /// Streamed games outside the Streaming tab: whether one is playing, and their covers in the Xbox app.
    /// </summary>
    public static class StreamLink
    {
        private static string folder => HelperLink.Streaming.Folder;

        /// <summary>The Xbox app's own logo, which the helper copies from the app on this device. Null until it has.</summary>
        public static Windows.UI.Xaml.Media.Imaging.BitmapImage XboxLogo()
        {
            if (File.Exists(Path.Combine(folder, "art", "logo-xbox.png")))
            {
                return new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appdata:///local/Streaming/art/logo-xbox.png")) { DecodePixelWidth = 64 };
            }

            if (!HelperLink.Streaming.WasStarted)
            {
                HelperLink.Streaming.Look();
                _ = HelperLink.Streaming.StartAsync();
            }

            return null;
        }

        /// <summary>Whether a game started from a cover or from this tab is streaming now. The player's file is gone as soon as it ends.</summary>
        public static bool IsStreaming => NativeFiles.FileExists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\Local\XboxLibraryManager\session.json"));

        // ------------------------------------------------------------------ covers in the Xbox app

        private const string playerName = "StreamPlay.exe";

        /// <summary>Whether an entry of the Xbox app's library is a streamed game.</summary>
        public static bool IsStreamed(CustomGameEntry entry) => string.Equals(entry.ExecutableName, playerName, StringComparison.OrdinalIgnoreCase);

        /// <summary>The game an entry streams, as the PC calls it.</summary>
        public static string NameOf(CustomGameEntry entry) => Regex.Match(entry.ExecutableCommandArgs ?? string.Empty, "--name \"([^\"]+)\"$").Groups[1].Value;

        public static string PcOf(CustomGameEntry entry) => Regex.Match(entry.ExecutableCommandArgs ?? string.Empty, "--pc \"([^\"]*)\"").Groups[1].Value;

        /// <summary>Makes the library entry of a streamed game, with a square cover that has a cloud on it.</summary>
        /// <param name="name">What the Xbox app calls it.</param>
        /// <param name="isTool">The desktop or Steam itself. Looking for a cover by that name would find some unrelated game.</param>
        /// <param name="art">The picture the PC offers, used when no square cover is found.</param>
        public static async Task<CustomGameEntry> CreateEntryAsync(string player, string host, string pc, string game, string name, bool isTool, string art, SteamGridDbClient client, StorageFolder imagesFolder)
        {
            string title = Regex.Replace(name, "[™®©]", string.Empty).Trim();
            string cover = isTool ? string.Empty : await LibraryCoverProvider.SaveCoverAsync(new ScannedGame { RawName = game }, title, null, true, client, imagesFolder);

            if (cover.Length == 0 && art != null)
            {
                IBuffer picture = await FileIO.ReadBufferAsync(await StorageFile.GetFileFromPathAsync(Path.Combine(folder, "art", art)));
                StorageFile file = await imagesFolder.CreateFileAsync($"sgdbx-lib-{Guid.NewGuid():N}.png", CreationCollisionOption.ReplaceExisting);

                await FileIO.WriteBufferAsync(file, await ArtworkImageConverter.ToSquareImageAsync(picture, false));
                cover = file.Path;
            }

            if (cover.Length > 0)
            {
                StorageFile file = await StorageFile.GetFileFromPathAsync(cover);
                StorageFile badge = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/CloudBadge.png"));

                await FileIO.WriteBufferAsync(file, await ArtworkImageConverter.AddBadgeAsync(await FileIO.ReadBufferAsync(file), await FileIO.ReadBufferAsync(badge)));
            }

            return new CustomGameEntry
            {
                Title = title,
                InstallLocation = Path.GetDirectoryName(player).TrimEnd('\\') + "\\",
                ExecutableName = playerName,
                ExecutableCommandArgs = $"play --host {host} --pc \"{pc.Replace("\"", string.Empty)}\" --name \"{game}\"",
                ImagePath = cover
            };
        }
    }
}
