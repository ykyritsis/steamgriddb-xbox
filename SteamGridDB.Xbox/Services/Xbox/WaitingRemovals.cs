using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;

namespace SteamGridDB.Xbox.Services.Xbox
{
    /// <summary>
    /// Games and apps the player removed while the Xbox app was open. The Xbox app would undo the change unless it is
    /// restarted, and nobody wants it to close in front of them. So the widget leaves them out from that moment on, and they
    /// go from the Xbox app's own list with its next restart.
    /// </summary>
    public static class WaitingRemovals
    {
        private const string fileName = "waiting-removals.json";

        // Key in the library -> its cover file. One list for games, one for apps
        private static Dictionary<string, string>[] lists;

        public static async Task EnsureLoadedAsync()
        {
            if (lists != null)
            {
                return;
            }

            var loaded = new[] { Empty(), Empty() };

            try
            {
                if (await ApplicationData.Current.LocalFolder.TryGetItemAsync(fileName) is StorageFile file && JsonObject.TryParse(await FileIO.ReadTextAsync(file), out JsonObject root))
                {
                    for (int i = 0; i < 2; i++)
                    {
                        foreach (KeyValuePair<string, IJsonValue> entry in root.GetNamedObject(i == 1 ? "apps" : "games", new JsonObject()))
                        {
                            loaded[i][entry.Key] = entry.Value.GetString();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not read the waiting removals: {ex.Message}");
            }

            lists = lists ?? loaded;
        }

        private static Dictionary<string, string> Empty() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, string> List(bool apps) => lists == null ? Empty() : lists[apps ? 1 : 0];

        public static int Count => List(false).Count + List(true).Count;

        public static int CountOf(bool apps) => List(apps).Count;

        public static bool Contains(string key, bool apps) => List(apps).ContainsKey(key);

        public static async Task AddAsync(IEnumerable<KeyValuePair<string, string>> entries, bool apps)
        {
            await EnsureLoadedAsync();

            foreach (KeyValuePair<string, string> entry in entries)
            {
                List(apps)[entry.Key] = entry.Value ?? string.Empty;
            }

            await SaveAsync();
        }

        /// <summary>The list was written without them. Returns their cover files, which nothing needs any more.</summary>
        public static async Task<List<string>> DoneAsync(bool apps)
        {
            List<string> covers = List(apps).Values.Where(c => c.Length > 0).ToList();

            if (List(apps).Count > 0)
            {
                List(apps).Clear();
                await SaveAsync();
            }

            return covers;
        }

        private static async Task SaveAsync()
        {
            var root = new JsonObject();

            for (int i = 0; i < 2; i++)
            {
                var list = new JsonObject();

                foreach (KeyValuePair<string, string> entry in lists[i])
                {
                    list[entry.Key] = JsonValue.CreateStringValue(entry.Value);
                }

                root[i == 1 ? "apps" : "games"] = list;
            }

            StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(file, root.Stringify());
        }
    }
}
