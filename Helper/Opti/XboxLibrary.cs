using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace OptiHelper.Companion
{
    /// <summary>A game the player added to the Xbox app by hand (or with the widget's Library tab).</summary>
    internal sealed class AddedGame
    {
        public string Title;
        public string Exe;      // the program the Xbox app starts (for a .bat, the script)
        public string Root;     // the game's folder
        public string Cover;    // full path of its cover, or null
    }

    /// <summary>
    /// What the widget's Library tab knows, read from the same files it uses: the games added to the Xbox app, the
    /// covers the Xbox app shows, and the folders the player told the Library tab to look in. Read only.
    /// </summary>
    internal static class XboxLibrary
    {
        private static readonly string LocalState = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Packages\Microsoft.GamingApp_8wekyb3d8bbwe\LocalState");
        private static readonly string ThirdParty = Path.Combine(LocalState, "ThirdPartyLibraries");

        private static Dictionary<string, object> Read(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(s))
                    return new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 }.DeserializeObject(r.ReadToEnd()) as Dictionary<string, object>;
            }
            catch (Exception ex) { Log.Write("xbox library: " + Path.GetFileName(path) + ": " + ex.Message); return null; }
        }

        private static object Value(Dictionary<string, object> o, string key) { object v; return o != null && o.TryGetValue(key, out v) ? v : null; }
        private static string Text(Dictionary<string, object> o, string key) { return Value(o, key) as string ?? ""; }

        private static List<AddedGame> _added;
        private static DateTime _addedStamp;

        /// <summary>The games added to the Xbox app's library, re-read when the file changes.</summary>
        public static List<AddedGame> Added()
        {
            var path = Path.Combine(ThirdParty, @"CustomLibraryManagement\CustomLibraryManagement.manifest");
            var stamp = File.GetLastWriteTimeUtc(path);
            if (_added != null && stamp == _addedStamp) return _added;
            var list = new List<AddedGame>();
            var games = Value(Read(path), "gameCache") as Dictionary<string, object>;
            foreach (var e in games == null ? Enumerable.Empty<Dictionary<string, object>>() : games.Values.OfType<Dictionary<string, object>>())
            {
                try
                {
                    var name = Text(e, "executableName");
                    var started = LinkedFolder(name, Text(e, "executableCommandArgs"));   // the real folder of a game another launcher starts
                    var exe = started != null ? Library.GameExe(started) : Program(Text(e, "installLocation"), name, Text(e, "executableCommandArgs"));
                    if (exe == null) continue;
                    var cover = Text(e, "imagePath");
                    list.Add(new AddedGame { Title = Text(e, "title"), Exe = exe, Root = started ?? Games.RootOf(exe), Cover = File.Exists(cover) ? cover : null });
                }
                catch (Exception ex) { Log.Write("xbox library: " + Text(e, "title") + ": " + ex.Message); }
            }
            _addedStamp = stamp;
            return _added = list;
        }

        /// <summary>The install folder of a game that is started through another launcher, or null.</summary>
        private static string LinkedFolder(string program, string args)
        {
            if (program.Equals("recomplauncher.exe", StringComparison.OrdinalIgnoreCase)) return RecompFolder(args);
            var ubisoft = Regex.Match(args, @"uplay://launch/(\d+)", RegexOptions.IgnoreCase);
            if (ubisoft.Success)
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs\" + ubisoft.Groups[1].Value))
                {
                    var dir = (key == null ? "" : key.GetValue("InstallDir") as string ?? "").Replace('/', '\\').TrimEnd('\\');
                    return dir.Length > 3 && Directory.Exists(dir) ? dir : null;
                }
            var steam = Regex.Match(args, @"(?:-applaunch\s+|steam://(?:rungameid|run)/)(\d+)", RegexOptions.IgnoreCase);
            if (!steam.Success) return null;
            var game = Library.SteamGames().FirstOrDefault(g => g.Item3 == steam.Groups[1].Value);
            return game == null ? null : game.Item1;
        }

        /// <summary>Where RecompLauncher installed the game it starts with "--play id" (a release with several games
        /// uses "id--part").</summary>
        private static string RecompFolder(string args)
        {
            var m = Regex.Match(args, @"--play\s+(\S+)");
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"com.recomplauncher.app\library.json");
            var installed = m.Success ? Value(Read(data), "installed") as Dictionary<string, object> : null;
            if (installed == null) return null;
            var id = m.Groups[1].Value;
            var entry = installed.Values.OfType<Dictionary<string, object>>().FirstOrDefault(e => Text(e, "id") == id) ??
                        installed.Values.OfType<Dictionary<string, object>>().FirstOrDefault(e => Text(e, "id").Length > 0 && id.StartsWith(Text(e, "id") + "--"));
            var path = Text(entry, "path");
            return Directory.Exists(path) ? path.TrimEnd('\\') : null;
        }

        /// <summary>The file a custom entry really starts, or null when it opens a link or another launcher.</summary>
        private static string Program(string folder, string name, string args)
        {
            if (folder.Length == 0 || name.Length == 0) return null;
            if (name.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase))
            {
                // Scripts are stored as: cmd.exe /d /c "cd /d "<folder>" && "<folder>\play.bat""
                var m = Regex.Match(args, "\"([^\"]+\\.(?:bat|cmd))\"", RegexOptions.IgnoreCase);
                return m.Success && File.Exists(m.Groups[1].Value) ? m.Groups[1].Value : null;
            }
            var exe = Path.Combine(folder, name);
            if (!File.Exists(exe)) return null;
            // steam.exe, explorer.exe and the like start something else: that game is found through its own launcher
            if (exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) return null;
            return Regex.IsMatch(Path.GetFileNameWithoutExtension(name), "^(steam|EpicGamesLauncher|EALauncher|EADesktop|upc|UbisoftConnect|Battle\\.net|GalaxyClient|recomplauncher|Playnite.*|StreamPlay)$", RegexOptions.IgnoreCase) ? null : exe;
        }

        /// <summary>The added game a program belongs to, or null.</summary>
        public static AddedGame For(string exe, string root)
        {
            var all = Added();
            return all.FirstOrDefault(g => g.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)) ??
                   all.FirstOrDefault(g => g.Root.Equals(root, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The cover the Xbox app shows for a Steam game: the highest version of steam_730.png, steam_730_v2.png...</summary>
        public static string SteamCover(string appId)
        {
            try
            {
                var dir = Path.Combine(ThirdParty, "steam");
                if (appId == null || !Directory.Exists(dir)) return null;
                return Directory.GetFiles(dir, "steam_" + appId + "*.png")
                    .Select(f => new { f, m = Regex.Match(Path.GetFileName(f), "^steam_" + appId + "(?:_v(\\d+))?\\.png$", RegexOptions.IgnoreCase) })
                    .Where(x => x.m.Success).OrderByDescending(x => x.m.Groups[1].Success ? int.Parse(x.m.Groups[1].Value) : 0)
                    .Select(x => x.f).FirstOrDefault();
            }
            catch { return null; }
        }

        /// <summary>Folders the player chose on the Add games tab (never guessed). "workFolder" is LocalState\Companion.</summary>
        public static List<string> Folders(string workFolder)
        {
            var root = Read(Path.Combine(Path.GetDirectoryName(workFolder.TrimEnd('\\')), "library-manager.json"));
            var folders = Value(root, "folders") as object[];
            return folders == null ? new List<string>() : folders.OfType<string>().Where(Directory.Exists).ToList();
        }
    }
}
