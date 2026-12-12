using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

using Windows.Data.Json;

using SteamGridDB.Xbox.Services.Stores;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    public class ExeCandidate
    {
        public string Path { get; set; }

        /// <summary>Path below the game folder, for showing to the user.</summary>
        public string RelativePath { get; set; }

        public long Size { get; set; }
        public double Score { get; set; }
        public string Arguments { get; set; } = string.Empty;
    }

    /// <summary>
    /// A game found on disk or in another launcher, before its name has been looked up.
    /// </summary>
    public class ScannedGame
    {
        /// <summary>Stable identity, so choices made for this game are remembered.</summary>
        public string Key { get; set; }

        /// <summary>Folder or file name, or the launcher's own title.</summary>
        public string RawName { get; set; }

        /// <summary>The title is known for certain (from the store's or launcher's own files).</summary>
        public bool TitleIsKnown { get; set; }

        public string Source { get; set; } = string.Empty;

        /// <summary>The store's ids as the Xbox app writes them ("gog:1207658924"), when known.</summary>
        public List<string> StoreIds { get; set; } = new List<string>();

        /// <summary>Where the game is installed, when that is known apart from its program.</summary>
        public string InstallFolder { get; set; }

        /// <summary>Set when a launcher whose games the Xbox app lists by itself installed the game.</summary>
        public string ManagedBy { get; set; }

        public List<ExeCandidate> Executables { get; set; } = new List<ExeCandidate>();

        /// <summary>One program is clearly the game.</summary>
        public bool ExecutableIsSure { get; set; }

        /// <summary>For games started through a launcher instead of a program of their own.</summary>
        public string LauncherPath { get; set; }

        public string LauncherArguments { get; set; }

        /// <summary>Cover offered by the launcher, used when no square cover is found.</summary>
        public string CoverUrl { get; set; }
    }

    /// <summary>
    /// Finds games in library folders: one per subfolder, with its most likely program.
    /// </summary>
    public static class GameFolderScanner
    {
        /// <summary>Opens links of other launchers (heroic://..., com.epicgames.launcher://...).</summary>
        public const string LinkOpener = @"C:\Windows\explorer.exe";

        private const int maxDepth = 4;
        private const int maxFoldersPerGame = 400;
        private const double sureMargin = 15;

        private static readonly HashSet<string> ignoredFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "system volume information", "windowsapps", "msdownld.tmp", "steamapps", "_commonredist", "commonredist", "_redist", "redist",
            "redistributables", "redistributable", "directx", "dotnet", "vcredist", "__installer", "_installer", "installer", "installers", "support",
            "easyanticheat", "battleye", "tools", "sdk", "docs", "jre", "java", "python", "node_modules", "mono", "monobleedingedge",
            "crashreporter", "extras", "__macosx", "prerequisites", "prereqs"
        };

        // Words in a program's name that mean it is not the game itself
        private static readonly HashSet<string> otherPrograms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "setup", "install", "installer", "uninstall", "uninstaller", "unins", "redist", "crash", "crashpad", "crashes", "crashreport",
            "crashreporter", "crashhandler", "crashsender", "reporter", "bugreport", "bugreporter", "helper", "subprocess", "cef", "cefprocess",
            "webhelper", "update", "updater", "patcher", "patch", "touchup", "cleanup", "activation", "config", "configuration", "configurator",
            "settings", "benchmark", "editor", "server", "dedicated", "diagnostics", "easyanticheat", "battleye", "beservice", "prereq",
            "prerequisites", "prerequisite", "register", "registration", "browser", "overlay", "modkit"
        };

        private static readonly Regex otherProgramNames = new Regex(
            @"^(unins\d*|vc_?redist.*|vcredist.*|dxsetup|dxwebsetup|oalinst|dotnetfx.*|ndp\d.*|physx.*|xnafx.*|unitycrashhandler.*|ue\dprereqsetup.*|" +
            @"ueprereqsetup.*|qtwebengineprocess|ffmpeg|ffprobe|7z|7za|unrar|python\d*|pythonw|node|java|javaw|notification_helper|createdump|steam|" +
            @"start_protected_game|language ?selector)$", RegexOptions.IgnoreCase);

        private static readonly Regex installerWords = new Regex("^(setup|install|installer|uninstall|uninstaller|unins|redist)$", RegexOptions.IgnoreCase);

        private static readonly Regex wordBreaks = new Regex(@"(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z])(?=[A-Z][a-z])|[\s._\-]+");

        // Parts of one game: several of these with programs do not make a group of games
        private static readonly Regex engineFolders = new Regex(@"^(bin(aries)?\d*|x64|x86|win(32|64)|engine|game|data|system|retail|build|release|launcher|dx\d+|vulkan)$", RegexOptions.IgnoreCase);

        private static readonly Regex gameFiles = new Regex(@"\.(dll|pak|pck|bsa|ba2|wad|rpf)$|^goggame-.*\.info$", RegexOptions.IgnoreCase);

        private static readonly Regex buildSuffix = new Regex(@"[-_ ]?(win(32|64)|x64|x86|64|32)?[-_ ]?(shipping|final|release|dx\d+|vulkan|vk|gl)?$", RegexOptions.IgnoreCase);

        /// <summary>
        /// Scans one library folder. Returns null when it does not exist or cannot be read.
        /// </summary>
        /// <param name="libraryFolder">The folder that holds the games, or one game's own folder.</param>
        /// <param name="excludedPaths">Game folders that another source already covers.</param>
        public static List<ScannedGame> Scan(string libraryFolder, IEnumerable<string> excludedPaths = null)
        {
            string root = libraryFolder.Trim().TrimEnd('\\');
            List<FileItem> items = NativeFiles.List(root);

            if (items == null)
            {
                return null;
            }

            var excluded = new HashSet<string>((excludedPaths ?? Enumerable.Empty<string>()).Select(p => p.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
            var games = new List<ScannedGame>();

            if (excluded.Contains(root))
            {
                return games;
            }

            bool isDriveRoot = root.Length <= 2;

            // The user may have picked one game's own folder rather than the folder that holds their games
            if (!isDriveRoot && IsGameFolder(items))
            {
                AddGame(games, root, items);

                return games;
            }

            ScanContainer(items, excluded, games, isDriveRoot ? 0 : 1);

            return games;
        }

        /// <summary>
        /// Looks at one game's own folder. Returns null when there is no program in it.
        /// </summary>
        public static ScannedGame ScanGame(string folder)
        {
            var games = new List<ScannedGame>();
            AddGame(games, folder, NativeFiles.List(folder) ?? new List<FileItem>());

            return games.FirstOrDefault();
        }

        private static void ScanContainer(List<FileItem> items, HashSet<string> excluded, List<ScannedGame> games, int groupLevels)
        {
            foreach (FileItem file in items.Where(i => !i.IsFolder))
            {
                if (IsProgram(file.Name) && !IsOtherProgram(file.Name))
                {
                    // A single-file game lying directly in the library folder
                    games.Add(new ScannedGame
                    {
                        Key = file.Path.ToLowerInvariant(),
                        RawName = Path.GetFileNameWithoutExtension(file.Name),
                        Executables = { new ExeCandidate { Path = file.Path, RelativePath = file.Name, Size = file.Size } },
                        ExecutableIsSure = true
                    });
                }
                else if (IsShortcut(file.Name))
                {
                    ScannedGame shortcut = ReadShortcut(file.Path, NativeFiles.ReadText(file.Path));

                    if (shortcut != null)
                    {
                        games.Add(shortcut);
                    }
                }
            }

            foreach (FileItem sub in items.Where(i => i.IsFolder && !IsIgnoredFolder(i.Name) && !excluded.Contains(i.Path)))
            {
                List<FileItem> children = NativeFiles.List(sub.Path);

                if (children == null)
                {
                    continue;
                }

                if (groupLevels > 0 && IsGroupFolder(children))
                {
                    ScanContainer(children, excluded, games, groupLevels - 1);
                }
                else
                {
                    AddGame(games, sub.Path, children);
                }
            }
        }

        /// <summary>
        /// Whether a folder only groups games ("RPGs", "GOG"): no files of its own besides shortcuts, and at least two
        /// subfolders that hold programs directly.
        /// </summary>
        private static bool IsGroupFolder(List<FileItem> children)
        {
            if (children.Any(c => !c.IsFolder && !IsShortcut(c.Name)))
            {
                return false;
            }

            return children.Any(c => !c.IsFolder) || children.Count(c => !IsIgnoredFolder(c.Name) && !engineFolders.IsMatch(c.Name) &&
                (NativeFiles.List(c.Path) ?? new List<FileItem>()).Any(f => !f.IsFolder && IsProgram(f.Name) && !IsOtherProgram(f.Name))) >= 2;
        }

        private static bool IsGameFolder(List<FileItem> items)
        {
            return items.Any(i => !i.IsFolder && IsProgram(i.Name) && !IsOtherProgram(i.Name)) &&
                   items.Any(i => i.IsFolder ? i.Name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase) : gameFiles.IsMatch(i.Name));
        }

        private static void AddGame(List<ScannedGame> games, string folder, List<FileItem> items)
        {
            var game = new ScannedGame
            {
                Key = folder.ToLowerInvariant(),
                RawName = Path.GetFileName(folder),
                ManagedBy = GetManagingLauncher(items)
            };

            if (!ReadGogInfo(game, folder, items))
            {
                ReadItchReceipt(game, folder, items);
                FindExecutables(game, folder, items);
            }

            if (game.Executables.Count > 0)
            {
                games.Add(game);
            }
        }

        /// <summary>
        /// Recognises folders installed by launchers whose games the Xbox app lists by itself.
        /// </summary>
        private static string GetManagingLauncher(List<FileItem> items)
        {
            foreach (FileItem item in items)
            {
                switch (item.Name.ToLowerInvariant())
                {
                    case ".build.info":
                        return "Battle.net";
                    case ".egstore":
                        return "Epic Games";
                    case "__installer":
                        return "EA app";
                    case "uplay_install.state":
                    case "uplay_install.manifest":
                        return "Ubisoft Connect";
                }
            }

            return null;
        }

        #region Programs

        private static void FindExecutables(ScannedGame game, string folder, List<FileItem> rootItems)
        {
            var found = new List<ExeCandidate>();
            var rejected = new List<ExeCandidate>();
            var dataFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<KeyValuePair<int, List<FileItem>>>();
            queue.Enqueue(new KeyValuePair<int, List<FileItem>>(0, rootItems));

            for (int visited = 0; queue.Count > 0 && visited < maxFoldersPerGame; visited++)
            {
                KeyValuePair<int, List<FileItem>> level = queue.Dequeue();

                // Once a program was found near the top, deeper ones are almost always tools
                if (level.Key > 2 && found.Count > 0)
                {
                    break;
                }

                foreach (FileItem item in level.Value)
                {
                    if (item.IsFolder)
                    {
                        if (item.Name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase))
                        {
                            dataFolders.Add(item.Path);
                        }
                        else if (level.Key < maxDepth && !IsIgnoredFolder(item.Name))
                        {
                            List<FileItem> children = NativeFiles.List(item.Path);

                            if (children != null)
                            {
                                queue.Enqueue(new KeyValuePair<int, List<FileItem>>(level.Key + 1, children));
                            }
                        }
                    }
                    else if (IsProgram(item.Name))
                    {
                        (IsOtherProgram(item.Name) ? rejected : found).Add(new ExeCandidate
                        {
                            Path = item.Path,
                            RelativePath = item.Path.Substring(folder.Length).TrimStart('\\'),
                            Size = item.Size
                        });
                    }
                }
            }

            // Better to offer an unlikely program than to hide the game, but always ask in that case
            bool onlyUnlikely = found.Count == 0;
            List<ExeCandidate> candidates = onlyUnlikely ? rejected.Where(e => !IsNeverAGame(e.Path)).ToList() : found;

            if (candidates.Count == 0)
            {
                return;
            }

            long largest = candidates.Max(e => e.Size);

            foreach (ExeCandidate exe in candidates)
            {
                exe.Score = ScoreExecutable(exe, game.RawName, dataFolders, largest, candidates);
            }

            game.Executables = candidates.OrderByDescending(e => e.Score).ThenBy(e => e.RelativePath.Length).Take(12).ToList();
            game.ExecutableIsSure = !onlyUnlikely && (candidates.Count == 1 || game.Executables[0].Score - game.Executables[1].Score >= sureMargin);
        }

        private static double ScoreExecutable(ExeCandidate exe, string folderName, HashSet<string> dataFolders, long largest, List<ExeCandidate> all)
        {
            string name = Path.GetFileNameWithoutExtension(exe.Path);
            string bareName = buildSuffix.Replace(name, string.Empty);
            string cleanFolder = TitleMatcher.CleanName(folderName);

            // Programs near the top, and the biggest one, are usually the game
            double score = -8 * exe.RelativePath.Count(c => c == '\\');
            score += exe.Size > 50000000 ? 15 : exe.Size > 5000000 ? 10 : exe.Size > 1000000 ? 5 : exe.Size < 200000 ? -5 : 0;
            score += exe.Size == largest ? 8 : 0;

            // Named after the game, or after its initials
            string folderKey = Squash(TitleMatcher.ExpandKnownName(cleanFolder) ?? cleanFolder);
            string exeKey = Squash(TitleMatcher.ExpandKnownName(bareName) ?? bareName);

            if (exeKey.Length > 1 && folderKey.Length > 1)
            {
                if (exeKey == folderKey)
                {
                    score += 40;
                }
                else if (exeKey.Length > 3 && (folderKey.Contains(exeKey) || exeKey.Contains(folderKey)))
                {
                    score += 28;
                }
                else if (exeKey == TitleMatcher.Initials(cleanFolder))
                {
                    score += 25;
                }
                else
                {
                    score += 28 * StoreArtworkClient.TitleMatchScore(cleanFolder, TitleMatcher.CleanName(name));
                }
            }

            // Unity: Game.exe next to Game_Data
            if (dataFolders.Contains(Path.Combine(Path.GetDirectoryName(exe.Path), name + "_Data")))
            {
                score += 40;
            }

            // Unreal: start the small program at the top when there is one, otherwise the Shipping build
            if (name.EndsWith("-Shipping", StringComparison.OrdinalIgnoreCase))
            {
                score += all.Any(e => e != exe && !e.RelativePath.Contains("\\")) ? -20 : 25;
            }

            if (SplitWords(name).Any(w => string.Equals(w, "launcher", StringComparison.OrdinalIgnoreCase) || string.Equals(w, "boot", StringComparison.OrdinalIgnoreCase)))
            {
                score -= 25;
            }

            // Prefer the 64-bit build when both are there
            if (Regex.IsMatch(name, @"(x86|win32|[-_ ]32)(bit)?$", RegexOptions.IgnoreCase))
            {
                score -= 16;
            }

            return score;
        }

        private static string Squash(string name) => StoreArtworkClient.NormaliseTitle(name).Replace(" ", string.Empty);

        private static IEnumerable<string> SplitWords(string name) => wordBreaks.Split(name).Where(w => w.Length > 0);

        private static bool IsProgram(string name) => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

        private static bool IsShortcut(string name) => name.EndsWith(".url", StringComparison.OrdinalIgnoreCase);

        private static bool IsOtherProgram(string fileName)
        {
            string name = Path.GetFileNameWithoutExtension(fileName);

            return otherProgramNames.IsMatch(name) || SplitWords(name).Any(w => otherPrograms.Contains(w));
        }

        private static bool IsNeverAGame(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);

            return otherProgramNames.IsMatch(name) || SplitWords(name).Any(w => installerWords.IsMatch(w));
        }

        private static bool IsIgnoredFolder(string name) => name.StartsWith(".") || name.StartsWith("$") || ignoredFolders.Contains(name);

        #endregion

        #region Store files

        /// <summary>
        /// GOG games carry a file naming the game and the program to start, so nothing has to be guessed.
        /// </summary>
        /// <returns>True when the program was found this way.</returns>
        private static bool ReadGogInfo(ScannedGame game, string folder, List<FileItem> items)
        {
            foreach (FileItem info in items.Where(i => !i.IsFolder && Regex.IsMatch(i.Name, @"^goggame-\d+\.info$", RegexOptions.IgnoreCase)))
            {
                if (!JsonObject.TryParse(NativeFiles.ReadText(info.Path) ?? string.Empty, out JsonObject root))
                {
                    continue;
                }

                string rootId = Text(root, "rootGameId");

                // Expansions have an info file of their own
                if (rootId.Length > 0 && rootId != Text(root, "gameId"))
                {
                    continue;
                }

                if (Text(root, "name").Length > 0)
                {
                    game.RawName = Text(root, "name");
                    game.TitleIsKnown = true;
                }

                game.Source = "GOG";
                game.StoreIds.Add("gog:" + Text(root, "gameId"));

                if (!root.TryGetValue("playTasks", out IJsonValue tasks) || tasks.ValueType != JsonValueType.Array)
                {
                    return false;
                }

                JsonObject primary = tasks.GetArray().Where(t => t.ValueType == JsonValueType.Object).Select(t => t.GetObject())
                    .FirstOrDefault(t => t.TryGetValue("isPrimary", out IJsonValue p) && p.ValueType == JsonValueType.Boolean && p.GetBoolean());

                string relative = primary == null ? string.Empty : Text(primary, "path").Replace('/', '\\').TrimStart('\\');
                string path = folder + "\\" + relative;

                if (!IsProgram(relative) || relative.Contains("..") || !NativeFiles.FileExists(path))
                {
                    return false;
                }

                game.Executables = new List<ExeCandidate> { new ExeCandidate { Path = path, RelativePath = relative, Arguments = Text(primary, "arguments") } };
                game.ExecutableIsSure = true;

                return true;
            }

            return false;
        }

        /// <summary>
        /// The itch app leaves a receipt with the game's title and cover in each install.
        /// </summary>
        private static void ReadItchReceipt(ScannedGame game, string folder, List<FileItem> items)
        {
            if (!items.Any(i => i.IsFolder && string.Equals(i.Name, ".itch", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            try
            {
                using (Stream file = NativeFiles.OpenRead(folder + "\\.itch\\receipt.json.gz"))
                {
                    if (file == null)
                    {
                        return;
                    }

                    using (var unzipped = new GZipStream(file, CompressionMode.Decompress))
                    using (var reader = new StreamReader(unzipped))
                    {
                        if (JsonObject.TryParse(reader.ReadToEnd(), out JsonObject root) && root.TryGetValue("game", out IJsonValue value) && value.ValueType == JsonValueType.Object)
                        {
                            JsonObject info = value.GetObject();

                            if (Text(info, "title").Length > 0)
                            {
                                game.RawName = Text(info, "title");
                                game.TitleIsKnown = true;
                            }

                            game.CoverUrl = Text(info, "coverUrl");
                            game.Source = "itch.io";
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Treat it like any other folder
                System.Diagnostics.Debug.WriteLine($"Could not read the itch receipt in {folder}: {ex.Message}");
            }
        }

        /// <summary>
        /// Internet shortcuts that start a game through its launcher (heroic://launch/..., com.epicgames.launcher://...).
        /// Returns null for anything else, such as web pages.
        /// </summary>
        public static ScannedGame ReadShortcut(string path, string content)
        {
            Match line = Regex.Match(content ?? string.Empty, @"^\s*URL\s*=\s*(\S+)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            string target = line.Groups[1].Value;

            if (!line.Success || target.Contains("\"") || !Uri.TryCreate(target, UriKind.Absolute, out Uri uri))
            {
                return null;
            }

            string scheme = uri.Scheme.ToLowerInvariant();

            // Web pages are not games, files can be scanned directly, and the Xbox app lists Steam's games itself
            if (Regex.IsMatch(scheme, "^(https?|file|ftp|steam|shell|mailto|javascript|data|search|ms-.*)$"))
            {
                return null;
            }

            var game = new ScannedGame { Key = target.ToLowerInvariant(), RawName = Path.GetFileNameWithoutExtension(path), ExecutableIsSure = true };

            if (scheme == "recomplauncher")
            {
                // Its links only open the game's page, so start the game the way RecompLauncher's own shortcuts do
                string id = uri.AbsolutePath.Trim('/');

                if (!(uri.Host == "game" || uri.Host == "launch") || !RecompLauncherLibrary.IsValidId(id))
                {
                    return null;
                }

                RecompLauncherLibrary.SetLaunch(game, id);

                return game;
            }

            game.Source = scheme == "com.epicgames.launcher" ? "Epic Games" : scheme;
            game.LauncherPath = LinkOpener;
            game.LauncherArguments = $"\"{target}\"";

            return game;
        }

        internal static string Text(JsonObject obj, string key) => obj.TryGetValue(key, out IJsonValue value) && value.ValueType == JsonValueType.String ? value.GetString() : string.Empty;

        #endregion
    }
}
