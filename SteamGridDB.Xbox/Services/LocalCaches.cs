using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Streams;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services.Stores;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>
    /// Small JSON files kept in the widget's local storage. Writes are serialised so that the last snapshot wins.
    /// </summary>
    internal static class LocalJson
    {
        public static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        public static async Task<JsonObject> ReadObjectAsync(string fileName)
        {
            if (await ApplicationData.Current.LocalFolder.TryGetItemAsync(fileName) is StorageFile file)
            {
                JsonObject root;

                if (JsonObject.TryParse(await FileIO.ReadTextAsync(file), out root))
                {
                    return root;
                }
            }

            return new JsonObject();
        }

        public static async Task WriteAsync(string fileName, string json)
        {
            StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);

            await FileIO.WriteTextAsync(file, json);
        }

        public static async Task DeleteAsync(string fileName)
        {
            if (await ApplicationData.Current.LocalFolder.TryGetItemAsync(fileName) is StorageFile file)
            {
                await file.DeleteAsync();
            }
        }
    }

    /// <summary>
    /// Remembers which store or site each custom cover came from, so the game list can say where it came from.
    /// </summary>
    public static class CoverSourceStore
    {
        private const string fileName = "cover-sources.json";
        private static Dictionary<string, string> sources;

        public static async Task EnsureLoadedAsync()
        {
            if (sources != null)
            {
                return;
            }

            Dictionary<string, string> loaded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, IJsonValue> pair in await LocalJson.ReadObjectAsync(fileName))
            {
                if (pair.Value.ValueType == JsonValueType.String)
                {
                    loaded[pair.Key] = pair.Value.GetString();
                }
            }

            sources = sources ?? loaded;
        }

        public static string KeyFor(GamePlatform platform, string xboxPlatformId) => $"{platform}:{xboxPlatformId}";

        public static string Get(string key)
        {
            string source;

            return sources != null && sources.TryGetValue(key, out source) ? source : null;
        }

        public static async Task SetAsync(string key, string source)
        {
            await EnsureLoadedAsync();

            await LocalJson.Gate.WaitAsync();

            try
            {
                sources[key] = source;

                JsonObject root = new JsonObject();

                foreach (KeyValuePair<string, string> pair in sources)
                {
                    root[pair.Key] = JsonValue.CreateStringValue(pair.Value);
                }

                await LocalJson.WriteAsync(fileName, root.Stringify());
            }
            finally
            {
                LocalJson.Gate.Release();
            }
        }
    }

    /// <summary>
    /// Keeps the EA game names read from installer data for a day, so starting the widget does not walk every EA folder.
    /// </summary>
    public static class EaNameCache
    {
        private const string fileName = "ea-names.json";
        private static readonly TimeSpan lifetime = TimeSpan.FromDays(1);

        public static async Task<Dictionary<string, string>> TryLoadAsync()
        {
            if (!(await ApplicationData.Current.LocalFolder.TryGetItemAsync(fileName) is StorageFile file))
            {
                return null;
            }

            if (DateTimeOffset.UtcNow - (await file.GetBasicPropertiesAsync()).DateModified > lifetime)
            {
                return null;
            }

            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, IJsonValue> pair in await LocalJson.ReadObjectAsync(fileName))
            {
                if (pair.Value.ValueType == JsonValueType.String)
                {
                    names[pair.Key] = pair.Value.GetString();
                }
            }

            return names;
        }

        public static async Task SaveAsync(Dictionary<string, string> names)
        {
            JsonObject root = new JsonObject();

            foreach (KeyValuePair<string, string> pair in names)
            {
                root[pair.Key] = JsonValue.CreateStringValue(pair.Value);
            }

            await LocalJson.Gate.WaitAsync();

            try
            {
                await LocalJson.WriteAsync(fileName, root.Stringify());
            }
            finally
            {
                LocalJson.Gate.Release();
            }
        }

        public static async Task ClearAsync()
        {
            await LocalJson.Gate.WaitAsync();

            try
            {
                await LocalJson.DeleteAsync(fileName);
            }
            finally
            {
                LocalJson.Gate.Release();
            }
        }
    }

    /// <summary>
    /// Store search results kept for a day, so reopening the widget does not search every store again.
    /// </summary>
    public static class StoreSearchDiskCache
    {
        private const string fileName = "store-search-cache.json";
        private const int maxEntries = 200;
        private static readonly TimeSpan lifetime = TimeSpan.FromDays(1);

        public static async Task<List<StoreArtwork>> TryGetAsync(string key)
        {
            IJsonValue entry;

            if (!(await LocalJson.ReadObjectAsync(fileName)).TryGetValue(key, out entry) || entry.ValueType != JsonValueType.Object)
            {
                return null;
            }

            JsonObject item = entry.GetObject();
            DateTimeOffset saved;

            if (!DateTimeOffset.TryParse(item.GetNamedString("saved", string.Empty), out saved) || DateTimeOffset.UtcNow - saved > lifetime)
            {
                return null;
            }

            List<StoreArtwork> results = new List<StoreArtwork>();

            foreach (IJsonValue value in item.GetNamedArray("items"))
            {
                if (value.ValueType != JsonValueType.Object)
                {
                    continue;
                }

                JsonObject result = value.GetObject();

                results.Add(new StoreArtwork
                {
                    Source = result.GetNamedString("source", string.Empty),
                    Title = result.GetNamedString("title", string.Empty),
                    Url = result.GetNamedString("url", string.Empty),
                    ThumbUrl = result.GetNamedString("thumb", string.Empty),
                    MatchScore = result.GetNamedNumber("score", 0)
                });
            }

            return results;
        }

        public static async Task SaveAsync(string key, List<StoreArtwork> results)
        {
            await LocalJson.Gate.WaitAsync();

            try
            {
                JsonObject root = await LocalJson.ReadObjectAsync(fileName);

                JsonArray items = new JsonArray();

                foreach (StoreArtwork result in results)
                {
                    items.Add(new JsonObject
                    {
                        ["source"] = JsonValue.CreateStringValue(result.Source ?? string.Empty),
                        ["title"] = JsonValue.CreateStringValue(result.Title ?? string.Empty),
                        ["url"] = JsonValue.CreateStringValue(result.Url ?? string.Empty),
                        ["thumb"] = JsonValue.CreateStringValue(result.ThumbUrl ?? string.Empty),
                        ["score"] = JsonValue.CreateNumberValue(result.MatchScore)
                    });
                }

                root[key] = new JsonObject
                {
                    ["saved"] = JsonValue.CreateStringValue(DateTimeOffset.UtcNow.ToString("O")),
                    ["items"] = items
                };

                // Keep the file small: drop the oldest searches beyond the limit
                if (root.Count > maxEntries)
                {
                    foreach (string oldKey in root.Keys.OrderBy(k => root.GetNamedObject(k).GetNamedString("saved", string.Empty)).Take(root.Count - maxEntries).ToList())
                    {
                        root.Remove(oldKey);
                    }
                }

                await LocalJson.WriteAsync(fileName, root.Stringify());
            }
            finally
            {
                LocalJson.Gate.Release();
            }
        }
    }
}
