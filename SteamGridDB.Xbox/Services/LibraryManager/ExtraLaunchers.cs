using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

using Windows.Data.Json;

using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// Games of launchers the Xbox app does not know: Epic, GOG, Amazon Games, Heroic, Irori, and Battle.net games it misses. Experimental, and only
    /// with the switch in Settings. They are added to the Xbox app as games of one's own that start through their
    /// launcher, as with RecompLauncher. Only reads what the launchers keep about their installed games.
    /// </summary>
    public static class ExtraLaunchers
    {
        private const string epicLink = "com.epicgames.launcher://apps/", amazonLink = "amazon-games://play/", heroicLink = "heroic://launch/",
            iroriLink = "irori://launch/";

        private static string Heroic(string user) => user + @"\AppData\Roaming\heroic\";

        /// <summary>Irori's config folder: %APPDATA%\irori, or IRORI_HOME\config in portable mode.</summary>
        private static string Irori(string user)
        {
            string home = Environment.GetEnvironmentVariable("IRORI_HOME");

            return string.IsNullOrWhiteSpace(home) ? user + @"\AppData\Roaming\irori" : Path.Combine(home.Trim(), "config");
        }

        /// <param name="user">The user's folder.</param>
        /// <param name="work">A folder to put a copy of Amazon's database in.</param>
        public static List<ScannedGame> Read(string user, string work)
        {
            var games = new List<ScannedGame>();

            foreach (Func<IEnumerable<ScannedGame>> read in new Func<IEnumerable<ScannedGame>>[]
                { LauncherLibraries.ReadEpic, ReadGog, ReadBattleNet, () => ReadAmazon(user, work),
                  () => ReadHeroicEpic(user), () => ReadHeroicGog(user), () => ReadHeroicAmazon(user),
                  () => ReadIroriEpic(user), () => ReadIroriGog(user), () => ReadIroriAmazon(user), () => ReadIroriItch(user) })
            {
                try
                {
                    // Heroic can take over a game another launcher installed: once is enough
                    foreach (ScannedGame game in read().ToList())
                    {
                        if (!games.Any(k => string.Equals(k.InstallFolder, game.InstallFolder, StringComparison.OrdinalIgnoreCase)))
                        {
                            games.Add(game);
                        }
                    }
                }
                catch (Exception ex)
                {
                    // One launcher that cannot be read never hides the others
                    System.Diagnostics.Debug.WriteLine($"Could not read a launcher: {ex.Message}");
                }
            }

            return games;
        }

        // ------------------------------------------------------------------ what is in the Xbox app already

        /// <summary>The link an entry opens, without quotes; null when it starts a program.</summary>
        private static string LinkOf(string arguments)
        {
            string link = (arguments ?? string.Empty).Replace("\"", string.Empty).Trim();

            return link.Contains("://") ? link : null;
        }

        /// <summary>Whether this entry starts this game.</summary>
        public static bool Starts(CustomGameEntry entry, ScannedGame game)
        {
            string link = LinkOf(entry.ExecutableCommandArgs);

            return link != null
                ? string.Equals(link, LinkOf(game.LauncherArguments), StringComparison.OrdinalIgnoreCase)
                : LaunchTarget.GetFile(entry) is string file && game.InstallFolder != null && LauncherLibraries.IsInside(file, game.InstallFolder);
        }

        /// <summary>
        /// The launcher an entry was made for, when that does not have the game any more. Null when it has, when it has no
        /// games at all (more likely its list could not be read), and for other entries.
        /// </summary>
        public static string LauncherWithout(CustomGameEntry entry, List<ScannedGame> games)
        {
            string link = LinkOf(entry.ExecutableCommandArgs);

            if (link == null)
            {
                return null;
            }

            string start = link.StartsWith(epicLink, StringComparison.OrdinalIgnoreCase) ? epicLink
                : link.StartsWith(amazonLink, StringComparison.OrdinalIgnoreCase) ? amazonLink
                : link.StartsWith(iroriLink, StringComparison.OrdinalIgnoreCase) ? iroriLink
                : Regex.Match(link, "^" + heroicLink + "(legendary|gog|nile)/", RegexOptions.IgnoreCase).Value;

            if (start.Length == 0)
            {
                return null;
            }

            List<string> links = games.Select(g => LinkOf(g.LauncherArguments)).Where(l => l != null && l.StartsWith(start, StringComparison.OrdinalIgnoreCase)).ToList();

            return links.Count == 0 || links.Contains(link, StringComparer.OrdinalIgnoreCase) ? null
                : start == epicLink ? "Epic Games" : start == amazonLink ? "Amazon Games" : start == iroriLink ? "Irori" : "Heroic";
        }

        // ------------------------------------------------------------------ GOG

        private static IEnumerable<ScannedGame> ReadGog()
        {
            const string key = @"SOFTWARE\WOW6432Node\GOG.com\Games";

            // Expansions depend on their game
            return NativeRegistry.GetSubKeys(key).Where(id => NativeRegistry.GetText(key + "\\" + id, "dependsOn").Length == 0)
                .Select(id => GogGame(id, NativeRegistry.GetText(key + "\\" + id, "path"))).Where(g => g != null);
        }

        /// <summary>
        /// GOG's games need no launcher, so they start with their own program: that works with GOG Galaxy, with the offline
        /// installers and without either.
        /// </summary>
        public static ScannedGame GogGame(string id, string path)
        {
            string folder = Folder(path);
            ScannedGame game = NativeFiles.FolderExists(folder) ? GameFolderScanner.ScanGame(folder) : null;

            // Only with GOG's own file and when it is clear which program is the game
            if (game == null || !game.ExecutableIsSure || !game.StoreIds.Contains("gog:" + id))
            {
                return null;
            }

            game.Key = "gog:" + id;
            game.Source = "GOG";
            game.InstallFolder = folder;

            return game;
        }

        // ------------------------------------------------------------------ Battle.net

        /// <summary>
        /// Battle.net games the Xbox app can't see: Battle.net leaves them out of the list it keeps for it (aggregate.json).
        /// Those in the list are left alone, since the Xbox app shows them itself.
        /// </summary>
        private static IEnumerable<ScannedGame> ReadBattleNet()
        {
            byte[] data;

            using (Stream stream = NativeFiles.OpenRead(LauncherLibraries.BattleNetProductDb))
            {
                // Some megabytes at most; anything bigger is not this file
                if (stream == null || stream.Length > 16 * 1024 * 1024)
                {
                    return Enumerable.Empty<ScannedGame>();
                }

                data = new byte[stream.Length];
                int read = 0;

                while (read < data.Length)
                {
                    int got = stream.Read(data, read, data.Length - read);

                    if (got == 0)
                    {
                        break;
                    }

                    read += got;
                }
            }

            return BattleNetMissing(LauncherLibraries.ParseBattleNetProductDb(data), LauncherLibraries.ReadBattleNetList().Select(g => g.Uid));
        }

        /// <param name="listed">Product ids in Battle.net's list for the Xbox app.</param>
        public static IEnumerable<ScannedGame> BattleNetMissing(List<(string Uid, string Code, string Folder)> installs, IEnumerable<string> listed)
        {
            var known = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase) { "agent", "battle.net", "bna" };

            return installs.Where(i => !known.Contains(i.Uid)).Select(i => LauncherLibraries.BattleNetGame(i.Uid, i.Code, i.Folder)).Where(g => g != null);
        }

        // ------------------------------------------------------------------ Amazon Games

        private static IEnumerable<ScannedGame> ReadAmazon(string user, string work)
        {
            string database = user + @"\AppData\Local\Amazon Games\Data\Games\Sql\GameInstallInfo.sqlite";
            string copy = Path.Combine(work, "amazon-games.sqlite");
            var games = new List<ScannedGame>();

            // Windows' SQLite opens files in the widget's own folders only. What was written last is in the second file
            if (!Copy(database, copy))
            {
                return games;
            }

            if (!Copy(database + "-wal", copy + "-wal"))
            {
                File.Delete(copy + "-wal");
            }

            foreach (string[] row in Query(copy, "SELECT Id, ProductTitle, InstallDirectory FROM DbSet WHERE Installed = 1", 3))
            {
                string folder = Folder(row[2]);

                if (IsId(row[0]) && !string.IsNullOrWhiteSpace(row[1]) && NativeFiles.FolderExists(folder))
                {
                    games.Add(LinkGame("amazon:" + row[0], row[1], "Amazon Games", folder, amazonLink + row[0]));
                }
            }

            return games;
        }

        private static bool Copy(string from, string to)
        {
            using (Stream source = NativeFiles.OpenRead(from))
            {
                if (source == null)
                {
                    return false;
                }

                using (FileStream target = File.Create(to))
                {
                    source.CopyTo(target);
                }

                return true;
            }
        }

        [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)]
        private static extern int sqlite3_open16(string file, out IntPtr database);

        [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)]
        private static extern int sqlite3_prepare16_v2(IntPtr database, string sql, int bytes, out IntPtr statement, IntPtr tail);

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_step(IntPtr statement);

        [DllImport("winsqlite3.dll")]
        private static extern IntPtr sqlite3_column_text16(IntPtr statement, int column);

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_finalize(IntPtr statement);

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_close(IntPtr database);

        private static List<string[]> Query(string file, string sql, int columns)
        {
            const int row = 100;
            var rows = new List<string[]>();
            int opened = sqlite3_open16(file, out IntPtr database);

            try
            {
                if (opened == 0 && sqlite3_prepare16_v2(database, sql, -1, out IntPtr statement, IntPtr.Zero) == 0)
                {
                    while (sqlite3_step(statement) == row)
                    {
                        var values = new string[columns];

                        for (int column = 0; column < columns; column++)
                        {
                            IntPtr text = sqlite3_column_text16(statement, column);
                            values[column] = text == IntPtr.Zero ? null : Marshal.PtrToStringUni(text);
                        }

                        rows.Add(values);
                    }

                    sqlite3_finalize(statement);
                }
            }
            finally
            {
                sqlite3_close(database);
            }

            return rows;
        }

        // ------------------------------------------------------------------ Heroic

        private static IEnumerable<ScannedGame> ReadHeroicEpic(string user)
        {
            string config = Heroic(user) + @"legendaryConfig\legendary\";

            if (!JsonObject.TryParse(NativeFiles.ReadText(config + "installed.json") ?? string.Empty, out JsonObject root))
            {
                yield break;
            }

            foreach (JsonObject game in Objects(root.Values).Where(g => !IsTrue(g, "is_dlc")))
            {
                string app = GameFolderScanner.Text(game, "app_name");

                if (HeroicGame("legendary", app, GameFolderScanner.Text(game, "title"), GameFolderScanner.Text(game, "install_path"), EpicId(config, app)) is ScannedGame found)
                {
                    yield return found;
                }
            }
        }

        /// <summary>The id Epic's own launcher has for the game, so covers are found the same way.</summary>
        private static string EpicId(string config, string app)
        {
            if (!IsId(app) || !JsonObject.TryParse(NativeFiles.ReadText(config + @"metadata\" + app + ".json") ?? string.Empty, out JsonObject root) ||
                !root.TryGetValue("metadata", out IJsonValue value) || value.ValueType != JsonValueType.Object)
            {
                return null;
            }

            string space = GameFolderScanner.Text(value.GetObject(), "namespace"), item = GameFolderScanner.Text(value.GetObject(), "id");

            return string.IsNullOrEmpty(space) || string.IsNullOrEmpty(item) ? null : $"epic:{space}:{item}";
        }

        private static IEnumerable<ScannedGame> ReadHeroicGog(string user)
        {
            if (!JsonObject.TryParse(NativeFiles.ReadText(Heroic(user) + @"gog_store\installed.json") ?? string.Empty, out JsonObject root) ||
                !root.TryGetValue("installed", out IJsonValue list) || list.ValueType != JsonValueType.Array)
            {
                yield break;
            }

            foreach (JsonObject game in Objects(list.GetArray()).Where(g => !IsTrue(g, "is_dlc")))
            {
                string id = GameFolderScanner.Text(game, "appName"), folder = Folder(GameFolderScanner.Text(game, "install_path"));
                string title = GogTitle(id, folder);

                if (HeroicGame("gog", id, string.IsNullOrEmpty(title) ? Path.GetFileName(folder) : title, folder, "gog:" + id) is ScannedGame found)
                {
                    yield return found;
                }
            }
        }

        private static IEnumerable<ScannedGame> ReadHeroicAmazon(string user)
        {
            string config = Heroic(user) + @"nile_config\nile\";

            if (!JsonArray.TryParse(NativeFiles.ReadText(config + "installed.json") ?? string.Empty, out JsonArray installed))
            {
                yield break;
            }

            var titles = new Dictionary<string, string>();

            if (JsonArray.TryParse(NativeFiles.ReadText(config + "library.json") ?? string.Empty, out JsonArray library))
            {
                foreach (JsonObject game in Objects(library))
                {
                    if (game.TryGetValue("product", out IJsonValue product) && product.ValueType == JsonValueType.Object)
                    {
                        titles[GameFolderScanner.Text(product.GetObject(), "id") ?? string.Empty] = GameFolderScanner.Text(product.GetObject(), "title");
                    }
                }
            }

            foreach (JsonObject game in Objects(installed))
            {
                string id = GameFolderScanner.Text(game, "id") ?? string.Empty, folder = Folder(GameFolderScanner.Text(game, "path"));

                if (HeroicGame("nile", id, titles.TryGetValue(id, out string title) && !string.IsNullOrEmpty(title) ? title : Path.GetFileName(folder), folder, "amazon:" + id) is ScannedGame found)
                {
                    yield return found;
                }
            }
        }

        /// <param name="runner">Heroic's name for the store.</param>
        private static ScannedGame HeroicGame(string runner, string app, string title, string path, string storeId)
        {
            string folder = Folder(path);

            if (!IsId(app) || string.IsNullOrWhiteSpace(title) || !NativeFiles.FolderExists(folder))
            {
                return null;
            }

            ScannedGame game = LinkGame($"heroic:{runner}:{app}", title, "Heroic", folder, $"{heroicLink}{runner}/{app}");
            game.StoreIds = storeId == null ? new List<string>() : new List<string> { storeId };

            return game;
        }

        // ------------------------------------------------------------------ Irori

        /// <summary>
        /// Irori's config folders for a store: the main account and each extra account. Its install records use Heroic's
        /// shapes, so the same fields are read.
        /// </summary>
        private static IEnumerable<string> IroriFolders(string store)
        {
            yield return store;

            foreach (FileItem account in (NativeFiles.List(store + @"\accounts") ?? new List<FileItem>()).Where(i => i.IsFolder))
            {
                yield return account.Path;
            }
        }

        private static IEnumerable<ScannedGame> ReadIroriEpic(string user)
        {
            foreach (string config in IroriFolders(Irori(user) + @"\stores\legendary"))
            {
                JsonObject installs = ReadJson(config + @"\installs.json") ?? ReadJson(config + @"\installed.json");

                if (installs == null)
                {
                    continue;
                }

                var library = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);

                foreach (JsonObject record in ReadJsonArray(config + @"\library.json"))
                {
                    string app = GameFolderScanner.Text(record, "app_name");

                    if (app.Length > 0)
                    {
                        library[app] = record;
                    }
                }

                foreach (KeyValuePair<string, IJsonValue> pair in installs)
                {
                    if (pair.Value.ValueType != JsonValueType.Object)
                    {
                        continue;
                    }

                    JsonObject install = pair.Value.GetObject();

                    if (IsTrue(install, "is_dlc"))
                    {
                        continue;
                    }

                    string app = TextOf(install, "app_name");
                    app = app.Length > 0 ? app : pair.Key;
                    string folder = Folder(TextOf(install, "install_path"));
                    library.TryGetValue(app, out JsonObject record);
                    JsonObject metadata = ChildObject(record, "metadata");
                    string title = TextOf(install, "title");

                    if (title.Length == 0) title = TextOf(metadata, "title");
                    if (title.Length == 0) title = TextOf(record, "app_title");
                    if (title.Length == 0) title = Path.GetFileName(folder);

                    string space = TextOf(metadata, "namespace"), item = TextOf(metadata, "id");
                    string storeId = space.Length > 0 && item.Length > 0 ? $"epic:{space}:{item}" : null;

                    if (IroriGame("legendary", app, title, folder, storeId) is ScannedGame found)
                    {
                        yield return found;
                    }
                }
            }
        }

        private static IEnumerable<ScannedGame> ReadIroriGog(string user)
        {
            foreach (string config in IroriFolders(Irori(user) + @"\stores\gog"))
            {
                JsonObject root = ReadJson(config + @"\installed.json");

                if (root == null || !root.TryGetValue("installed", out IJsonValue list) || list.ValueType != JsonValueType.Array)
                {
                    continue;
                }

                foreach (JsonObject game in Objects(list.GetArray()).Where(g => !IsTrue(g, "is_dlc")))
                {
                    string id = TextOf(game, "appName");
                    id = id.Length > 0 ? id : TextOf(game, "app_name");
                    string folder = Folder(TextOf(game, "install_path"));
                    string title = GogTitle(id, folder);

                    if (title.Length == 0) title = Path.GetFileName(folder);

                    if (IroriGame("gog", id, title, folder, "gog:" + id) is ScannedGame found)
                    {
                        yield return found;
                    }
                }
            }
        }

        private static IEnumerable<ScannedGame> ReadIroriAmazon(string user)
        {
            foreach (string config in IroriFolders(Irori(user) + @"\stores\nile"))
            {
                JsonObject installed = ReadJson(config + @"\installed.json");

                if (installed == null)
                {
                    continue;
                }

                var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (JsonObject entitlement in ReadJsonArray(config + @"\entitlements.json"))
                {
                    JsonObject product = ChildObject(entitlement, "product");
                    string id = TextOf(product, "id");
                    id = id.Length > 0 ? id : TextOf(entitlement, "id");
                    string title = TextOf(product, "title");

                    if (id.Length > 0 && title.Length > 0)
                    {
                        titles[id] = title;
                    }
                }

                foreach (KeyValuePair<string, IJsonValue> pair in installed)
                {
                    if (pair.Value.ValueType != JsonValueType.Object)
                    {
                        continue;
                    }

                    string folder = Folder(TextOf(pair.Value.GetObject(), "path"));
                    string title = titles.TryGetValue(pair.Key, out string known) ? known : Path.GetFileName(folder);

                    if (IroriGame("nile", pair.Key, title, folder, "amazon:" + pair.Key) is ScannedGame found)
                    {
                        yield return found;
                    }
                }
            }
        }

        private static IEnumerable<ScannedGame> ReadIroriItch(string user)
        {
            foreach (string config in IroriFolders(Irori(user) + @"\stores\itch"))
            {
                JsonObject installed = ReadJson(config + @"\installed.json");

                if (installed == null)
                {
                    continue;
                }

                foreach (KeyValuePair<string, IJsonValue> pair in installed)
                {
                    if (pair.Value.ValueType != JsonValueType.Object)
                    {
                        continue;
                    }

                    JsonObject record = pair.Value.GetObject();
                    string folder = Folder(TextOf(record, "install_path"));
                    string title = TextOf(record, "title");

                    if (title.Length == 0) title = Path.GetFileName(folder);

                    if (IroriGame("itch", pair.Key, title, folder, "itch:" + pair.Key) is ScannedGame found)
                    {
                        yield return found;
                    }
                }
            }
        }

        /// <summary>Irori's games start through its own link, so it sets up the store login and the game's prefix.</summary>
        private static ScannedGame IroriGame(string runner, string app, string title, string path, string storeId)
        {
            string folder = Folder(path);

            if (!IsId(app) || string.IsNullOrWhiteSpace(title) || !NativeFiles.FolderExists(folder))
            {
                return null;
            }

            ScannedGame game = LinkGame($"irori:{runner}:{app}", title, "Irori", folder, $"{iroriLink}{runner}/{app}");
            game.StoreIds = storeId == null ? new List<string>() : new List<string> { storeId };

            return game;
        }

        // ------------------------------------------------------------------ shared

        private static string Folder(string path) => (path ?? string.Empty).Replace('/', '\\').TrimEnd('\\');

        private static JsonObject ReadJson(string path) =>
            JsonObject.TryParse(NativeFiles.ReadText(path) ?? string.Empty, out JsonObject root) ? root : null;

        private static List<JsonObject> ReadJsonArray(string path) =>
            JsonArray.TryParse(NativeFiles.ReadText(path) ?? string.Empty, out JsonArray array) ? Objects(array).ToList() : new List<JsonObject>();

        private static JsonObject ChildObject(JsonObject obj, string key) =>
            obj != null && obj.TryGetValue(key, out IJsonValue value) && value.ValueType == JsonValueType.Object ? value.GetObject() : null;

        private static string TextOf(JsonObject obj, string key) => obj == null ? string.Empty : GameFolderScanner.Text(obj, key);

        /// <summary>GOG's own file in the game's folder has the name.</summary>
        private static string GogTitle(string id, string folder) =>
            IsId(id) && JsonObject.TryParse(NativeFiles.ReadText($@"{folder}\goggame-{id}.info") ?? string.Empty, out JsonObject info)
                ? GameFolderScanner.Text(info, "name") : string.Empty;

        /// <summary>It becomes part of a link and of a file name.</summary>
        private static bool IsId(string id) => Regex.IsMatch(id ?? string.Empty, @"\A[A-Za-z0-9][A-Za-z0-9_.\-]{0,199}\z");

        private static bool IsTrue(JsonObject entry, string name) => entry.TryGetValue(name, out IJsonValue value) && value.ValueType == JsonValueType.Boolean && value.GetBoolean();

        private static IEnumerable<JsonObject> Objects(IEnumerable<IJsonValue> values) => values.Where(v => v.ValueType == JsonValueType.Object).Select(v => v.GetObject());

        private static ScannedGame LinkGame(string key, string title, string source, string folder, string link) => new ScannedGame
        {
            Key = key,
            StoreIds = new List<string> { key },
            RawName = title.Replace("™", string.Empty).Replace("®", string.Empty).Trim(),
            TitleIsKnown = true,
            Source = source,
            InstallFolder = folder,
            LauncherPath = LaunchTarget.LinkOpener,
            LauncherArguments = $"\"{link}\"",
            ExecutableIsSure = true
        };
    }
}
