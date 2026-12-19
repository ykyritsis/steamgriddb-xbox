using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LibraryManager
{
    /// <summary>
    /// The games Steam has installed, for those it starts through a link. EA's games on Steam have "steam2ea://..." where others
    /// have their program, and the Xbox app leaves out a game whose program it cannot find. The program is only named here:
    /// the Xbox app still starts the game through Steam.
    /// </summary>
    internal static class SteamInstalls
    {
        private static readonly Regex NotTheGame = new Regex(@"anti-?cheat|trial(?!s)|showcase|setup|install|redist|crash(?=[-_ ]?(report|handler|pad|sender|dump|\.|$))|report|touchup|cleanup|server|benchmark|^uplay_download$", RegexOptions.IgnoreCase);

        /// <summary>App id and folder of each installed game, over all Steam libraries.</summary>
        public static Dictionary<uint, string> Read(string steam)
        {
            var games = new Dictionary<uint, string>();
            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
            try
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf")), "\"path\"\\s+\"([^\"]+)\"")) libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
            catch (Exception ex) when (Passing(ex)) { }
            foreach (var library in libraries) try
            {
                foreach (var file in Directory.GetFiles(Path.Combine(library, "steamapps"), "appmanifest_*.acf"))
                {
                    uint id;
                    if (!uint.TryParse(Path.GetFileNameWithoutExtension(file).Substring("appmanifest_".Length), out id)) continue;
                    var folder = Regex.Match(File.ReadAllText(file), "\"installdir\"\\s+\"([^\"]+)\"");
                    if (folder.Success) games[id] = Path.Combine(library, "steamapps", "common", folder.Groups[1].Value);
                }
            }
            catch (Exception ex) when (Passing(ex)) { }   // a drive that is not there, or Steam writing
            return games;
        }

        /// <summary>The program of an EA game, relative to its folder. Null when there is none to be sure of.</summary>
        public static string EaProgram(string folder)
        {
            try
            {
                if (!File.Exists(Path.Combine(folder, "__Installer", "installerdata.xml"))) return null;
                var named = Named(folder);
                if (named != null && !NotTheGame.IsMatch(Path.GetFileName(named))) return named;
                // EA names its anti-cheat as the program of its newer games. The game itself lies next to it
                var beside = named == null ? "" : Path.GetDirectoryName(named);
                var game = LargestProgram(Path.Combine(folder, beside), 0);
                return game != null ? Path.Combine(beside, game) : named;
            }
            catch (Exception ex) when (Passing(ex)) { return null; }
        }

        /// <summary>The largest program nearest to the top of a game's folder that is not a helper of some kind; relative to the folder.</summary>
        public static string LargestProgram(string folder, int depth)
        {
            var level = new List<string> { folder.TrimEnd('\\') };
            for (var i = 0; i <= depth && level.Count > 0; i++)
            {
                var best = level.SelectMany(d => Safe(() => new DirectoryInfo(d).GetFiles("*.exe"))).Where(f => !NotTheGame.IsMatch(f.Name)).OrderByDescending(f => f.Length).FirstOrDefault();
                if (best != null) return best.FullName.Substring(folder.TrimEnd('\\').Length + 1);
                level = level.SelectMany(d => Safe(() => Directory.GetDirectories(d))).Where(d => !NotTheGame.IsMatch(Path.GetFileName(d))).Take(400).ToList();
            }
            return null;
        }

        private static T[] Safe<T>(Func<T[]> read) { try { return read(); } catch (Exception ex) when (Passing(ex)) { return new T[0]; } }

        /// <summary>What EA's own file says: the first program that is not for a trial and is really there.</summary>
        private static string Named(string folder)
        {
            try
            {
                var file = XDocument.Load(Path.Combine(folder, "__Installer", "installerdata.xml"));
                foreach (var launcher in file.Descendants().Where(e => e.Name.LocalName == "launcher"))
                {
                    Func<string, string> value = n => launcher.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value.Trim() ?? "";
                    if (value("trial") == "1") continue;
                    // "[HKEY_LOCAL_MACHINE\...\Install Dir]Game.exe"
                    var path = Regex.Replace(value("filePath"), @"^\[[^\]]*\]", "").Replace('/', '\\').TrimStart('\\');
                    if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !path.Contains("..") && !Path.IsPathRooted(path) && File.Exists(Path.Combine(folder, path))) return path;
                }
            }
            catch (XmlException) { }
            return null;
        }

        private static bool Passing(Exception ex) { return ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException; }
    }
}
