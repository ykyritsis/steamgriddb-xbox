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
    /// The widget's side of the Streaming tab: the file protocol with the helper (see Helper\Stream\Program.cs), and the
    /// covers of streamed games in the Xbox app.
    /// </summary>
    public static class StreamLink
    {
        private static readonly string folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, "Streaming");
        private static DateTime lastStart = DateTime.MinValue;

        // ------------------------------------------------------------------ the helper

        /// <summary>The helper's state as text, or null when there is none or it is being replaced.</summary>
        public static string ReadState()
        {
            try
            {
                string path = Path.Combine(folder, "state.json");

                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Tells the helper someone is looking. It exits soon after this stops.</summary>
        public static void Ping()
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "ping"), string.Empty);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>The Xbox app's own logo, which the helper copies from the app on this device. Null until it has.</summary>
        public static Windows.UI.Xaml.Media.Imaging.BitmapImage XboxLogo()
        {
            if (File.Exists(Path.Combine(folder, "art", "logo-xbox.png")))
            {
                return new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appdata:///local/Streaming/art/logo-xbox.png")) { DecodePixelWidth = 64 };
            }

            if (lastStart == DateTime.MinValue)
            {
                Ping();
                _ = StartAsync();
            }

            return null;
        }

        /// <summary>Starts the helper. It keeps itself to one copy, so an extra call does nothing.</summary>
        public static async Task StartAsync()
        {
            if (DateTime.UtcNow - lastStart < TimeSpan.FromSeconds(4))
            {
                return;
            }

            lastStart = DateTime.UtcNow;

            try
            {
                await FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync("Stream");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());   // tried again in a few seconds
            }
        }

        public static void Send(string command, string key = "", string value = "")
        {
            long id = DateTime.UtcNow.Ticks;
            var request = new JsonObject
            {
                ["id"] = JsonValue.CreateNumberValue(id / 10000),
                ["cmd"] = JsonValue.CreateStringValue(command),
                ["key"] = JsonValue.CreateStringValue(key ?? string.Empty),
                ["value"] = JsonValue.CreateStringValue(value ?? string.Empty)
            };
            string path = Path.Combine(folder, "req-" + id.ToString("D20") + ".json");

            Directory.CreateDirectory(folder);
            File.WriteAllText(path + ".tmp", request.Stringify());
            File.Move(path + ".tmp", path);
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
