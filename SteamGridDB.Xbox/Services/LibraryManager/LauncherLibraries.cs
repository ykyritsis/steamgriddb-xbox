using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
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
        /// The list Battle.net keeps for the Xbox app: what is installed, under its own name. Product id, name, main
        /// program and the link that starts it.
        /// </summary>
        public static List<(string Uid, string Title, string Program, string LaunchUri)> ReadBattleNetList() =>
            ParseBattleNetList(NativeFiles.ReadText(battleNetList));

        /// <summary>The same list from its text, so it can be tested without Battle.net.</summary>
        public static List<(string Uid, string Title, string Program, string LaunchUri)> ParseBattleNetList(string json)
        {
            var games = new List<(string Uid, string Title, string Program, string LaunchUri)>();

            if (JsonObject.TryParse(json ?? string.Empty, out JsonObject root) &&
                root.TryGetValue("installed", out IJsonValue installed) && installed.ValueType == JsonValueType.Array)
            {
                foreach (JsonObject game in installed.GetArray().Where(g => g.ValueType == JsonValueType.Object).Select(g => g.GetObject()))
                {
                    string uid = GameFolderScanner.Text(game, "product_id").ToLowerInvariant();

                    if (Regex.IsMatch(uid, "^[a-z0-9_]+$"))
                    {
                        games.Add((uid, CleanTitle(GameFolderScanner.Text(game, "name")), CleanPath(GameFolderScanner.Text(game, "icon_path")),
                            GameFolderScanner.Text(game, "launch_uri")));
                    }
                }
            }

            return games;
        }

        private static IEnumerable<ScannedGame> ReadBattleNet()
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (uid, title, path, launchUri) in ReadBattleNetList())
            {
                string folder = path.Length == 0 ? string.Empty : Path.GetDirectoryName(path) ?? string.Empty;
                List<FileItem> items = folder.Length == 0 ? null : NativeFiles.List(folder);
                ExeCandidate program = items == null ? null : FindBattleNetProgram(items, path);
                bool isKnown = BattleNetNames.TryGetValue(uid, out string known);
                string name = isKnown ? known : title.Length > 0 ? title : Path.GetFileName(folder);

                if (program != null)
                {
                    if (found.Add(uid))
                    {
                        yield return new ScannedGame
                        {
                            Key = "bnet:" + uid,
                            StoreIds = { "bnet:" + uid },
                            RawName = name,
                            TitleIsKnown = isKnown || title.Length > 0,
                            Source = "Battle.net",
                            InstallFolder = folder,
                            Executables = { program },
                            ExecutableIsSure = true
                        };
                    }
                }
                else if (!string.IsNullOrEmpty(launchUri) && found.Add(uid))
                {
                    // No program to find, but Battle.net wrote the link that starts the game
                    yield return new ScannedGame
                    {
                        Key = "bnet:" + uid,
                        StoreIds = { "bnet:" + uid },
                        RawName = name,
                        TitleIsKnown = isKnown || title.Length > 0,
                        Source = "Battle.net",
                        InstallFolder = folder.Length > 0 ? folder : null,
                        LauncherPath = LaunchTarget.LinkOpener,
                        LauncherArguments = $"\"{launchUri}\"",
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

        internal static IEnumerable<ScannedGame> ReadEpic()
        {
            return (NativeFiles.List(epicManifestFolder) ?? new List<FileItem>())
                .Where(i => !i.IsFolder && i.Name.EndsWith(".item", StringComparison.OrdinalIgnoreCase))
                .Select(i => ParseEpicManifest(NativeFiles.ReadText(i.Path)))
                .Where(g => g != null && NativeFiles.FolderExists(g.InstallFolder));
        }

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
                new[] { space, item, app }.Any(p => !Regex.IsMatch(p, "^[A-Za-z0-9_.-]+$")))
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
