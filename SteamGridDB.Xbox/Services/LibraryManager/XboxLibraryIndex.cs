using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Windows.Data.Json;

using SteamGridDB.Xbox.Services.Stores;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// What the Xbox app already lists, so the same game is not added a second time.
    /// </summary>
    public class XboxLibraryIndex
    {
        // Launchers the Xbox app reads by itself, by the name of their folder in ThirdPartyLibraries
        private static readonly string[] stores = { "steam", "epic", "gog", "ubi", "bnet", "ea" };

        private readonly HashSet<string> storeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> titles = new HashSet<string>();
        private readonly List<CustomGameEntry> customGames;
        private DateTime lastUpdate = DateTime.MinValue;

        /// <param name="localState">The Xbox app's LocalState folder.</param>
        /// <param name="customGames">Entries of its custom library.</param>
        /// <param name="listedTitles">Titles of games it is known to list.</param>
        /// <param name="found">Games found on this PC; the titles of those it lists by ID are learned from them.</param>
        public XboxLibraryIndex(string localState, List<CustomGameEntry> customGames, IEnumerable<string> listedTitles, IEnumerable<ScannedGame> found)
        {
            this.customGames = customGames;

            foreach (string store in stores)
            {
                string path = $@"{localState}\ThirdPartyLibraries\{store}\{store}.manifest";

                if (!JsonObject.TryParse(NativeFiles.ReadText(path) ?? string.Empty, out JsonObject root) ||
                    !root.TryGetValue("gameCache", out IJsonValue cache) || cache.ValueType != JsonValueType.Object)
                {
                    continue;
                }

                FileItem file = NativeFiles.Find(path);
                lastUpdate = file != null && file.Modified > lastUpdate ? file.Modified : lastUpdate;

                foreach (string id in cache.GetObject().Keys.Where(k => k.Contains(":")))
                {
                    storeIds.Add(id);

                    if (store == "ea")
                    {
                        // EA's IDs can carry a prefix: ea:Origin.OFR.50.0001234
                        storeIds.Add("ea:" + id.Substring(Math.Max(id.LastIndexOf('.'), id.LastIndexOf(':')) + 1));
                    }
                }
            }

            AddTitles(listedTitles);
            AddTitles(customGames.Select(g => g.Title));
            AddTitles(found.Where(g => g.StoreIds.Any(storeIds.Contains)).Select(g => g.RawName));

            // Game Pass and Microsoft Store games
            AddTitles(NativeFiles.GetDrives().SelectMany(d => NativeFiles.List(d + "XboxGames") ?? new List<FileItem>())
                .Where(i => i.IsFolder && NativeFiles.FolderExists(i.Path + @"\Content")).Select(i => i.Name));
        }

        private void AddTitles(IEnumerable<string> names) => titles.UnionWith(names.Select(StoreArtworkClient.NormaliseTitle).Where(t => t.Length > 0));

        /// <summary>
        /// Whether the Xbox app lists this very install, through its launcher or as a custom game.
        /// </summary>
        public bool Contains(ScannedGame game)
        {
            return game.StoreIds.Any(storeIds.Contains) || ContainsCustom(game);
        }

        /// <summary>Whether it is a custom game there, rather than one listed through its launcher.</summary>
        public bool ContainsCustom(ScannedGame game) => customGames.Any(g => Starts(g, game));

        public bool HasTitle(string title) => titles.Contains(StoreArtworkClient.NormaliseTitle(title));

        /// <summary>
        /// Whether a launcher's game was installed after the Xbox app last looked. It will list such a game by itself,
        /// so adding it now would leave two of them.
        /// </summary>
        public bool IsPending(ScannedGame game)
        {
            string prefix = game.StoreIds.FirstOrDefault()?.Split(':')[0];

            // After it was reset or newly installed it has read nothing yet, and will list all of Steam a few minutes later
            if (prefix == "steam" && !storeIds.Any(i => i.StartsWith("steam:", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            // Only launchers it has listed something from; the others it evidently does not read
            return prefix != null && game.InstallFolder != null && storeIds.Any(i => i.StartsWith(prefix + ":", StringComparison.OrdinalIgnoreCase)) &&
                   NativeFiles.Find(game.InstallFolder)?.Created > lastUpdate;
        }

        private static bool Starts(CustomGameEntry entry, ScannedGame game)
        {
            string program = LaunchTarget.GetFile(entry) ?? Path.Combine(entry.InstallLocation, entry.ExecutableName);
            string arguments = entry.ExecutableCommandArgs.Replace("\"", string.Empty).Trim();

            if (game.LauncherPath != null)
            {
                string launch = game.LauncherArguments.Replace("\"", string.Empty);

                // A link means the same game whichever program opens it
                if (string.Equals(arguments, launch, StringComparison.OrdinalIgnoreCase) &&
                    (launch.Contains("://") || string.Equals(program, game.LauncherPath, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            string folder = game.InstallFolder ?? (game.LauncherPath == null ? game.Key : null);

            return folder != null && (string.Equals(program, folder, StringComparison.OrdinalIgnoreCase) || LauncherLibraries.IsInside(program, folder));
        }
    }
}
