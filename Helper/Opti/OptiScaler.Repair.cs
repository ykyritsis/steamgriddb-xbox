using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OptiHelper.Companion
{
    // Undoing settings that crashed a game, and putting files back that a game update removed or replaced.
    internal sealed partial class OptiScaler
    {
        public void SaveRecord(InstallRecord r) { Save(r); }

        /// <summary>The settings two sets differ in. Frame generation's own settings only count while it is on.</summary>
        public static List<string> Differences(UsedSettings a, UsedSettings b, string gpu)
        {
            var list = new List<string>();
            if (a == null || b == null) return list;
            if ((a.Upscaler ?? "auto") != (b.Upscaler ?? "auto")) list.Add("upscaler");
            if ((a.FrameGen ?? "off") != (b.FrameGen ?? "off")) list.Add("frameGen");
            if ((a.FrameGen ?? "off") != "off")
            {
                if (Math.Max(2, a.FgMulti) != Math.Max(2, b.FgMulti)) list.Add("fgMulti");
                if ((a.FgInput ?? "upscaler") != (b.FgInput ?? "upscaler")) list.Add("fgInput");
                if ((a.HudFix ?? "on") != (b.HudFix ?? "on")) list.Add("hudFix");
            }
            if (LatencyOf(a.Latency, a.FrameGen, gpu) != LatencyOf(b.Latency, b.FrameGen, gpu)) list.Add("latency");
            if ((a.Stats ?? "off") != (b.Stats ?? "off")) list.Add("stats");
            if ((a.Overlay ?? "2") != (b.Overlay ?? "2")) list.Add("overlay");
            return list;
        }

        /// <summary>Puts back the settings the game last ran well with. The game is closed.</summary>
        public bool PutBack(string folder)
        {
            var r = Record(folder);
            if (r == null || r.LastGood == null) return false;
            var g = r.LastGood;
            r.Upscaler = g.Upscaler; r.FrameGen = g.FrameGen; r.FgMulti = g.FgMulti; r.FgInput = g.FgInput; r.HudFix = g.HudFix;
            r.Latency = g.Latency; r.Stats = g.Stats; r.Overlay = g.Overlay; r.FgType = g.FgType;
            r.InUse = g.Copy();
            r.Crash = null;
            Save(r);
            Apply(r);
            Log.Write("optiscaler: settings put back in " + folder);
            return true;
        }

        public void ForgetCrash(string folder)
        {
            var r = Record(folder);
            if (r == null || r.Crash == null) return;
            r.Crash = null;
            Save(r);
        }

        // ------------------------------------------------------------------ repair

        private static readonly ConcurrentDictionary<string, KeyValuePair<DateTime, bool>> DamageCache = new ConcurrentDictionary<string, KeyValuePair<DateTime, bool>>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, string> ShaCache = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether a game update removed or replaced part of the install. Looked at every few seconds at most.</summary>
        public bool Damaged(InstallRecord r, bool fresh = false)
        {
            if (r == null) return false;
            KeyValuePair<DateTime, bool> hit;
            if (!fresh && DamageCache.TryGetValue(r.Folder, out hit) && DateTime.UtcNow - hit.Key < TimeSpan.FromSeconds(10)) return hit.Value;
            var bad = false;
            // No programs left: the game was uninstalled or is being moved, which is not something to repair.
            try { bad = Directory.Exists(r.Folder) && Directory.EnumerateFiles(r.Folder, "*.exe").Any() && r.Files.Any(f => WasReplaced(r, f)); }
            catch (Exception ex) { Log.Write("repair: could not check " + r.Folder + ": " + ex.Message); }
            DamageCache[r.Folder] = new KeyValuePair<DateTime, bool>(DateTime.UtcNow, bad);
            return bad;
        }

        /// <summary>A file that is gone, or that the game put its own version over. A file the player swapped by hand,
        /// where the game never had one, is theirs and does not count. Settings files change all the time.</summary>
        private static bool WasReplaced(InstallRecord r, PlacedFile f)
        {
            var path = Path.Combine(r.Folder, f.Path);
            if (f.Path.EndsWith(LiveLink.AsiName, StringComparison.OrdinalIgnoreCase)) return false;   // put back on its own (EnsurePlugin)
            if (f.Path.Equals("fakenvapi.ini", StringComparison.OrdinalIgnoreCase)) return false;   // written again when a setting changes
            if (!File.Exists(path)) return true;
            if (f.Path.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)) return false;
            var mayBeTheGames = f.Backup != null || f.Path.Equals(r.Proxy, StringComparison.OrdinalIgnoreCase);
            return mayBeTheGames && KnownSha(path) != f.Sha256;
        }

        private static string KnownSha(string path)
        {
            var info = new FileInfo(path);
            return ShaCache.GetOrAdd(path + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks, k => Sha(path));
        }

        /// <summary>Puts the missing files back and keeps the player's settings. The game's new files are backed up first,
        /// so removing OptiScaler later still restores them. Null when it worked, "locked" while the game runs, "download"
        /// when there is no OptiScaler on this PC to copy from, else why not.</summary>
        public string Repair(string folder, string root)
        {
            var r = Record(folder);
            if (r == null) return "OptiScaler is not installed in this game";
            var ac = AntiCheat.InFolder(root, fresh: true);
            if (ac.Count > 0) return "Not repaired: the game now has " + string.Join(", ", ac) + ", which would flag it. Remove OptiScaler instead";
            if (Loaded(Path.Combine(folder, r.Proxy)) == true) return "locked";
            var version = r.Version != null && File.Exists(Path.Combine(VersionsDir, r.Version, ".ready")) ? r.Version : Cached;
            if (version == null) return "download";
            var src = Path.Combine(VersionsDir, version);
            try
            {
                foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    var rel = file.Substring(src.Length + 1);
                    if (IsDoc(rel)) continue;
                    if (rel.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase)) rel = r.Proxy;
                    var dest = Path.Combine(folder, rel);
                    var placed = r.Files.FirstOrDefault(f => f.Path.Equals(rel, StringComparison.OrdinalIgnoreCase));
                    if (File.Exists(dest))
                    {
                        if (rel.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)) continue;
                        var sha = KnownSha(dest);
                        var ours = placed != null && sha == placed.Sha256;
                        if (ours && version == r.Version) continue;
                        if (placed != null && !ours && !WasReplaced(r, placed)) continue;   // swapped by the player
                        if (!ours)
                        {
                            var backup = Path.Combine(".optihelper-backup", rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, backup)));
                            File.Copy(dest, Path.Combine(folder, backup), true);
                            if (placed == null) r.Files.Add(placed = new PlacedFile { Path = rel });
                            placed.Backup = backup;
                        }
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(file, dest, true);
                    if (placed == null) r.Files.Add(placed = new PlacedFile { Path = rel });
                    placed.Sha256 = Sha(dest);
                    Save(r);   // after every file, so an interruption never leaves one the record does not know
                }
                // Files of an older version that this one no longer has
                if (version != r.Version) r.Files.RemoveAll(f => !File.Exists(Path.Combine(folder, f.Path)) && f.Backup == null);
                r.Version = version;
                r.Crash = null;
                PlacePlugin(r);
                Save(r);
                Apply(r);
                Scanner.IgnorePlaced(r.Files.Select(p => Path.Combine(folder, p.Path)));
                Scanner.Forget(root);
                Log.Write("optiscaler: repaired in " + folder + " with " + version);
                return Damaged(r, fresh: true) ? "Some files could not be put back. Remove OptiScaler, then install it again" : null;
            }
            catch (Exception ex)
            {
                if (Locked(ex)) return "locked";
                Log.Write("optiscaler: repair failed: " + ex);
                return "Repair failed: " + ex.Message;
            }
        }
    }
}
