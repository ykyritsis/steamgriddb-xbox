using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using SteamGridDB.Xbox.Services.Stores;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// A game in the Xbox app's custom library, and whether it can still start.
    /// </summary>
    public class AddedGame
    {
        public CustomGameEntry Entry { get; set; }

        /// <summary>What is wrong; null when the game's file is where it should be.</summary>
        public string Problem { get; set; }

        /// <summary>The same game found in another place or with another program, after an update for example.</summary>
        public ScannedGame Replacement { get; set; }

        public bool CanRepair => Replacement != null && Replacement.ExecutableIsSure && Replacement.Executables.Count > 0;
    }

    /// <summary>
    /// Finds added games whose program is gone. Games started through a launcher keep working across updates; a DRM-free
    /// update can rename the program or the folder, which leaves the Xbox app pointing at nothing.
    /// </summary>
    public static class AddedGameChecker
    {
        /// <param name="recomps">Games RecompLauncher has installed, or null when they were not read.</param>
        /// <param name="extra">Games of Epic, GOG, Amazon Games, Heroic and Irori, when those are used.</param>
        public static List<AddedGame> Check(IEnumerable<CustomGameEntry> entries, List<ScannedGame> recomps, List<ScannedGame> extra)
        {
            return entries.Select(e => new AddedGame { Entry = e, Problem = FindProblem(e, recomps, extra) }).ToList();
        }

        private static string FindProblem(CustomGameEntry entry, List<ScannedGame> recomps, List<ScannedGame> extra)
        {
            string recompId = LaunchTarget.GetRecompId(entry);
            string file = LaunchTarget.GetFile(entry);

            if (recompId.Length > 0 && recomps != null && !recomps.Any(g => string.Equals(g.Key, "recomp:" + recompId, StringComparison.OrdinalIgnoreCase)))
            {
                return "no longer installed in RecompLauncher";
            }

            if (ExtraLaunchers.LauncherWithout(entry, extra) is string launcher)
            {
                return "no longer installed in " + launcher;
            }

            // For links, only the launcher itself can be checked
            string needed = file ?? Path.Combine(entry.InstallLocation, entry.ExecutableName);

            if (NativeFiles.Find(needed) != null)
            {
                return null;
            }

            string drive = Path.GetPathRoot(needed);

            return NativeFiles.FolderExists(drive) ? $"{Path.GetFileName(needed)} was not found" : $"drive {drive.TrimEnd('\\')} is not connected";
        }

        /// <summary>
        /// Recognises a scanned game as one whose program is gone: the same folder with another program, or the same
        /// title somewhere else.
        /// </summary>
        /// <returns>True when it was, so it should not be offered as a new game.</returns>
        public static bool TryMatch(IEnumerable<AddedGame> games, ScannedGame found, string title)
        {
            // Games that start through a launcher have nothing to repair
            if (found.Executables.Count == 0)
            {
                return false;
            }

            string key = StoreArtworkClient.NormaliseTitle(title);

            AddedGame match = games.Where(g => g.Problem != null && LaunchTarget.GetFile(g.Entry) is string file &&
                (LauncherLibraries.IsInside(file, found.InstallFolder ?? found.Key) || (key.Length > 0 && StoreArtworkClient.NormaliseTitle(g.Entry.Title) == key)))
                .OrderBy(g => g.Replacement == null ? 0 : 1).FirstOrDefault();

            if (match == null)
            {
                return false;
            }

            match.Replacement = match.Replacement ?? found;

            return match.Replacement == found;
        }
    }
}
