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
    /// Snapshots of covers as they were before "Fix my library", so the last run can be undone.
    /// </summary>
    public static class FixUndoJournal
    {
        private const string folderName = "FixUndo";
        private const string journalName = "journal.json";
        private static readonly List<UndoEntry> pending = new List<UndoEntry>();

        public class UndoEntry
        {
            public string Name { get; set; }
            public string FolderPath { get; set; }
            public string FileName { get; set; }
            public string SnapshotName { get; set; }
        }

        /// <summary>Starts a new journal, discarding the previous run's snapshots.</summary>
        public static async Task BeginAsync()
        {
            pending.Clear();
            await ClearAsync();
            await ApplicationData.Current.LocalFolder.CreateFolderAsync(folderName, CreationCollisionOption.ReplaceExisting);
        }

        /// <summary>Copies the cover that is about to change. Returns false when there was no file to keep.</summary>
        public static async Task<bool> RecordAsync(StorageFolder coverFolder, string fileName, string name)
        {
            if (!(await coverFolder.TryGetItemAsync(fileName) is StorageFile current))
            {
                return false;
            }

            StorageFolder undoFolder = await ApplicationData.Current.LocalFolder.GetFolderAsync(folderName);
            string snapshotName = pending.Count + ".bin";
            StorageFile copy = await undoFolder.CreateFileAsync(snapshotName, CreationCollisionOption.ReplaceExisting);

            await FileIO.WriteBufferAsync(copy, await FileIO.ReadBufferAsync(current));

            pending.Add(new UndoEntry { Name = name, FolderPath = coverFolder.Path, FileName = fileName, SnapshotName = snapshotName });

            return true;
        }

        public static async Task SaveAsync()
        {
            JsonArray items = new JsonArray();

            foreach (UndoEntry entry in pending)
            {
                items.Add(new JsonObject
                {
                    ["name"] = JsonValue.CreateStringValue(entry.Name ?? string.Empty),
                    ["folder"] = JsonValue.CreateStringValue(entry.FolderPath),
                    ["file"] = JsonValue.CreateStringValue(entry.FileName),
                    ["snapshot"] = JsonValue.CreateStringValue(entry.SnapshotName)
                });
            }

            StorageFolder undoFolder = await ApplicationData.Current.LocalFolder.GetFolderAsync(folderName);
            StorageFile journal = await undoFolder.CreateFileAsync(journalName, CreationCollisionOption.ReplaceExisting);

            await FileIO.WriteTextAsync(journal, new JsonObject { ["entries"] = items }.Stringify());
        }

        /// <summary>The covers changed by the last run, or an empty list when there is nothing to undo.</summary>
        public static async Task<List<UndoEntry>> LoadAsync()
        {
            List<UndoEntry> entries = new List<UndoEntry>();

            if (!(await ApplicationData.Current.LocalFolder.TryGetItemAsync(folderName) is StorageFolder undoFolder) ||
                !(await undoFolder.TryGetItemAsync(journalName) is StorageFile journal))
            {
                return entries;
            }

            JsonObject root;
            IJsonValue items;

            if (!JsonObject.TryParse(await FileIO.ReadTextAsync(journal), out root) || !root.TryGetValue("entries", out items) || items.ValueType != JsonValueType.Array)
            {
                return entries;
            }

            foreach (IJsonValue value in items.GetArray())
            {
                if (value.ValueType != JsonValueType.Object)
                {
                    continue;
                }

                JsonObject item = value.GetObject();

                entries.Add(new UndoEntry
                {
                    Name = item.GetNamedString("name", string.Empty),
                    FolderPath = item.GetNamedString("folder", string.Empty),
                    FileName = item.GetNamedString("file", string.Empty),
                    SnapshotName = item.GetNamedString("snapshot", string.Empty)
                });
            }

            return entries;
        }

        public static async Task<IBuffer> ReadSnapshotAsync(UndoEntry entry)
        {
            StorageFolder undoFolder = await ApplicationData.Current.LocalFolder.GetFolderAsync(folderName);
            StorageFile snapshot = await undoFolder.GetFileAsync(entry.SnapshotName);

            return await FileIO.ReadBufferAsync(snapshot);
        }

        public static async Task ClearAsync()
        {
            pending.Clear();

            if (await ApplicationData.Current.LocalFolder.TryGetItemAsync(folderName) is StorageFolder undoFolder)
            {
                await undoFolder.DeleteAsync();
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
