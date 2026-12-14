using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Windows.Data.Json;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// Reads the games installed with RecompLauncher (https://github.com/elripalda/RecompLauncher).
    /// </summary>
    /// <remarks>
    /// Games are started with "recomplauncher.exe --play id", exactly like the launcher's own desktop and Steam
    /// shortcuts, so play time, achievements, launch options and save backups keep working. Its recomplauncher://
    /// links are not used: they open the game's page, or ask before playing (see docs/LINKS.md in its repository).
    /// </remarks>
    public static class RecompLauncherLibrary
    {
        public const string SourceName = "RecompLauncher";

        private static readonly string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // Catalog details of installed games; null for games the catalog does not list
        private static readonly Dictionary<string, JsonObject> catalogEntries = new Dictionary<string, JsonObject>();

        public static string LauncherPath => userProfile + @"\AppData\Local\RecompLauncher\recomplauncher.exe";

        private static string DataFolder => userProfile + @"\AppData\Roaming\com.recomplauncher.app";

        public static bool IsInstalled => NativeFiles.FileExists(LauncherPath);

        public static bool IsValidId(string id) => Regex.IsMatch(id ?? string.Empty, "^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$");

        public static void SetLaunch(ScannedGame game, string id)
        {
            game.Key = "recomp:" + id.ToLowerInvariant();
            game.Source = SourceName;
            game.LauncherPath = LauncherPath;
            game.LauncherArguments = "--play " + id;
            game.ExecutableIsSure = true;
        }

        /// <summary>
        /// Returns the installed games.
        /// </summary>
        /// <param name="folders">Receives their install folders, so the folder scan does not list them a second time.</param>
        public static List<ScannedGame> Read(out List<string> folders)
        {
            string catalog = DataFolder + @"\cache\pc-catalog.json";
            FileItem facts = NativeFiles.Find(catalog);
            string version = facts == null ? null : facts.Size + " " + facts.Modified.Ticks;
            int before = catalogEntries.Count;

            if (before == 0)
            {
                Recall(version);
                before = catalogEntries.Count;
            }

            List<ScannedGame> games = Read(NativeFiles.ReadText(DataFolder + @"\library.json"), () => NativeFiles.OpenRead(catalog), out folders);

            if (catalogEntries.Count != before)
            {
                Remember(version);
            }

            return games;
        }

        private static string MemoryFile => Path.Combine(Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path, "recomp-catalog.json");

        /// <summary>What the last session found in this same version of the catalog, so 14 MB is not read to name a few games.</summary>
        private static void Recall(string version)
        {
            try
            {
                if (version != null && File.Exists(MemoryFile) && JsonObject.TryParse(File.ReadAllText(MemoryFile), out JsonObject memory)
                    && GameFolderScanner.Text(memory, "version") == version && TryGetObject(memory, "apps", out JsonObject apps))
                {
                    foreach (KeyValuePair<string, IJsonValue> app in apps)
                    {
                        catalogEntries[app.Key] = app.Value.ValueType == JsonValueType.Object ? app.Value.GetObject() : null;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());   // the catalog is read instead
            }
        }

        private static void Remember(string version)
        {
            if (version == null)
            {
                return;
            }

            JsonObject apps = new JsonObject();

            foreach (KeyValuePair<string, JsonObject> entry in catalogEntries)
            {
                apps[entry.Key] = entry.Value != null ? JsonObject.Parse(entry.Value.Stringify()) : (IJsonValue)JsonValue.CreateNullValue();
            }

            try
            {
                File.WriteAllText(MemoryFile, new JsonObject { ["version"] = JsonValue.CreateStringValue(version), ["apps"] = apps }.Stringify());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());
            }
        }

        public static List<ScannedGame> Read(string libraryJson, Func<Stream> openCatalog, out List<string> folders)
        {
            folders = new List<string>();
            var games = new List<ScannedGame>();

            if (!JsonObject.TryParse(libraryJson ?? string.Empty, out JsonObject root) || !TryGetObject(root, "installed", out JsonObject installed))
            {
                return games;
            }

            List<JsonObject> entries = installed.Where(e => e.Value.ValueType == JsonValueType.Object).Select(e => e.Value.GetObject())
                .Where(e => IsValidId(GameFolderScanner.Text(e, "id"))).ToList();

            LoadCatalogEntries(entries.Select(e => GameFolderScanner.Text(e, "id")).ToList(), openCatalog);

            foreach (JsonObject entry in entries)
            {
                string id = GameFolderScanner.Text(entry, "id");
                string name = GameFolderScanner.Text(entry, "name");
                string path = GameFolderScanner.Text(entry, "path");
                catalogEntries.TryGetValue(id, out JsonObject app);

                if (path.Length > 0)
                {
                    folders.Add(path);
                }

                // A release that carries several games lists them itself, or the catalog does
                List<JsonObject> parts = TryGetObject(entry, "release_file", out JsonObject release) ? GetGames(release) : new List<JsonObject>();

                if (parts.Count < 2 && app != null)
                {
                    parts = GetGames(app);
                }

                if (parts.Count >= 2)
                {
                    foreach (JsonObject part in parts)
                    {
                        AddGame(games, id + "--" + GameFolderScanner.Text(part, "id"), First(OriginalTitle(part), GameFolderScanner.Text(part, "name"), name), name, part, app);
                    }
                }
                else
                {
                    AddGame(games, id, First(OriginalTitle(app), name, id), name, app, null);
                }
            }

            return games;
        }

        private static void AddGame(List<ScannedGame> games, string id, string title, string recompName, JsonObject app, JsonObject parent)
        {
            if (!IsValidId(id))
            {
                return;
            }

            // Two recomps of the same game need telling apart
            if (games.Any(g => g.RawName == title))
            {
                title = $"{title} ({recompName})";
            }

            var game = new ScannedGame { RawName = title, TitleIsKnown = true, CoverUrl = First(Cover(app), Cover(parent)) };
            SetLaunch(game, id);
            games.Add(game);
        }

        /// <summary>
        /// The catalog is large (over 10 MB), and unpacked it takes 300 MB. It is only read when an installed game has not been
        /// seen before, and only the games it is read for are unpacked.
        /// </summary>
        private static void LoadCatalogEntries(List<string> ids, Func<Stream> openCatalog)
        {
            List<string> missing = ids.Where(id => !catalogEntries.ContainsKey(id)).ToList();

            if (missing.Count == 0)
            {
                return;
            }

            using (Stream catalog = openCatalog())
            {
                if (catalog == null)
                {
                    return;
                }

                foreach (string id in missing)
                {
                    catalogEntries[id] = null;
                }

                using (StreamReader reader = new StreamReader(catalog))
                {
                    foreach (string text in JsonPieces.ReadObjects(reader, "apps"))
                    {
                        // Most are not it, which the text tells without unpacking
                        if (missing.Any(id => text.IndexOf("\"" + id + "\"", StringComparison.Ordinal) >= 0) && JsonObject.TryParse(text, out JsonObject app)
                            && missing.Contains(GameFolderScanner.Text(app, "id")))
                        {
                            catalogEntries[GameFolderScanner.Text(app, "id")] = app;
                        }
                    }
                }
            }
        }

        private static List<JsonObject> GetGames(JsonObject owner)
        {
            return owner.TryGetValue("games", out IJsonValue games) && games.ValueType == JsonValueType.Array
                ? games.GetArray().Where(g => g.ValueType == JsonValueType.Object).Select(g => g.GetObject()).Where(g => GameFolderScanner.Text(g, "id").Length > 0).ToList()
                : new List<JsonObject>();
        }

        // "LittleBigPlanet 3" for the recomp called "LBPPC"
        private static string OriginalTitle(JsonObject app) => app != null && TryGetObject(app, "about", out JsonObject about) ? GameFolderScanner.Text(about, "name") : string.Empty;

        private static string Cover(JsonObject app) => app != null ? First(GameFolderScanner.Text(app, "cover"), GameFolderScanner.Text(app, "grid")) : string.Empty;

        private static string First(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? string.Empty;

        private static bool TryGetObject(JsonObject owner, string key, out JsonObject value)
        {
            value = owner.TryGetValue(key, out IJsonValue found) && found.ValueType == JsonValueType.Object ? found.GetObject() : null;

            return value != null;
        }
    }
}
