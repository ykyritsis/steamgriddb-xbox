using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Streams;

namespace SteamGridDB.Xbox.Services.Artwork
{
    /// <summary>
    /// The widget's own copy of every cover the player chose. The copies next to the covers are in the Xbox app's
    /// folders, which it sometimes rebuilds from nothing; these are in the widget's storage and survive that.
    /// </summary>
    public static class CoverVault
    {
        private const string folderName = "Covers";
        private const string indexName = "covers.json";
        private static readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        private static Dictionary<string, Entry> entries;

        public sealed class Entry
        {
            /// <summary>File name of the cover in the Xbox app's folder when it was saved.</summary>
            public string CoverFile;

            public ulong Size;
        }

        public static async Task EnsureLoadedAsync()
        {
            if (entries != null)
            {
                return;
            }

            Dictionary<string, Entry> loaded = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, IJsonValue> pair in await LocalJson.ReadObjectAsync(indexName))
            {
                if (pair.Value.ValueType == JsonValueType.Object)
                {
                    JsonObject item = pair.Value.GetObject();

                    loaded[pair.Key] = new Entry { CoverFile = item.GetNamedString("file", string.Empty), Size = (ulong)item.GetNamedNumber("size", 0) };
                }
            }

            entries = entries ?? loaded;
        }

        public static Entry Find(string key)
        {
            Entry entry;

            return entries != null && entries.TryGetValue(key, out entry) ? entry : null;
        }

        public static async Task SaveAsync(string key, string coverFile, IBuffer image)
        {
            await EnsureLoadedAsync();
            await gate.WaitAsync();

            try
            {
                StorageFolder folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(folderName, CreationCollisionOption.OpenIfExists);

                // Written next to the old copy and swapped in, so an interruption never leaves half a cover
                StorageFile temp = await folder.CreateFileAsync(FileFor(key) + ".tmp", CreationCollisionOption.ReplaceExisting);

                await FileIO.WriteBufferAsync(temp, image);
                await temp.MoveAsync(folder, FileFor(key), NameCollisionOption.ReplaceExisting);

                entries[key] = new Entry { CoverFile = coverFile, Size = image.Length };

                await SaveIndexAsync();
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>The saved cover, or null when it is missing or incomplete.</summary>
        public static async Task<IBuffer> ReadAsync(string key)
        {
            Entry entry = Find(key);

            if (entry == null ||
                !(await ApplicationData.Current.LocalFolder.TryGetItemAsync(folderName) is StorageFolder folder) ||
                !(await folder.TryGetItemAsync(FileFor(key)) is StorageFile file))
            {
                return null;
            }

            IBuffer image = await FileIO.ReadBufferAsync(file);

            return image.Length == entry.Size ? image : null;
        }

        public static async Task RemoveAsync(string key)
        {
            await EnsureLoadedAsync();
            await gate.WaitAsync();

            try
            {
                if (!entries.Remove(key))
                {
                    return;
                }

                await SaveIndexAsync();

                if (await ApplicationData.Current.LocalFolder.TryGetItemAsync(folderName) is StorageFolder folder &&
                    await folder.TryGetItemAsync(FileFor(key)) is StorageFile file)
                {
                    await file.DeleteAsync();
                }
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>Forgets every chosen cover.</summary>
        public static async Task ClearAsync()
        {
            await EnsureLoadedAsync();

            foreach (string key in entries.Keys.ToList())
            {
                await RemoveAsync(key);
            }
        }

        private static async Task SaveIndexAsync()
        {
            JsonObject root = new JsonObject();

            foreach (KeyValuePair<string, Entry> pair in entries)
            {
                root[pair.Key] = new JsonObject
                {
                    ["file"] = JsonValue.CreateStringValue(pair.Value.CoverFile ?? string.Empty),
                    ["size"] = JsonValue.CreateNumberValue(pair.Value.Size)
                };
            }

            await LocalJson.WriteAsync(indexName, root.Stringify());
        }

        private static string FileFor(string key)
        {
            return new string(key.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()) + ".img";
        }
    }
}
