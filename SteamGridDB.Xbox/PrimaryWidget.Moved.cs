using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // Games whose folder or program got another name, after an update for example. Fix points them at the new one.
    public sealed partial class PrimaryWidget
    {
        // Looking through these would take minutes, and no game is directly in them
        private static readonly string[] tooBig =
        {
            @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData", @"C:\Users", @"C:\Windows",
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };

        private List<AddedGame> movedGames = new List<AddedGame>();

        /// <summary>Looks for the games whose program is gone, around the place it was in.</summary>
        private void FindMoved(List<AddedGame> games, List<ScannedGame> recomps)
        {
            var moved = new List<AddedGame>();

            try
            {
                List<AddedGame> gone = games.Where(g => g.Problem != null && LaunchTarget.GetFile(g.Entry) != null).ToList();

                if (gone.Count > 0)
                {
                    List<string> working = games.Where(g => g.Problem == null).Select(g => LaunchTarget.GetFile(g.Entry)).Where(f => f != null).ToList();
                    List<string> launchers = LauncherLibraries.Read().Where(g => g.InstallFolder != null).Select(g => g.InstallFolder).ToList();

                    // A game that still works must not be taken for the one that is gone
                    foreach (ScannedGame found in gone.SelectMany(PlacesToLook).Distinct(StringComparer.OrdinalIgnoreCase)
                        .SelectMany(f => GameFolderScanner.Scan(f, launchers) ?? new List<ScannedGame>())
                        .Concat(recomps ?? new List<ScannedGame>())
                        .Where(g => g.InstallFolder == null || !working.Any(w => LauncherLibraries.IsInside(w, g.InstallFolder))))
                    {
                        AddedGameChecker.TryMatch(gone, found, found.TitleIsKnown ? found.RawName : TitleMatcher.CleanName(found.RawName));
                    }

                    moved = gone.Where(g => g.CanRepair).ToList();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not look for moved games: {ex.Message}");
            }

            movedGames = moved;
        }

        /// <summary>The closest folder that is left of the game's, and the one that is in.</summary>
        private static IEnumerable<string> PlacesToLook(AddedGame game)
        {
            string folder = Path.GetDirectoryName(LaunchTarget.GetFile(game.Entry));

            while (folder != null && !NativeFiles.FolderExists(folder))
            {
                folder = Path.GetDirectoryName(folder);
            }

            return new[] { folder, folder == null ? null : Path.GetDirectoryName(folder) }
                .Where(f => f != null && Path.GetDirectoryName(f) != null && !tooBig.Contains(f, StringComparer.OrdinalIgnoreCase));
        }

        /// <returns>The number of games that start again.</returns>
        private async Task<int> RepairMovedAsync()
        {
            var changes = new List<CustomGameEntry>();

            foreach (AddedGame game in movedGames)
            {
                ExeCandidate program = game.Replacement.Executables[0];
                var change = new CustomGameEntry { Id = game.Entry.Id, Title = game.Entry.Title };

                if (LaunchTarget.Apply(change, program.Path, LaunchTarget.KeepArguments(game.Entry, program.Arguments)))
                {
                    changes.Add(change);
                }
            }

            return changes.Count == 0 ? 0 : await CustomLibraryWriter.UpdateEntriesAsync(changes);
        }
    }
}
