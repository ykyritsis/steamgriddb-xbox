using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LibraryManager.Opti
{
    [DataContract]
    public sealed class LibraryGame
    {
        [DataMember(Name = "id")] public string Id;                 // stable per game folder
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "exe")] public string Exe;               // where OptiScaler goes (its folder)
        [DataMember(Name = "root")] public string Root;
        [DataMember(Name = "source")] public string Source;         // steam, ea, xbox, ubisoft, added, folder
        [DataMember(Name = "tech")] public List<string> Tech = new List<string>();
        [DataMember(Name = "antiCheat")] public List<string> AntiCheat = new List<string>();
        [DataMember(Name = "installed")] public bool Installed;     // OptiHelper's OptiScaler is in it
        [DataMember(Name = "damaged")] public bool Damaged;         // a game update removed or replaced OptiScaler's files
        [DataMember(Name = "other")] public string Other;           // another tool's OptiScaler is in it
        [DataMember(Name = "art")] public string Art;               // wide header art, file name under Companion\art
        [DataMember(Name = "icon")] public string Icon;             // square icon, file name under Companion\art
        [DataMember(Name = "cover")] public string Cover;           // the cover the Xbox app shows, file name under Companion\art
        [DataMember(Name = "canUpscale")] public bool CanUpscale;   // ships an upscaler OptiScaler can take over
    }

    /// <summary>
    /// Every installed game OptiScaler could go into (it ships DLSS, FSR 2/3/4 or XeSS), found in the Steam libraries
    /// and the usual EA, Xbox and Ubisoft folders, with art copied from Steam's own library cache (or the game's icon)
    /// into the widget's folder so it can show it.
    /// </summary>
    internal static class Library
    {
        public static string ArtDir { get { return Path.Combine(Program.Dir, "art"); } }

        /// <summary>Deletes cached art for games that are no longer in the library. Files written in the last two days
        /// are kept, so a game that was just in front (and so is not in the list yet) keeps its art.</summary>
        public static void PruneArt(IEnumerable<LibraryGame> list)
        {
            try
            {
                if (!Directory.Exists(ArtDir)) return;
                var keep = new HashSet<string>(list.Select(g => g.Id)) { "lossless" };
                var recent = DateTime.Now.AddDays(-2);
                foreach (var f in Directory.GetFiles(ArtDir))
                {
                    var name = Path.GetFileName(f);
                    var dash = name.IndexOf('-');
                    var key = dash > 0 ? name.Substring(0, dash) : Path.GetFileNameWithoutExtension(name);
                    if (keep.Contains(key) || File.GetLastWriteTime(f) > recent) continue;
                    try { File.Delete(f); } catch { }
                }
            }
            catch (Exception ex) { Log.Write("library: art cleanup failed: " + ex.Message); }
        }

        private static readonly Regex NotGameExe = new Regex(
            "crash|report|launcher|unins|setup|redist|vc_?redist|dxsetup|prereq|helper|easyanticheat|battleye|cef|webhelper|update|install|config|" +
            "handler|bugsplat|dotnet|vcredist|directx|physx|ue4prereq|ue5prereq|benchmark|server|editor|tool", RegexOptions.IgnoreCase);

        private static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Moonlight", "StreamPlay", "Steamworks Common Redistributables", "Lossless Scaling", "SteamVR", "Steam Linux Runtime", "Proton Experimental", "Wallpaper Engine" };

        /// <summary>Scans everything (slow: run it off the main loop).</summary>
        public static List<LibraryGame> Scan(OptiScaler opti)
        {
            var list = new List<LibraryGame>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Directory.CreateDirectory(ArtDir);
            // Games added to the Xbox app by hand come first: the player named them and picked their cover.
            var added = XboxLibrary.Added();
            foreach (var a in added) Add(list, seen, opti, a.Root, a.Title, "added", null, a);
            foreach (var g in SteamGames()) Add(list, seen, opti, g.Item1, g.Item2, "steam", g.Item3);
            foreach (var dir in OtherFolders())
                foreach (var sub in SafeDirs(dir.Item1))
                    Add(list, seen, opti, sub, Path.GetFileName(sub), dir.Item2, null);
            // Folders the player gave the Add games tab, unless the game is listed already (its root may be deeper down).
            foreach (var folder in XboxLibrary.Folders(Program.Dir))
                foreach (var sub in SafeDirs(folder))
                    if (!seen.Any(r => r.StartsWith(sub.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                        Add(list, seen, opti, sub, Path.GetFileName(sub), "folder", null);
            // Installed games first, then by name, so the ones you have OptiScaler in are at the top.
            return list.OrderByDescending(g => g.Installed).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static void Add(List<LibraryGame> list, HashSet<string> seen, OptiScaler opti, string root, string name, string source, string appId, AddedGame added = null)
        {
            try
            {
                if (name == null || NotGames.Contains(name) || !seen.Add(root)) return;
                var tech = Scanner.Upscalers(root);
                var can = tech.Any(t => t == "DLSS" || t == "XeSS" || t.StartsWith("FSR"));
                // A game the player added is always listed: Borderless and Lossless Scaling work in any game.
                if (!can && added == null) return;
                var exe = added == null ? GameExe(root) : AddedExe(added);
                if (exe == null) return;
                var folder = Path.GetDirectoryName(exe);
                var record = opti.Record(folder);
                var g = new LibraryGame
                {
                    Id = Id(folder), Name = name, Exe = exe, Root = root, Source = source, Tech = tech,
                    CanUpscale = can, AntiCheat = AntiCheat.InFolder(root), Installed = record != null, Damaged = opti.Damaged(record),
                    Other = record == null ? opti.Foreign(folder) : null
                };
                Art(g, appId);
                g.Cover = Cover(added != null ? added.Cover : XboxLibrary.SteamCover(appId), g.Id);
                list.Add(g);
            }
            catch (Exception ex) { Log.Write("library: " + root + ": " + ex.Message); }
        }

        /// <summary>The program of an added game OptiScaler belongs next to. The player's pick, except when that is only
        /// a starter: Unreal games keep the real program in Binaries\Win64, and a script starts something else.</summary>
        private static string AddedExe(AddedGame g)
        {
            var real = Scanner.Files(g.Root, "*-Shipping.exe", 6).FirstOrDefault(f => f.IndexOf("\\Engine\\", StringComparison.OrdinalIgnoreCase) < 0);
            if (real != null) return real;
            return g.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g.Exe : GameExe(g.Root);
        }

        public static string Id(string folder)
        {
            using (var sha = SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(folder.ToLowerInvariant()))).Replace("-", "").Substring(0, 12).ToLowerInvariant();
        }

        /// <summary>The game's main executable: Unreal's *-Shipping.exe, Unity's starter, else the biggest plausible exe.</summary>
        public static string GameExe(string root)
        {
            var exes = Scanner.Files(root, "*.exe", 6).Where(f => !NotGameExe.IsMatch(Path.GetFileNameWithoutExtension(f))).ToList();
            var shipping = exes.FirstOrDefault(f => f.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase) && f.IndexOf("\\Engine\\", StringComparison.OrdinalIgnoreCase) < 0);
            if (shipping != null) return shipping;
            // Unity: a small starter named after the game, next to <name>_Data
            var unity = exes.FirstOrDefault(f => Directory.Exists(Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + "_Data")));
            if (unity != null) return unity;
            return exes.Select(f => { long n = 0; try { n = new FileInfo(f).Length; } catch { } return Tuple.Create(f, n); })
                       .Where(t => t.Item2 > 2 * 1024 * 1024).OrderByDescending(t => t.Item2).Select(t => t.Item1).FirstOrDefault();
        }

        // ------------------------------------------------------------------ where games are

        /// <summary>(install root, name, app id) for every installed Steam app.</summary>
        public static IEnumerable<Tuple<string, string, string>> SteamGames()
        {
            foreach (var lib in Lossless.SteamLibraries().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var apps = Path.Combine(lib, "steamapps");
                string[] manifests;
                try { manifests = Directory.GetFiles(apps, "appmanifest_*.acf"); } catch { continue; }
                foreach (var m in manifests)
                {
                    string text;
                    try { text = File.ReadAllText(m, Encoding.UTF8); } catch { continue; }
                    var id = Field(text, "appid"); var name = Field(text, "name"); var dir = Field(text, "installdir");
                    if (dir == null || SharedOnly(text)) continue;
                    var root = Path.Combine(apps, "common", dir);
                    if (Directory.Exists(root)) yield return Tuple.Create(root, name ?? dir, id);
                }
            }
        }

        /// <summary>The Steam app id of the game installed at this root, or null.</summary>
        public static string SteamAppId(string root)
        {
            var dir = Path.GetFileName(root.TrimEnd('\\'));
            var apps = Path.GetDirectoryName(Path.GetDirectoryName(root.TrimEnd('\\')));
            if (apps == null || !Path.GetFileName(apps).Equals("steamapps", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                foreach (var m in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    var text = File.ReadAllText(m, Encoding.UTF8);
                    if (!SharedOnly(text) && string.Equals(Field(text, "installdir"), dir, StringComparison.OrdinalIgnoreCase)) return Field(text, "appid");
                }
            }
            catch { }
            return null;
        }

        /// <summary>Not a game that is installed, only the files another one in the same folder shares with it (Black Ops II).</summary>
        private static bool SharedOnly(string acf)
        {
            int flags;
            return int.TryParse(Field(acf, "StateFlags"), out flags) && (flags & 64) != 0;
        }

        private static string Field(string acf, string key)
        {
            var m = Regex.Match(acf, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : null;
        }

        private static IEnumerable<Tuple<string, string>> OtherFolders()
        {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            yield return Tuple.Create(Path.Combine(pf, "EA Games"), "ea");
            yield return Tuple.Create(Path.Combine(pf86, "Ubisoft", "Ubisoft Game Launcher", "games"), "ubisoft");
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                yield return Tuple.Create(Path.Combine(d.RootDirectory.FullName, "XboxGames"), "xbox");
        }

        private static IEnumerable<string> SafeDirs(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : new string[0]; } catch { return new string[0]; }
        }

        // ------------------------------------------------------------------ art

        /// <summary>Fills Art (wide) and Icon (square) for a game, copying them into the widget's folder once.</summary>
        public static void Art(LibraryGame g, string appId)
        {
            appId = appId ?? SteamAppId(g.Root);
            if (appId != null)
            {
                g.Art = CopySteam(appId, "library_header.jpg", "header", g.Id) ?? CopySteam(appId, "header.jpg", "header", g.Id);
                g.Icon = SteamIcon(appId, g.Id);
            }
            if (g.Icon == null) g.Icon = ExeIcon(g.Exe, g.Id);
        }

        /// <summary>Art for the game in front (the header banner shows the wide hero art when Steam has it).</summary>
        public static void ArtFor(GameState s)
        {
            var g = new LibraryGame { Id = Id(s.Folder), Exe = s.Exe, Root = s.Root };
            var appId = SteamAppId(s.Root);
            if (appId != null) g.Art = CopySteam(appId, "library_hero.jpg", "hero", g.Id) ?? CopySteam(appId, "library_header.jpg", "header", g.Id);
            Art(g, appId);
            var added = XboxLibrary.For(s.Exe, s.Root);
            g.Cover = Cover(added != null ? added.Cover : XboxLibrary.SteamCover(appId), g.Id);
            s.Art = g.Art; s.Icon = g.Icon; s.Cover = g.Cover;
        }

        /// <summary>Copies a cover next to the other art. The name carries the file's date, so a cover changed on the
        /// Library tab gets a new name and the widget loads it again.</summary>
        private static string Cover(string src, string id)
        {
            if (src == null) return null;
            try
            {
                var name = id + "-cover-" + File.GetLastWriteTimeUtc(src).Ticks.ToString("x") + ".png";
                var dest = Path.Combine(ArtDir, name);
                if (File.Exists(dest)) return name;
                Directory.CreateDirectory(ArtDir);
                foreach (var old in Directory.GetFiles(ArtDir, id + "-cover-*")) try { File.Delete(old); } catch { }
                File.Copy(src, dest, true);
                File.SetAttributes(dest, FileAttributes.Normal);   // protected covers are read-only
                return name;
            }
            catch { return null; }
        }

        private static string SteamCache(string appId)
        {
            var steam = Lossless.SteamLibraries().FirstOrDefault();
            return steam == null ? null : Path.Combine(steam, "appcache", "librarycache");
        }

        private static string CopySteam(string appId, string file, string kind, string id)
        {
            var cache = SteamCache(appId);
            if (cache == null) return null;
            var name = id + "-" + kind + ".jpg";
            var dest = Path.Combine(ArtDir, name);
            if (File.Exists(dest)) return name;
            string src = null;
            var dir = Path.Combine(cache, appId);
            if (Directory.Exists(dir)) src = Scanner.Files(dir, file, 2).FirstOrDefault();
            if (src == null)
            {
                var legacy = Path.Combine(cache, appId + "_" + file.Replace("library_header", "header"));
                if (File.Exists(legacy)) src = legacy;
            }
            if (src == null) return null;
            try { Directory.CreateDirectory(ArtDir); File.Copy(src, dest, true); return name; } catch { return null; }
        }

        /// <summary>Steam's icon for an app: the hash-named jpg at the top of its cache folder (or the legacy _icon.jpg).</summary>
        private static string SteamIcon(string appId, string id)
        {
            var cache = SteamCache(appId);
            if (cache == null) return null;
            var name = id + "-icon.jpg";
            var dest = Path.Combine(ArtDir, name);
            if (File.Exists(dest)) return name;
            string src = null;
            var dir = Path.Combine(cache, appId);
            try
            {
                if (Directory.Exists(dir))
                    src = Directory.GetFiles(dir, "*.jpg").FirstOrDefault(f => Regex.IsMatch(Path.GetFileNameWithoutExtension(f), "^[0-9a-f]{40}$"));
            }
            catch { }
            if (src == null && File.Exists(Path.Combine(cache, appId + "_icon.jpg"))) src = Path.Combine(cache, appId + "_icon.jpg");
            if (src == null) return null;
            try { Directory.CreateDirectory(ArtDir); File.Copy(src, dest, true); return name; } catch { return null; }
        }

        /// <summary>The executable's own icon as a PNG.</summary>
        public static string ExeIcon(string exe, string id)
        {
            if (exe == null || !File.Exists(exe)) return null;
            var name = id + "-exe.png";
            var dest = Path.Combine(ArtDir, name);
            if (File.Exists(dest)) return name;
            try
            {
                using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                using (var bmp = icon.ToBitmap())
                {
                    Directory.CreateDirectory(ArtDir);
                    bmp.Save(dest, ImageFormat.Png);
                }
                return name;
            }
            catch { return null; }
        }

        /// <summary>Lossless Scaling's icon (Steam app 993090), for its card.</summary>
        public static string LosslessIcon()
        {
            var name = SteamIcon("993090", "lossless");
            if (name != null) return name;
            return Lossless.Exe == null ? null : ExeIcon(Lossless.Exe, "lossless");
        }
    }
}
