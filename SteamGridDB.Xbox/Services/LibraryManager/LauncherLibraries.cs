using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

using Windows.Data.Json;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// A game folder with an EA installer file in it.
    /// </summary>
    public class EaInstall
    {
        public string Folder { get; set; }
        public string Title { get; set; }
        public List<string> ContentIds { get; set; }

        /// <summary>Program to start, below the game folder; null when the file does not name one that exists.</summary>
        public string Program { get; set; }
    }

    /// <summary>
    /// Finds games installed by Ubisoft Connect, Battle.net, the EA app and the Epic Games Launcher from the records
    /// those launchers keep. (Steam has SteamLibraryScanner, GOG games are recognised by the folder scan.)
    /// </summary>
    public static class LauncherLibraries
    {
        private const string software = @"SOFTWARE\WOW6432Node\";
        private const string epicManifestFolder = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";

        private const string battleNetList = @"C:\ProgramData\Battle.net\Agent\aggregate.json";

        private static readonly string[] uninstallKeys =
        {
            software + @"Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"
        };

        private static readonly string[] eaKeys = { software + "EA Games", @"SOFTWARE\EA Games", software + "Origin Games" };

        private static readonly string[] eaLibraryFolders =
        {
            @"Program Files\EA Games",
            @"Program Files (x86)\EA Games",
            @"Program Files\Origin Games",
            @"Program Files (x86)\Origin Games",
            @"EA Games",
            @"Origin Games",
            @"Games\EA Games",
            @"Games\Origin Games"
        };

        /// <summary>
        /// Battle.net install IDs (the "uid" Battle.net and the Xbox app use, e.g. bnet:viper) and the games they stand for.
        /// </summary>
        public static readonly Dictionary<string, string> BattleNetNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "viper", "Call of Duty: Black Ops 4" },
            { "odin", "Call of Duty: Modern Warfare" },
            { "zeus", "Call of Duty: Black Ops Cold War" },
            { "fore", "Call of Duty: Vanguard" },
            { "lazarus", "Call of Duty: Modern Warfare 2 Campaign Remastered" },
            { "auks", "Call of Duty" },
            { "prometheus", "Overwatch 2" },
            { "fenris", "Diablo IV" },
            { "osi", "Diablo II: Resurrected" },
            { "diablo3", "Diablo III" },
            { "anbs", "Diablo Immortal" },
            { "wow", "World of Warcraft" },
            { "wow_forever", "World of Warcraft: Forever" },
            { "wowf", "World of Warcraft: Forever" },
            { "wow_classic", "World of Warcraft Classic" },
            { "wow_classic_era", "World of Warcraft Classic" },
            { "hs_beta", "Hearthstone" },
            { "heroes", "Heroes of the Storm" },
            { "s1", "StarCraft: Remastered" },
            { "s2", "StarCraft II" },
            { "w3", "Warcraft III: Reforged" },
            { "rtro", "Blizzard Arcade Collection" },
            { "wlby", "Crash Bandicoot 4: It's About Time" },
            { "gryphon", "Warcraft Rumble" }
        };

        public static List<ScannedGame> Read()
        {
            List<ScannedGame> games = ReadUbisoft().Concat(ReadBattleNet()).Concat(ReadEpic()).ToList();

            // EA games bought on Steam or Epic carry EA's files too, but they belong to the store that installed them
            games.AddRange(ReadEa().Where(ea => !games.Any(g => IsInside(ea.InstallFolder, g.InstallFolder))));

            return games;
        }

        public static bool IsInside(string path, string folder)
        {
            string parent = (folder ?? string.Empty).TrimEnd('\\');

            return parent.Length > 0 && ((path ?? string.Empty).TrimEnd('\\') + "\\").StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static string CleanPath(string path) => (path ?? string.Empty).Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');

        private static string CleanTitle(string title) => title.Replace("™", string.Empty).Replace("®", string.Empty).Trim();

        #region Ubisoft Connect

        private static IEnumerable<ScannedGame> ReadUbisoft()
        {
            string launcherFolder = CleanPath(NativeRegistry.GetText(software + @"Ubisoft\Launcher", "InstallDir"));
            string launcher = new[] { "UbisoftConnect.exe", "upc.exe" }.Select(p => launcherFolder + "\\" + p).FirstOrDefault(NativeFiles.FileExists);

            if (launcher == null)
            {
                yield break;
            }

            foreach (string id in NativeRegistry.GetSubKeys(software + @"Ubisoft\Launcher\Installs").Where(i => Regex.IsMatch(i, "^[0-9]+$")))
            {
                string folder = CleanPath(NativeRegistry.GetText(software + @"Ubisoft\Launcher\Installs\" + id, "InstallDir"));

                // The entry stays behind when a game folder is deleted by hand
                if (!NativeFiles.FolderExists(folder) || folder.IndexOf(@"\steamapps\", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                // Still downloading, or the download was cancelled: Ubisoft Connect records it as installed from the start
                if (NativeFiles.List(folder + @"\uplay_download")?.Count > 0)
                {
                    continue;
                }

                string title = uninstallKeys.Select(k => NativeRegistry.GetText(k + @"\Uplay Install " + id, "DisplayName")).FirstOrDefault(t => t.Length > 0);

                yield return new ScannedGame
                {
                    Key = "ubi:" + id,
                    StoreIds = { "ubi:" + id },
                    RawName = CleanTitle(title ?? Path.GetFileName(folder)),
                    TitleIsKnown = title != null,
                    Source = "Ubisoft Connect",
                    InstallFolder = folder,
                    LauncherPath = launcher,
                    LauncherArguments = $"uplay://launch/{id}/0",
                    ExecutableIsSure = true
                };
            }
        }

        #endregion

        #region Battle.net

        /// <summary>
        /// The list Battle.net keeps for the Xbox app: what is installed, under its own name. Product id, name and main program.
        /// </summary>
        public static List<(string Uid, string Title, string Program)> ReadBattleNetList()
        {
            var games = new List<(string, string, string)>();

            if (JsonObject.TryParse(NativeFiles.ReadText(battleNetList) ?? string.Empty, out JsonObject root) &&
                root.TryGetValue("installed", out IJsonValue installed) && installed.ValueType == JsonValueType.Array)
            {
                foreach (JsonObject game in installed.GetArray().Where(g => g.ValueType == JsonValueType.Object).Select(g => g.GetObject()))
                {
                    string uid = GameFolderScanner.Text(game, "product_id").ToLowerInvariant();

                    if (Regex.IsMatch(uid, "^[a-z0-9_]+$"))
                    {
                        games.Add((uid, CleanTitle(GameFolderScanner.Text(game, "name")), CleanPath(GameFolderScanner.Text(game, "icon_path"))));
                    }
                }
            }

            return games;
        }

        private static IEnumerable<ScannedGame> ReadBattleNet()
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (uid, title, path) in ReadBattleNetList())
            {
                string folder = path.Length == 0 ? string.Empty : Path.GetDirectoryName(path) ?? string.Empty;
                List<FileItem> items = folder.Length == 0 ? null : NativeFiles.List(folder);
                ExeCandidate program = items == null ? null : FindBattleNetProgram(items, path);

                if (program != null && found.Add(uid))
                {
                    bool isKnown = BattleNetNames.TryGetValue(uid, out string known);

                    yield return new ScannedGame
                    {
                        Key = "bnet:" + uid,
                        StoreIds = { "bnet:" + uid },
                        RawName = isKnown ? known : title.Length > 0 ? title : Path.GetFileName(folder),
                        TitleIsKnown = isKnown || title.Length > 0,
                        Source = "Battle.net",
                        InstallFolder = folder,
                        Executables = { program },
                        ExecutableIsSure = true
                    };
                }
            }

            // Games an older Battle.net did not put in that list
            foreach (string root in uninstallKeys)
            {
                foreach (string name in NativeRegistry.GetSubKeys(root))
                {
                    string key = root + "\\" + name;
                    string uninstall = NativeRegistry.GetText(key, "UninstallString");

                    if (uninstall.IndexOf("Blizzard Uninstaller.exe", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    string uid = Regex.Match(uninstall, @"--uid=""?([A-Za-z0-9_]+)(?=[""\s]|$)").Groups[1].Value.ToLowerInvariant();
                    string folder = CleanPath(NativeRegistry.GetText(key, "InstallLocation"));
                    List<FileItem> items = uid.Length == 0 || folder.Length == 0 ? null : NativeFiles.List(folder);
                    ExeCandidate program = items == null ? null : FindBattleNetProgram(items, CleanPath(NativeRegistry.GetText(key, "DisplayIcon")));

                    // The Battle.net app itself is registered the same way (its uid has a dot), and is not a game
                    if (program == null || !found.Add(uid))
                    {
                        continue;
                    }

                    bool isKnown = BattleNetNames.TryGetValue(uid, out string title);
                    string displayName = CleanTitle(NativeRegistry.GetText(key, "DisplayName"));

                    yield return new ScannedGame
                    {
                        Key = "bnet:" + uid,
                        StoreIds = { "bnet:" + uid },
                        RawName = isKnown ? title : displayName.Length > 0 ? displayName : Path.GetFileName(folder),
                        TitleIsKnown = isKnown || displayName.Length > 0,
                        Source = "Battle.net",
                        InstallFolder = folder,
                        Executables = { program },
                        ExecutableIsSure = true
                    };
                }
            }
        }

        /// <summary>
        /// Battle.net's own desktop shortcuts start "Black Ops 4 Launcher.exe" in the game folder, which signs in
        /// through Battle.net. Games without one are started with their main program.
        /// </summary>
        internal const string BattleNetProductDb = @"C:\ProgramData\Battle.net\Agent\product.db";

        /// <summary>
        /// Battle.net's own record of what it installed (a protobuf file): product id, product code and folder. It still
        /// lists games that the list for the Xbox app leaves out. Anything that does not read as expected is skipped.
        /// </summary>
        public static List<(string Uid, string Code, string Folder)> ParseBattleNetProductDb(byte[] data)
        {
            var installs = new List<(string, string, string)>();

            foreach (byte[] install in ProtoFields(data, 1))
            {
                string uid = ProtoText(install, 1), code = ProtoText(install, 2);
                byte[] settings = ProtoFields(install, 3).FirstOrDefault();
                string folder = settings == null ? string.Empty : CleanPath(ProtoText(settings, 1));

                if (Regex.IsMatch(uid, @"\A[a-z0-9_]{1,60}\z") && folder.Length > 0)
                {
                    installs.Add((uid, code, folder));
                }
            }

            return installs;
        }

        /// <summary>A Battle.net game started with the launcher in its folder, which opens Battle.net. Null without one.</summary>
        internal static ScannedGame BattleNetGame(string uid, string code, string folder)
        {
            List<FileItem> items = NativeFiles.List(folder);
            ExeCandidate program = items == null ? null : FindBattleNetProgram(items, string.Empty);

            if (program == null)
            {
                return null;
            }

            bool isKnown = BattleNetNames.TryGetValue(uid, out string known) || BattleNetNames.TryGetValue(code ?? string.Empty, out known);

            return new ScannedGame
            {
                Key = "bnet:" + uid,
                StoreIds = { "bnet:" + uid },
                RawName = isKnown ? known : Path.GetFileName(folder),
                TitleIsKnown = isKnown,
                Source = "Battle.net",
                InstallFolder = folder,
                Executables = { program },
                ExecutableIsSure = true
            };
        }

        /// <summary>The values of one field of a protobuf message that hold bytes (text or messages).</summary>
        private static List<byte[]> ProtoFields(byte[] data, int wanted)
        {
            var values = new List<byte[]>();
            int at = 0;

            while (at < data.Length)
            {
                if (!ProtoNumber(data, ref at, out ulong key))
                {
                    break;
                }

                int field = (int)(key >> 3), type = (int)(key & 7);
                ulong length = 0;

                switch (type)
                {
                    case 0:
                        if (!ProtoNumber(data, ref at, out _)) return values;
                        continue;
                    case 1:
                        length = 8;
                        break;
                    case 2:
                        if (!ProtoNumber(data, ref at, out length)) return values;
                        break;
                    case 5:
                        length = 4;
                        break;
                    default:
                        return values;
                }

                if (length > (ulong)(data.Length - at))
                {
                    break;
                }

                if (type == 2 && field == wanted)
                {
                    var value = new byte[length];
                    Array.Copy(data, at, value, 0, (int)length);
                    values.Add(value);
                }

                at += (int)length;
            }

            return values;
        }

        private static bool ProtoNumber(byte[] data, ref int at, out ulong value)
        {
            value = 0;

            for (int shift = 0; shift < 64 && at < data.Length; shift += 7)
            {
                byte part = data[at++];
                value |= (ulong)(part & 0x7F) << shift;

                if ((part & 0x80) == 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static string ProtoText(byte[] message, int field)
        {
            byte[] value = ProtoFields(message, field).FirstOrDefault();

            return value == null ? string.Empty : System.Text.Encoding.UTF8.GetString(value);
        }

        private static ExeCandidate FindBattleNetProgram(List<FileItem> items, string mainProgram)
        {
            FileItem program = items.Where(i => !i.IsFolder).FirstOrDefault(i => i.Name.EndsWith(" Launcher.exe", StringComparison.OrdinalIgnoreCase)) ??
                               items.FirstOrDefault(i => !i.IsFolder && string.Equals(i.Path, mainProgram, StringComparison.OrdinalIgnoreCase));

            return program == null ? null : new ExeCandidate { Path = program.Path, RelativePath = program.Name, Size = program.Size };
        }

        #endregion

        #region EA app

        private static IEnumerable<ScannedGame> ReadEa()
        {
            foreach (EaInstall install in FindEaInstalls())
            {
                if (install.Folder.IndexOf(@"\steamapps\", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                ScannedGame game = null;

                if (install.Program != null)
                {
                    game = new ScannedGame
                    {
                        Executables = { new ExeCandidate { Path = install.Folder + "\\" + install.Program, RelativePath = install.Program } },
                        ExecutableIsSure = true
                    };
                }
                else
                {
                    game = GameFolderScanner.ScanGame(install.Folder);
                }

                if (game == null)
                {
                    continue;
                }

                // EA's programs open the EA app by themselves when it is needed
                game.Key = install.Folder.ToLowerInvariant();
                game.StoreIds = install.ContentIds.Select(i => "ea:" + i).ToList();
                game.RawName = CleanTitle(install.Title);
                game.TitleIsKnown = true;
                game.ManagedBy = null;
                game.Source = "EA app";
                game.InstallFolder = install.Folder;

                yield return game;
            }
        }

        /// <summary>
        /// Every game with __Installer\installerdata.xml, the file the EA app (and Origin before it) puts in each game.
        /// There is no public list of EA's content IDs, so their names come from here too.
        /// </summary>
        public static List<EaInstall> FindEaInstalls()
        {
            var folders = new List<string>();

            foreach (string key in eaKeys)
            {
                folders.AddRange(NativeRegistry.GetSubKeys(key).Select(k => CleanPath(NativeRegistry.GetText(key + "\\" + k, "Install Dir"))));
            }

            // Wherever the player put it: EA's entry in Windows' list of installed programs knows
            var programs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string key in uninstallKeys.SelectMany(root => NativeRegistry.GetSubKeys(root).Select(name => root + "\\" + name)))
            {
                if (NativeRegistry.GetText(key, "UninstallString").IndexOf("EAInstaller", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string folder = CleanPath(NativeRegistry.GetText(key, "InstallLocation"));
                    string program = CleanPath(NativeRegistry.GetText(key, "DisplayIcon"));
                    folders.Add(folder);

                    if (folder.Length > 0 && IsInside(program, folder) && program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        programs[folder] = program.Substring(folder.Length + 1);
                    }
                }
            }

            // The EA app's chosen library folder, then the usual ones on every drive
            Match chosen = Regex.Match(NativeFiles.ReadText(@"C:\ProgramData\EA Desktop\machine.ini") ?? string.Empty, @"downloadinplacedir\s*=\s*(.+)", RegexOptions.IgnoreCase);
            var libraries = new List<string> { CleanPath(chosen.Groups[1].Value) };

            foreach (string drive in NativeFiles.GetDrives())
            {
                libraries.AddRange(eaLibraryFolders.Select(f => drive + f));
            }

            foreach (string library in libraries.Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                folders.AddRange((NativeFiles.List(library) ?? new List<FileItem>()).Where(i => i.IsFolder).Select(i => i.Path));
            }

            var installs = new List<EaInstall>();

            foreach (string folder in folders.Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string xml = NativeFiles.ReadText(folder + @"\__Installer\installerdata.xml");

                if (xml != null)
                {
                    EaInstall install = ParseEaInstall(xml, folder);
                    install.Program = install.Program ?? (programs.TryGetValue(folder, out string known) ? known : null);
                    install.Program = install.Program != null && NativeFiles.FileExists(folder + "\\" + install.Program) ? install.Program : null;
                    installs.Add(install);
                }
            }

            return installs;
        }

        public static EaInstall ParseEaInstall(string xml, string folder)
        {
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.Singleline;

            string[] titlePatterns =
            {
                @"<gameTitle\s+locale=""en_US""\s*>([^<]+)</gameTitle>",
                @"<localeInfo\s+locale=""en_US""\s*>.*?<title>([^<]+)</title>",
                @"<gameTitle[^>]*>([^<]+)</gameTitle>",
                @"<title>([^<]+)</title>"
            };

            string title = titlePatterns.Select(p => WebUtility.HtmlDecode(Regex.Match(xml, p, options).Groups[1].Value).Trim()).FirstOrDefault(t => t.Length > 0);

            // "[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\Some Game\Install Dir]Game.exe"; trials have an entry of their own
            string program = Regex.Matches(xml, @"<launcher\b.*?</launcher>", options).Cast<Match>().Select(m => m.Value)
                .Where(l => !Regex.IsMatch(l, @"<trial>\s*(1|true)\s*</trial>", options))
                .Select(l => WebUtility.HtmlDecode(Regex.Match(l, @"<filePath>\s*(?:\[[^\]]*\])?([^<]*)</filePath>", options).Groups[1].Value).Trim().Replace('/', '\\').TrimStart('\\'))
                .FirstOrDefault(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !p.Contains("..") && !p.Contains(":"));

            return new EaInstall
            {
                Folder = folder,
                Title = title ?? Path.GetFileName(folder),
                ContentIds = Regex.Matches(xml, @"<contentID>\s*([^<\s]+)\s*</contentID>", options).Cast<Match>().Select(m => m.Groups[1].Value).ToList(),
                Program = program
            };
        }

        #endregion

        #region Epic Games

        internal static IEnumerable<ScannedGame> ReadEpic() => ReadEpic(null);

        /// <summary>
        /// Epic's games: the records of the new launcher first (installations.jsonl), then the older .item manifests it
        /// may have left behind. The same game is only returned once.
        /// </summary>
        /// <param name="user">The user's folder; null for the one running the widget.</param>
        internal static IEnumerable<ScannedGame> ReadEpic(string user)
        {
            // The same game can be recorded by both readers: keep the first record (the new launcher's, whose
            // folder is the current one), but take the title from the other when only it knows one.
            var byKey = new Dictionary<string, ScannedGame>(StringComparer.OrdinalIgnoreCase);

            foreach (ScannedGame game in ReadEpicV2(user).Concat(ReadEpicManifests()))
            {
                if (!byKey.TryGetValue(game.Key, out ScannedGame known))
                {
                    byKey[game.Key] = game;
                }
                else if (!known.TitleIsKnown && game.TitleIsKnown)
                {
                    known.RawName = game.RawName;
                    known.TitleIsKnown = true;
                }
            }

            // And the same game can be recorded twice under two ids: one per folder is enough
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            return byKey.Values.Where(g => folders.Add(g.InstallFolder));
        }

        private static IEnumerable<ScannedGame> ReadEpicManifests()
        {
            return (NativeFiles.List(epicManifestFolder) ?? new List<FileItem>())
                .Where(i => !i.IsFolder && i.Name.EndsWith(".item", StringComparison.OrdinalIgnoreCase))
                .Select(i => ParseEpicManifest(NativeFiles.ReadText(i.Path)))
                .Where(g => g != null && NativeFiles.FolderExists(g.InstallFolder));
        }

        // ------------------------------------------------------------------ Epic Games, new launcher

        /// <summary>
        /// The new launcher keeps %LOCALAPPDATA%\com.epicgames.eglv2\installations.jsonl (append-only, the newest line
        /// per installation wins, tombstones remove one) and the catalog entries with the titles and app names.
        /// </summary>
        private static IEnumerable<ScannedGame> ReadEpicV2(string user)
        {
            string profile = string.IsNullOrWhiteSpace(user) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : user;
            string data = CleanPath(profile) + @"\AppData\Local\com.epicgames.eglv2";

            if (!NativeFiles.FolderExists(data))
            {
                data = CleanPath(profile) + @"\AppData\Roaming\com.epicgames.eglv2";
            }

            Dictionary<string, EpicInstall> installs = ReadEpicInstallations(data + @"\installations.jsonl");

            if (installs.Count == 0)
            {
                yield break;
            }

            Dictionary<string, EpicCatalogItem> catalog = ReadEpicCatalog(data + @"\cache");
            Dictionary<string, string> archivedTitles = null;

            foreach (EpicInstall install in installs.Values.OrderBy(i => i.Folder, StringComparer.OrdinalIgnoreCase))
            {
                if (!install.Complete || install.IsFab || !string.IsNullOrEmpty(install.ParentId) || !NativeFiles.FolderExists(install.Folder) ||
                    !IsEpicId(install.Namespace) || !IsEpicId(install.ItemId))
                {
                    continue;
                }

                catalog.TryGetValue(install.ItemId, out EpicCatalogItem known);

                if (known != null && !known.IsGame)
                {
                    continue;
                }

                string app = known == null ? null : known.AppName;

                // The manifest always exists, but its app name is a build name for some games
                if (string.IsNullOrEmpty(app))
                {
                    app = ReadEpicManifestApp(install.Folder + @"\.egstore\" + install.Id + ".manifest");
                }

                if (string.IsNullOrEmpty(app))
                {
                    continue;
                }

                string title = known == null ? string.Empty : CleanTitle(known.Title);
                bool titleIsKnown = title.Length > 0;

                // The catalog cache only has what was looked at, so after an import from the old launcher it may know
                // nothing of a game. The old launcher's records, which the new one keeps in import-scan\v1-items, do.
                if (!titleIsKnown)
                {
                    archivedTitles = archivedTitles ?? ReadEpicArchivedTitles(data);

                    if ((archivedTitles.TryGetValue(install.ItemId, out string archived) || archivedTitles.TryGetValue(app, out archived)) && archived.Length > 0)
                    {
                        title = archived;
                        titleIsKnown = true;
                    }
                }

                if (!titleIsKnown)
                {
                    title = Path.GetFileName(install.Folder);
                }

                yield return new ScannedGame
                {
                    Key = "epic:" + install.ItemId.ToLowerInvariant(),
                    StoreIds = { $"epic:{install.Namespace}:{install.ItemId}" },
                    RawName = title,
                    TitleIsKnown = titleIsKnown,
                    Source = "Epic Games",
                    InstallFolder = install.Folder,
                    LauncherPath = LaunchTarget.LinkOpener,
                    LauncherArguments = $"\"com.epicgames.launcher://apps/{install.Namespace}%3A{install.ItemId}%3A{app}?action=launch&silent=true\"",
                    ExecutableIsSure = true
                };
            }
        }

        /// <summary>
        /// Titles from the old launcher's item records, which the new one keeps in import-scan\v1-items after it
        /// took its installs over. Keyed by catalog item id and by app name.
        /// </summary>
        private static Dictionary<string, string> ReadEpicArchivedTitles(string data)
        {
            var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (FileItem file in (NativeFiles.List(data + @"\import-scan\v1-items") ?? new List<FileItem>())
                .Where(i => !i.IsFolder && i.Name.EndsWith(".item", StringComparison.OrdinalIgnoreCase)))
            {
                if (!JsonObject.TryParse(NativeFiles.ReadText(file.Path) ?? string.Empty, out JsonObject root))
                {
                    continue;
                }

                string title = CleanTitle(GameFolderScanner.Text(root, "DisplayName"));

                if (title.Length == 0)
                {
                    continue;
                }

                foreach (string id in new[] { GameFolderScanner.Text(root, "CatalogItemId"), GameFolderScanner.Text(root, "AppName") }.Where(IsEpicId))
                {
                    titles[id] = title;
                }
            }

            return titles;
        }

        private class EpicInstall
        {
            public string Id { get; set; }
            public string Folder { get; set; }
            public string Namespace { get; set; }
            public string ItemId { get; set; }
            public string ParentId { get; set; }
            public bool Complete { get; set; }
            public bool IsFab { get; set; }
        }

        private class EpicCatalogItem
        {
            public string Title { get; set; }
            public string AppName { get; set; }
            public bool IsGame { get; set; }
        }

        private static Dictionary<string, EpicInstall> ReadEpicInstallations(string path)
        {
            var installs = new Dictionary<string, EpicInstall>(StringComparer.OrdinalIgnoreCase);

            using (Stream stream = NativeFiles.OpenRead(path))
            {
                if (stream == null)
                {
                    return installs;
                }

                using (var reader = new StreamReader(stream))
                {
                    string line;

                    while ((line = reader.ReadLine()) != null)
                    {
                        if (!JsonObject.TryParse(line, out JsonObject record) ||
                            !record.TryGetValue("installationId", out IJsonValue idValue) || idValue.ValueType != JsonValueType.String)
                        {
                            continue;
                        }

                        string id = idValue.GetString();

                        // The id is part of a file name
                        if (!Regex.IsMatch(id, "^[A-Fa-f0-9]{32}$"))
                        {
                            continue;
                        }

                        if (BoolOr(record, "deleted", false))
                        {
                            installs.Remove(id);
                            continue;
                        }

                        if (!installs.TryGetValue(id, out EpicInstall install))
                        {
                            install = new EpicInstall { Id = id };
                            installs[id] = install;
                        }

                        install.Folder = CleanPath(TextOr(record, "dir", install.Folder));
                        install.Namespace = TextOr(record, "namespace", install.Namespace);
                        install.ItemId = TextOr(record, "itemId", install.ItemId);
                        install.ParentId = TextOr(record, "parentInstallationId", install.ParentId);
                        install.Complete = BoolOr(record, "complete", install.Complete);
                        install.IsFab = BoolOr(record, "isFab", install.IsFab);
                    }
                }
            }

            return installs;
        }

        /// <summary>The catalog entries of the first cache that has some: title, app name and whether it is a game.</summary>
        private static Dictionary<string, EpicCatalogItem> ReadEpicCatalog(string cacheRoot)
        {
            var items = new Dictionary<string, EpicCatalogItem>(StringComparer.OrdinalIgnoreCase);

            List<FileItem> folders = (NativeFiles.List(cacheRoot) ?? new List<FileItem>())
                .Where(i => i.IsFolder)
                .OrderBy(i => string.Equals(i.Name, "prod", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ToList();

            foreach (FileItem folder in folders)
            {
                string path = folder.Path + @"\catalog-cache.json";
                FileItem file = NativeFiles.Find(path);

                // A big cache is not worth the memory on a handheld
                if (file == null || file.Size > 64L * 1024 * 1024)
                {
                    continue;
                }

                if (!JsonObject.TryParse(NativeFiles.ReadText(path) ?? string.Empty, out JsonObject root))
                {
                    continue;
                }

                // Current versions keep the items under "items"; older ones under "entries"
                if (!root.TryGetValue("items", out IJsonValue entries) || entries.ValueType != JsonValueType.Object)
                {
                    if (!root.TryGetValue("entries", out entries) || entries.ValueType != JsonValueType.Object)
                    {
                        continue;
                    }
                }

                foreach (KeyValuePair<string, IJsonValue> entry in entries.GetObject())
                {
                    if (entry.Value.ValueType != JsonValueType.Object ||
                        !entry.Value.GetObject().TryGetValue("item", out IJsonValue itemValue) || itemValue.ValueType != JsonValueType.Object)
                    {
                        continue;
                    }

                    JsonObject item = itemValue.GetObject();
                    string id = TextOr(item, "id", entry.Key);

                    if (id.Length > 0)
                    {
                        items[id] = new EpicCatalogItem
                        {
                            Title = TextOr(item, "title", string.Empty),
                            AppName = EpicReleaseApp(item),
                            IsGame = IsEpicGame(item)
                        };
                    }
                }

                if (items.Count > 0)
                {
                    break;
                }
            }

            return items;
        }

        /// <summary>Whether the catalog calls it a game; anything unknown is kept.</summary>
        private static bool IsEpicGame(JsonObject item)
        {
            if (!item.TryGetValue("categories", out IJsonValue categories) || categories.ValueType != JsonValueType.Array)
            {
                return true;
            }

            return categories.GetArray().Any(c => c.ValueType == JsonValueType.Object &&
                string.Equals(GameFolderScanner.Text(c.GetObject(), "path"), "games", StringComparison.OrdinalIgnoreCase));
        }

        private static string EpicReleaseApp(JsonObject item)
        {
            if (!item.TryGetValue("releaseInfo", out IJsonValue releases) || releases.ValueType != JsonValueType.Array)
            {
                return null;
            }

            return releases.GetArray().Where(v => v.ValueType == JsonValueType.Object)
                .Select(v => GameFolderScanner.Text(v.GetObject(), "appId")).FirstOrDefault(a => a.Length > 0);
        }

        private static bool IsEpicId(string id) => Regex.IsMatch(id ?? string.Empty, @"\A[A-Za-z0-9_.-]{1,200}\z");

        /// <summary>The app name in the installed build's manifest (see Epic's Artifact Delivery Service format).</summary>
        private static string ReadEpicManifestApp(string path)
        {
            try
            {
                using (Stream stream = NativeFiles.OpenRead(path))
                {
                    if (stream == null || stream.Length < 41)
                    {
                        return null;
                    }

                    using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
                    {
                        if (reader.ReadUInt32() != 0x44BEC00C)
                        {
                            return null;
                        }

                        uint headerSize = reader.ReadUInt32();
                        reader.ReadUInt32(); // body size, uncompressed
                        reader.ReadUInt32(); // body size, stored
                        reader.ReadBytes(20); // SHA-1 of the body
                        byte flags = reader.ReadByte();
                        reader.ReadUInt32(); // manifest version

                        if (headerSize < 41 || headerSize > 41 + 4096 || (flags & 2) != 0)
                        {
                            return null;
                        }

                        if (headerSize > 41)
                        {
                            reader.ReadBytes((int)(headerSize - 41));
                        }

                        Stream body = stream;

                        if ((flags & 1) != 0)
                        {
                            int first = reader.ReadByte(), second = reader.ReadByte();

                            // zlib's header, then the deflate data .NET reads
                            if (first != 0x78 || (first * 256 + second) % 31 != 0)
                            {
                                return null;
                            }

                            body = new DeflateStream(stream, CompressionMode.Decompress, true);
                        }

                        using (var data = new BinaryReader(body, Encoding.UTF8, true))
                        {
                            data.ReadUInt32(); // section size
                            data.ReadByte();   // data version
                            data.ReadUInt32(); // feature level
                            data.ReadByte();   // is file data
                            data.ReadUInt32(); // app id
                            string app = ReadEpicString(data);

                            return IsEpicId(app) ? app : null;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not read Epic's manifest {path}: {ex.Message}");

                return null;
            }
        }

        /// <summary>The manifest's strings: a length and then UTF-8 bytes, or UTF-16 when the length is negative.</summary>
        private static string ReadEpicString(BinaryReader reader)
        {
            int length = reader.ReadInt32();

            if (length == 0)
            {
                return string.Empty;
            }

            if (length > 0 && length <= 4096)
            {
                byte[] bytes = reader.ReadBytes(length);

                return Encoding.UTF8.GetString(bytes, 0, bytes.Length).TrimEnd('\0');
            }

            if (length < 0 && length >= -2048)
            {
                byte[] bytes = reader.ReadBytes(-length * 2);

                return Encoding.Unicode.GetString(bytes, 0, bytes.Length).TrimEnd('\0');
            }

            return null;
        }

        private static string TextOr(JsonObject obj, string key, string fallback) =>
            obj.TryGetValue(key, out IJsonValue value) && value.ValueType == JsonValueType.String && value.GetString().Length > 0
                ? value.GetString() : fallback;

        private static bool BoolOr(JsonObject obj, string key, bool fallback) =>
            obj.TryGetValue(key, out IJsonValue value) && value.ValueType == JsonValueType.Boolean ? value.GetBoolean() : fallback;

        /// <summary>
        /// Reads one of the launcher's install records. Returns null for add-ons, tools and unfinished installs.
        /// </summary>
        public static ScannedGame ParseEpicManifest(string json)
        {
            if (!JsonObject.TryParse(json ?? string.Empty, out JsonObject root))
            {
                return null;
            }

            string space = GameFolderScanner.Text(root, "CatalogNamespace");
            string item = GameFolderScanner.Text(root, "CatalogItemId");
            string app = GameFolderScanner.Text(root, "AppName");
            string mainApp = GameFolderScanner.Text(root, "MainGameAppName");
            string title = CleanTitle(GameFolderScanner.Text(root, "DisplayName"));

            bool isGame = root.TryGetValue("AppCategories", out IJsonValue categories) && categories.ValueType == JsonValueType.Array &&
                          categories.GetArray().Any(c => c.ValueType == JsonValueType.String && c.GetString() == "games");
            bool isUnfinished = root.TryGetValue("bIsIncompleteInstall", out IJsonValue unfinished) && unfinished.ValueType == JsonValueType.Boolean && unfinished.GetBoolean();

            if (!isGame || isUnfinished || title.Length == 0 || (mainApp.Length > 0 && mainApp != app) ||
                new[] { space, item, app }.Any(p => !IsEpicId(p)))
            {
                return null;
            }

            return new ScannedGame
            {
                Key = "epic:" + item.ToLowerInvariant(),
                StoreIds = { $"epic:{space}:{item}" },
                RawName = title,
                TitleIsKnown = true,
                Source = "Epic Games",
                InstallFolder = CleanPath(GameFolderScanner.Text(root, "InstallLocation")),
                LauncherPath = LaunchTarget.LinkOpener,
                LauncherArguments = $"\"com.epicgames.launcher://apps/{space}%3A{item}%3A{app}?action=launch&silent=true\"",
                ExecutableIsSure = true
            };
        }

        #endregion
    }
}
