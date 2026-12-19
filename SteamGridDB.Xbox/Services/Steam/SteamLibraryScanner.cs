using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Windows.Storage;

using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox.Services.Steam
{
    /// <summary>
    /// A game installed through Steam.
    /// </summary>
    public class InstalledSteamGame
    {
        public string AppId { get; set; }
        public string Name { get; set; }
        public string LibraryPath { get; set; }
        public string InstallFolder { get; set; }
    }

    /// <summary>
    /// Finds games installed by Steam by reading its library files (libraryfolders.vdf and appmanifest_*.acf).
    /// </summary>
    public static class SteamLibraryScanner
    {
        // StateFlags bit meaning "fully installed"
        private const int fullyInstalledFlag = 4;

        // StateFlags bit meaning "only the files another game shares with it". Black Ops II's Zombies brings the campaign's
        // files along that way: Steam then says the campaign is fully installed, but there is no program to start
        private const int sharedOnlyFlag = 64;

        // Steam tools that are installed like games but are not something to launch
        private static readonly HashSet<string> nonGameAppIds = new HashSet<string>
        {
            "228980",   // Steamworks Common Redistributables
            "1070560",  // Steam Linux Runtime
            "1391110",  // Steam Linux Runtime - Soldier
            "1628350",  // Steam Linux Runtime - Sniper
            "250820",   // SteamVR
            "1493710",  // Proton Experimental
            "4099820"   // Ubisoft Connect Services: comes with Ubisoft's games on Steam
        };

        /// <summary>Something Steam installs for other games. The Xbox app has it in its list but does not show it.</summary>
        public static bool IsTool(string appId) => nonGameAppIds.Contains(appId ?? string.Empty);

        private static readonly Regex nonGameNamePattern = new Regex(@"^(Proton\b|Steam Linux Runtime|Steamworks\b|SteamVR\b)", RegexOptions.IgnoreCase);

        /// <summary>
        /// Default Steam install locations, checked in order when no folder is configured.
        /// </summary>
        public static readonly string[] DefaultSteamPaths =
        {
            @"C:\Program Files (x86)\Steam",
            @"C:\Program Files\Steam"
        };

        /// <summary>
        /// Returns the Steam folder (containing steam.exe), or null if Steam cannot be found.
        /// </summary>
        public static async Task<StorageFolder> FindSteamFolderAsync(string configuredPath)
        {
            IEnumerable<string> candidates = string.IsNullOrWhiteSpace(configuredPath)
                ? DefaultSteamPaths
                : new[] { configuredPath.Trim() }.Concat(DefaultSteamPaths);

            foreach (string path in candidates)
            {
                try
                {
                    StorageFolder folder = await StorageFolder.GetFolderFromPathAsync(path);

                    if (await folder.TryGetItemAsync("steam.exe") != null)
                    {
                        return folder;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Steam not found at {path}: {ex.Message}");
                }
            }

            return null;
        }

        /// <summary>
        /// Newer Steam versions keep their game details in appcache\appinfo\ instead of one appinfo.vdf. The Xbox app
        /// still reads the single file, so it then finds no Steam games at its next start and says they were uninstalled.
        /// The helper puts that file back and keeps it there (see Helper\Library\SteamDetails.cs).
        /// True when the Xbox app can read it, and when that cannot be told.
        /// </summary>
        public static async Task<bool> LetXboxAppReadAsync(StorageFolder steamFolder)
        {
            try
            {
                if (!(await steamFolder.TryGetItemAsync("appcache") is StorageFolder cache) || !(await cache.TryGetItemAsync("appinfo") is StorageFolder))
                {
                    return true;
                }

                for (int attempt = 0; attempt < 20; attempt++)
                {
                    if (await cache.TryGetItemAsync("appinfo.vdf") is StorageFile)
                    {
                        return true;
                    }

                    if (attempt == 8)
                    {
                        await Launchers.StartHelperAsync(true);
                    }

                    await Task.Delay(250);
                }

                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>
        /// Lists fully installed games across every Steam library folder.
        /// </summary>
        public static async Task<List<InstalledSteamGame>> GetInstalledGamesAsync(StorageFolder steamFolder)
        {
            var games = new Dictionary<string, InstalledSteamGame>();
            var libraryPaths = new List<string> { steamFolder.Path };

            try
            {
                StorageFolder steamApps = await steamFolder.GetFolderAsync("steamapps");

                if (await steamApps.TryGetItemAsync("libraryfolders.vdf") is StorageFile libraryFile)
                {
                    string vdf = await FileIO.ReadTextAsync(libraryFile);

                    foreach (Match match in Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string path = match.Groups[1].Value.Replace(@"\\", @"\");

                        if (!libraryPaths.Any(p => string.Equals(p.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                        {
                            libraryPaths.Add(path);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not read Steam library folders: {ex.Message}");
            }

            foreach (string libraryPath in libraryPaths)
            {
                try
                {
                    StorageFolder steamApps = await StorageFolder.GetFolderFromPathAsync(Path.Combine(libraryPath, "steamapps"));

                    // Copy the listing first: Steam writes into steamapps while games update
                    foreach (StorageFile manifest in await StorageSnapshot.GetAsync(async () => await steamApps.GetFilesAsync()))
                    {
                        if (!manifest.Name.StartsWith("appmanifest_", StringComparison.OrdinalIgnoreCase) ||
                            !manifest.Name.EndsWith(".acf", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        InstalledSteamGame game = ParseAppManifest(await FileIO.ReadTextAsync(manifest), libraryPath);

                        if (game != null && !games.ContainsKey(game.AppId))
                        {
                            games[game.AppId] = game;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // A library on a disconnected drive must not hide the others
                    System.Diagnostics.Debug.WriteLine($"Could not read Steam library {libraryPath}: {ex.Message}");
                }
            }

            return games.Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>
        /// App IDs Steam has, for telling which games are gone. Also counts the ones it is downloading or updating, and those
        /// in a library that cannot be reached now: a drive that is unplugged does not mean its games were uninstalled.
        /// </summary>
        /// <returns>Null when Steam's own list cannot be read, so nothing can be said.</returns>
        public static async Task<HashSet<string>> GetKnownIdsAsync(StorageFolder steamFolder)
        {
            var ids = new HashSet<string>();
            string vdf;

            try
            {
                StorageFolder main = await steamFolder.GetFolderAsync("steamapps");
                vdf = await FileIO.ReadTextAsync(await main.GetFileAsync("libraryfolders.vdf"));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not read Steam's list of libraries: {ex.Message}");

                return null;
            }

            MatchCollection libraries = Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\"");

            if (libraries.Count == 0)
            {
                return null;
            }

            for (int i = 0; i < libraries.Count; i++)
            {
                try
                {
                    StorageFolder steamApps = await StorageFolder.GetFolderFromPathAsync(Path.Combine(libraries[i].Groups[1].Value.Replace(@"\\", @"\"), "steamapps"));

                    foreach (StorageFile file in await StorageSnapshot.GetAsync(async () => await steamApps.GetFilesAsync()))
                    {
                        Match manifest = Regex.Match(file.Name, @"^appmanifest_(\d+)\.acf$", RegexOptions.IgnoreCase);

                        if (manifest.Success && !await IsSharedOnlyAsync(file))
                        {
                            ids.Add(manifest.Groups[1].Value);
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Steam library {i} cannot be reached: {ex.Message}");

                    // Steam's list says which games are in each library
                    int from = libraries[i].Index, to = i + 1 < libraries.Count ? libraries[i + 1].Index : vdf.Length;

                    foreach (Match app in Regex.Matches(vdf.Substring(from, to - from), "\"(\\d+)\"\\s+\"\\d+\""))
                    {
                        ids.Add(app.Groups[1].Value);
                    }
                }
            }

            return ids;
        }

        /// <summary>False also when the file cannot be read: Steam may be writing it, and then nothing says the game is gone.</summary>
        private static async Task<bool> IsSharedOnlyAsync(StorageFile manifest)
        {
            try
            {
                return IsSharedOnly(await FileIO.ReadTextAsync(manifest));
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static InstalledSteamGame ParseAppManifest(string acf, string libraryPath)
        {
            string appId = GetVdfValue(acf, "appid");
            string name = GetVdfValue(acf, "name");

            if (string.IsNullOrEmpty(appId) || string.IsNullOrEmpty(name) || nonGameAppIds.Contains(appId) || nonGameNamePattern.IsMatch(name))
            {
                return null;
            }

            // Skip games that are still downloading or were only partly installed
            if (int.TryParse(GetVdfValue(acf, "StateFlags"), out int stateFlags) && (stateFlags & fullyInstalledFlag) == 0 || IsSharedOnly(acf))
            {
                return null;
            }

            return new InstalledSteamGame
            {
                AppId = appId,
                Name = name.Replace("™", string.Empty).Replace("®", string.Empty).Trim(),
                LibraryPath = libraryPath,
                InstallFolder = Path.Combine(libraryPath, "steamapps", "common", GetVdfValue(acf, "installdir") ?? string.Empty)
            };
        }

        private static bool IsSharedOnly(string acf) => int.TryParse(GetVdfValue(acf, "StateFlags"), out int stateFlags) && (stateFlags & sharedOnlyFlag) != 0;

        private static string GetVdfValue(string vdf, string key)
        {
            Match match = Regex.Match(vdf, $"\"{Regex.Escape(key)}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);

            return match.Success ? match.Groups[1].Value : null;
        }
    }
}
