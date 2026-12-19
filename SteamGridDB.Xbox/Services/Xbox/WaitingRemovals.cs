using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;

namespace SteamGridDB.Xbox.Services.Xbox
{
    /// <summary>
    /// Changes made while the Xbox app was open: games and apps removed or renamed, and covers moved to a file of the widget's own. The Xbox app would undo the change unless it is
    /// restarted, and nobody wants it to close in front of them. So the widget leaves them out from that moment on, and they
    /// go from the Xbox app's own list with its next restart.
    /// </summary>
    public static class WaitingRemovals
    {
        private const string fileName = "waiting-removals.json";

        // Key in the library -> its cover file. One list for games, one for apps
        private static Dictionary<string, string>[] lists;

        // Key in the library -> the cover file it is to use
        private static Dictionary<string, string>[] paths;

        // Key in the library -> the name it is to have
        private static Dictionary<string, string>[] names;

        public static async Task EnsureLoadedAsync()
        {
            if (lists != null)
            {
                return;
            }

            var loaded = new[] { Empty(), Empty() };
            var loadedPaths = new[] { Empty(), Empty() };
            var loadedNames = new[] { Empty(), Empty() };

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

                        foreach (KeyValuePair<string, IJsonValue> entry in root.GetNamedObject(i == 1 ? "appCovers" : "gameCovers", new JsonObject()))
                        {
                            loadedPaths[i][entry.Key] = entry.Value.GetString();
                        }

                        foreach (KeyValuePair<string, IJsonValue> entry in root.GetNamedObject(i == 1 ? "appNames" : "gameNames", new JsonObject()))
                        {
                            loadedNames[i][entry.Key] = entry.Value.GetString();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not read the waiting removals: {ex.Message}");
            }

            paths = paths ?? loadedPaths;
            names = names ?? loadedNames;
            lists = lists ?? loaded;
        }

        private static Dictionary<string, string> Empty() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, string> List(bool apps) => lists == null ? Empty() : lists[apps ? 1 : 0];

        private static Dictionary<string, string> Paths(bool apps) => paths == null ? Empty() : paths[apps ? 1 : 0];

        private static Dictionary<string, string> Names(bool apps) => names == null ? Empty() : names[apps ? 1 : 0];

        /// <summary>Whether there is something the Xbox app has not had yet.</summary>
        public static bool Any => CountOf(false) + CountOf(true) > 0;

        public static int CountOf(bool apps) => List(apps).Count + Paths(apps).Count + Names(apps).Count;

        /// <summary>The cover file an entry is to use, or null.</summary>
        public static string PathFor(string key, bool apps) => Paths(apps).TryGetValue(key, out string path) ? path : null;

        public static async Task SetPathAsync(string key, string path, bool apps)
        {
            await EnsureLoadedAsync();
            Paths(apps)[key] = path;
            await SaveAsync();
        }

        /// <summary>The name an entry is to have, or null.</summary>
        public static string NameFor(string key, bool apps) => Names(apps).TryGetValue(key, out string name) ? name : null;

        public static async Task SetNameAsync(string key, string name, bool apps)
        {
            await EnsureLoadedAsync();
            Names(apps)[key] = name;
            await SaveAsync();
        }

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

            if (CountOf(apps) > 0)
            {
                List(apps).Clear();
                Paths(apps).Clear();
                Names(apps).Clear();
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

                var covers = new JsonObject();

                foreach (KeyValuePair<string, string> entry in paths[i])
                {
                    covers[entry.Key] = JsonValue.CreateStringValue(entry.Value);
                }

                root[i == 1 ? "appCovers" : "gameCovers"] = covers;

                var titles = new JsonObject();

                foreach (KeyValuePair<string, string> entry in names[i])
                {
                    titles[entry.Key] = JsonValue.CreateStringValue(entry.Value);
                }

                root[i == 1 ? "appNames" : "gameNames"] = titles;
            }

            StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(file, root.Stringify());
        }
    }
}
