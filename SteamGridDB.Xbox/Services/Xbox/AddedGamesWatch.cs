using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;

namespace SteamGridDB.Xbox.Services.Xbox
{
    /// <summary>
    /// Remembers the games the player added, so the widget notices when the Xbox app drops some by itself (it does that
    /// for a game whose folder it cannot find, and tells the player the game was uninstalled). Games the widget removes
    /// are forgotten at that moment, so only the Xbox app's own removals count as lost.
    /// </summary>
    public static class AddedGamesWatch
    {
        private const string fileName = "added-games.json";
        private const string backupFolderName = "CustomLibraryBackups";

        private static JsonObject known;

        /// <summary>
        /// Compares the added games now with the ones seen before and returns those that are gone. The first time,
        /// the newest backup the widget made stands in for what was seen before.
        /// </summary>
        public static async Task<List<KeyValuePair<string, JsonObject>>> CheckAsync(IEnumerable<KeyValuePair<string, IJsonValue>> current)
        {
            var lost = new List<KeyValuePair<string, JsonObject>>();

            try
            {
                Dictionary<string, JsonObject> now = Entries(current);
                bool seeded = false;

                if (known == null)
                {
                    known = await ReadAsync();
                }

                if (known == null)
                {
                    known = await ReadNewestBackupAsync() ?? new JsonObject();
                    seeded = true;
                }

                foreach (KeyValuePair<string, IJsonValue> entry in known.ToList())
                {
                    if (now.ContainsKey(entry.Key) || entry.Value.ValueType != JsonValueType.Object || WaitingRemovals.Contains(entry.Key, false))
                    {
                        continue;
                    }

                    JsonObject game = entry.Value.GetObject();

                    // A backup also holds games the widget removed before it kept this list: their own cover is gone with them
                    if (seeded && await RemovedByWidgetAsync(game))
                    {
                        known.Remove(entry.Key);

                        continue;
                    }

                    lost.Add(new KeyValuePair<string, JsonObject>(entry.Key, game));
                }

                // Removed in the Xbox app by the player, so not missing
                if (!seeded && WasMeant(lost.Select(g => g.Value).ToList(), known.Count))
                {
                    foreach (KeyValuePair<string, JsonObject> entry in lost)
                    {
                        known.Remove(entry.Key);
                    }

                    lost.Clear();
                }

                // Games added since are remembered too; the lost ones stay until the player decides
                foreach (KeyValuePair<string, JsonObject> entry in now)
                {
                    known[entry.Key] = JsonObject.Parse(entry.Value.Stringify());
                }

                await SaveAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not check the added games: {ex.Message}");
            }

            return lost;
        }

        /// <summary>
        /// The Xbox app drops a game by itself when it cannot find its folder: a drive that is not connected, or all of them
        /// at once after an update. One or two gone from the drive Windows is on, with their files still there, is the player.
        /// </summary>
        private static bool WasMeant(List<JsonObject> gone, int before)
        {
            string drive = System.IO.Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

            return gone.Count > 0 && gone.Count <= 2 && gone.Count < before && !string.IsNullOrEmpty(drive) &&
                gone.All(g => g.GetNamedString("installLocation", string.Empty).StartsWith(drive, StringComparison.OrdinalIgnoreCase) && ProgramExists(g));
        }

        /// <summary>The widget removed these, or the player does not want them back.</summary>
        public static async Task ForgetAsync(IEnumerable<string> keys)
        {
            try
            {
                if (known == null)
                {
                    known = await ReadAsync();
                }

                if (known == null)
                {
                    return;
                }

                foreach (string key in keys)
                {
                    known.Remove(key);
                }

                await SaveAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not update the added games: {ex.Message}");
            }
        }

        /// <summary>Whether the program a game starts is still there; without it the Xbox app drops the game again.</summary>
        public static bool ProgramExists(JsonObject game)
        {
            try
            {
                string folder = game.GetNamedString("installLocation", string.Empty);
                string program = game.GetNamedString("executableName", string.Empty);

                return folder.Length > 0 && program.Length > 0 && LibraryManager.NativeFiles.FileExists(System.IO.Path.Combine(folder, program));
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static Dictionary<string, JsonObject> Entries(IEnumerable<KeyValuePair<string, IJsonValue>> current)
        {
            var entries = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, IJsonValue> entry in current)
            {
                if (entry.Key != "version" && entry.Value.ValueType == JsonValueType.Object)
                {
                    entries[entry.Key] = entry.Value.GetObject();
                }
            }

            return entries;
        }

        private static async Task<bool> RemovedByWidgetAsync(JsonObject game)
        {
            string cover = game.GetNamedString("imagePath", string.Empty);

            if (!System.IO.Path.GetFileName(cover).StartsWith("sgdbx-", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                await StorageFile.GetFileFromPathAsync(cover);

                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static async Task<JsonObject> ReadAsync()
        {
            if (await ApplicationData.Current.LocalFolder.TryGetItemAsync(fileName) is StorageFile file &&
                JsonObject.TryParse(await FileIO.ReadTextAsync(file), out JsonObject root))
            {
                return root;
            }

            return null;
        }

        private static async Task<JsonObject> ReadNewestBackupAsync()
        {
            if (!(await ApplicationData.Current.LocalFolder.TryGetItemAsync(backupFolderName) is StorageFolder backups))
            {
                return null;
            }

            StorageFile newest = (await backups.GetFilesAsync())
                .Where(f => f.Name.StartsWith("CustomLibraryManagement_", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .FirstOrDefault();

            if (newest == null || !JsonObject.TryParse(await FileIO.ReadTextAsync(newest), out JsonObject root) ||
                !root.ContainsKey("gameCache") || root["gameCache"].ValueType != JsonValueType.Object)
            {
                return null;
            }

            var games = new JsonObject();

            foreach (KeyValuePair<string, JsonObject> entry in Entries(root.GetNamedObject("gameCache")))
            {
                games[entry.Key] = entry.Value;
            }

            return games;
        }

        private static async Task SaveAsync()
        {
            StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(file, known.Stringify());
        }
    }
}
