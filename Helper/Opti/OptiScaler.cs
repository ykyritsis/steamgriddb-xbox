using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace LibraryManager.Opti
{
    /// <summary>
    /// OptiScaler (github.com/optiscaler/OptiScaler, GPL-3.0), installed per game. OptiHelper never ships the mod: it
    /// downloads the official release when asked, unpacks it with Windows' own tar.exe, and places it next to the
    /// game's executable with every replaced file backed up and every placed file recorded by hash, so Remove puts
    /// the game back exactly. Settings go into the game's OptiScaler.ini. Ported from Win+'s AMD NR installer.
    /// </summary>
    internal sealed partial class OptiScaler
    {
        public const string Repo = "optiscaler/OptiScaler";
        private static readonly string[] Proxies = { "dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "d3d12.dll", "wininet.dll" };
        private static readonly HttpClient Http = MakeClient();

        private readonly string _root;              // <work>\optiscaler
        public string Latest { get; private set; }
        public string Phase { get; private set; } = "";
        public double Progress { get; private set; }
        private DateTime _checkedAt = DateTime.MinValue;

        public OptiScaler(string work) { _root = Path.Combine(work, "optiscaler"); }

        private static HttpClient MakeClient()
        {
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("OptiHelper-widget");
            return c;
        }

        // ------------------------------------------------------------------ release cache

        private string VersionsDir { get { return Path.Combine(_root, "versions"); } }

        public string Cached
        {
            get
            {
                if (!Directory.Exists(VersionsDir)) return null;
                return Directory.GetDirectories(VersionsDir).Where(d => File.Exists(Path.Combine(d, ".ready")))
                    .Select(Path.GetFileName).OrderByDescending(NumbersOf).ThenByDescending(v => v, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            }
        }

        /// <summary>0.10.0 is newer than 0.9.5, which comparing the text would get wrong.</summary>
        private static Version NumbersOf(string version)
        {
            Version v;
            return Version.TryParse(Regex.Match(version, @"^\d+(\.\d+){1,3}").Value, out v) ? v : new Version(0, 0);
        }

        public bool Busy { get { return Phase == "downloading" || Phase == "unpacking"; } }

        /// <summary>Asks GitHub for the newest release (at most every 6 hours).</summary>
        public async Task<Tuple<string, string>> LatestAsync(bool force = false)
        {
            if (!force && DateTime.UtcNow - _checkedAt < TimeSpan.FromHours(6) && _latestAsset != null) return Tuple.Create(Latest, _latestAsset);
            try
            {
                var json = await Http.GetStringAsync("https://api.github.com/repos/" + Repo + "/releases/latest");
                var tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
                var url = Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+\\.7z)\"").Cast<Match>().Select(m => m.Groups[1].Value).FirstOrDefault();
                if (tag.Length == 0 || url == null) return null;
                Latest = tag.TrimStart('v');
                _latestAsset = url;
                _checkedAt = DateTime.UtcNow;
                return Tuple.Create(Latest, url);
            }
            catch (Exception ex) { Log.Write("optiscaler: release check failed: " + ex.Message); return null; }
        }
        private string _latestAsset;

        /// <summary>Downloads and unpacks the newest release. Returns a message for the player.</summary>
        public async Task<string> DownloadAsync()
        {
            if (Busy) return "A download is already running";
            var latest = await LatestAsync(true);
            if (latest == null) return "Could not reach GitHub to download OptiScaler";
            var version = latest.Item1;
            var dir = Path.Combine(VersionsDir, version);
            if (File.Exists(Path.Combine(dir, ".ready"))) return "OptiScaler " + version + " is ready";
            var archive = Path.Combine(_root, "download.7z");
            try
            {
                Directory.CreateDirectory(_root);
                Phase = "downloading"; Progress = 0;
                using (var resp = await Http.GetAsync(latest.Item2, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    var total = resp.Content.Headers.ContentLength ?? 0;
                    using (var input = await resp.Content.ReadAsStreamAsync())
                    using (var output = File.Create(archive + ".part"))
                    {
                        var buffer = new byte[1 << 20];
                        long done = 0;
                        int n;
                        while ((n = await input.ReadAsync(buffer, 0, buffer.Length)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, n);
                            done += n;
                            if (total > 0) Progress = (double)done / total;
                        }
                    }
                }
                if (File.Exists(archive)) File.Delete(archive);
                File.Move(archive + ".part", archive);

                Phase = "unpacking";
                var raw = dir + ".unpack";
                if (Directory.Exists(raw)) Directory.Delete(raw, true);
                Directory.CreateDirectory(raw);
                var tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
                var psi = new ProcessStartInfo(tar, "-xf \"" + archive + "\" -C \"" + raw + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    var err = p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    if (p.ExitCode != 0) throw new Exception("tar could not unpack it: " + err.Trim());
                }
                // Drop a single wrapping folder so OptiScaler.dll sits at the root.
                var src = raw;
                while (!File.Exists(Path.Combine(src, "OptiScaler.dll")))
                {
                    var subs = Directory.GetDirectories(src);
                    if (subs.Length != 1 || Directory.GetFiles(src).Length > 0) break;
                    src = subs[0];
                }
                if (!File.Exists(Path.Combine(src, "OptiScaler.dll"))) throw new Exception("the release has no OptiScaler.dll");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.Move(src, dir);
                if (Directory.Exists(raw)) Directory.Delete(raw, true);
                File.WriteAllText(Path.Combine(dir, ".ready"), version);
                File.Delete(archive);
                Phase = ""; Progress = 1;
                return "OptiScaler " + version + " downloaded";
            }
            catch (Exception ex)
            {
                Phase = "failed";
                Log.Write("optiscaler: download failed: " + ex);
                return "Download failed: " + ex.Message;
            }
        }

        // ------------------------------------------------------------------ per game

        private string RecordPath(string folder)
        {
            using (var sha = SHA1.Create())
            {
                var h = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(folder.ToLowerInvariant()))).Replace("-", "").Substring(0, 16);
                return Path.Combine(_root, "installs", h + ".json");
            }
        }

        /// <summary>Whether OptiScaler is in any game.</summary>
        public bool AnyInstalled
        {
            get { var dir = Path.Combine(_root, "installs"); return Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.json").Any(); }
        }

        /// <summary>The games it is in.</summary>
        public List<string> Folders()
        {
            var dir = Path.Combine(_root, "installs");
            return !Directory.Exists(dir) ? new List<string>() : Directory.GetFiles(dir, "*.json").Select(f => Json.Load<InstallRecord>(f)?.Folder).Where(f => !string.IsNullOrEmpty(f)).ToList();
        }

        public InstallRecord Record(string folder) { return folder == null ? null : Json.Load<InstallRecord>(RecordPath(folder)); }

        private void Save(InstallRecord r) { Json.Save(RecordPath(r.Folder), r); }

        private static readonly Dictionary<string, KeyValuePair<DateTime, string>> ForeignCache = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>An OptiScaler that OptiHelper did not put in this folder (another tool or a manual install): the
        /// file that gives it away, or null. Checked every few seconds at most.</summary>
        public string Foreign(string folder, bool fresh = false)
        {
            lock (ForeignCache)
            {
                KeyValuePair<DateTime, string> hit;
                if (!fresh && ForeignCache.TryGetValue(folder, out hit) && DateTime.UtcNow - hit.Key < TimeSpan.FromSeconds(5)) return hit.Value;
            }
            string found = null;
            try
            {
                if (Record(folder) == null && Directory.Exists(folder))
                {
                    foreach (var name in Proxies.Concat(new[] { "OptiScaler.dll", "nvngx.dll", "dinput8.dll", "d3d11.dll" }))
                    {
                        var path = Path.Combine(folder, name);
                        if (!File.Exists(path)) continue;
                        var v = FileVersionInfo.GetVersionInfo(path);
                        if ((v.ProductName ?? "").IndexOf("OptiScaler", StringComparison.OrdinalIgnoreCase) >= 0
                            || (v.OriginalFilename ?? "").IndexOf("OptiScaler", StringComparison.OrdinalIgnoreCase) >= 0) { found = name; break; }
                    }
                    if (found == null && File.Exists(Path.Combine(folder, "OptiScaler.ini"))) found = "OptiScaler.ini";
                }
            }
            catch { }
            lock (ForeignCache) ForeignCache[folder] = new KeyValuePair<DateTime, string>(DateTime.UtcNow, found);
            return found;
        }

        /// <summary>Places the cached release next to the game's executable. Null when it worked, else why not.</summary>
        public string Install(string folder, string root, string upscaler, string frameGen, string stats)
        {
            if (Record(folder) != null) return "OptiScaler is already installed in this game";
            var other = Foreign(folder, fresh: true);
            if (other != null) return "This game already has OptiScaler from another tool (" + other + "). Remove that first: two copies crash the game";
            var version = Cached;
            if (version == null) return "OptiScaler is not downloaded yet";
            var ac = AntiCheat.InFolder(root, fresh: true);
            if (ac.Count > 0) return "Not installed: " + string.Join(", ", ac) + " would flag it";
            if (!Scanner.Upscalers(root).Any(t => t == "DLSS" || t == "XeSS" || t.StartsWith("FSR"))) return "This game has no DLSS, FSR or XeSS for OptiScaler to use";
            var src = Path.Combine(VersionsDir, version);
            var proxy = Proxies.FirstOrDefault(p => !File.Exists(Path.Combine(folder, p))) ?? "dxgi.dll";
            var backupRoot = Path.Combine(folder, ".optihelper-backup");
            var placed = new List<PlacedFile>();
            try
            {
                foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    var rel = file.Substring(src.Length + 1);
                    if (IsDoc(rel)) continue;
                    if (rel.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase)) rel = proxy;
                    var dest = Path.Combine(folder, rel);
                    string backup = null;
                    if (File.Exists(dest))
                    {
                        backup = Path.Combine(".optihelper-backup", rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, backup)));
                        File.Copy(dest, Path.Combine(folder, backup), true);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(file, dest, true);
                    placed.Add(new PlacedFile { Path = rel, Sha256 = Sha(dest), Backup = backup });
                }
                var record = new InstallRecord { Folder = folder, Version = version, Proxy = proxy, Files = placed, Installed = Json.Now(), Upscaler = upscaler ?? "auto", FrameGen = frameGen ?? "off", Stats = stats ?? "off", Changed = Json.Now(), Watched = true };
                PlacePlugin(record);
                Save(record);
                Apply(record);
                Scanner.IgnorePlaced(placed.Select(p => Path.Combine(folder, p.Path)));
                Scanner.Forget(root);
                Log.Write("optiscaler: installed " + version + " as " + proxy + " in " + folder);
                return null;
            }
            catch (Exception ex)
            {
                Undo(folder, placed);
                if (Locked(ex)) return "locked";
                Log.Write("optiscaler: install failed: " + ex);
                return "Install failed and was rolled back: " + ex.Message;
            }
        }

        /// <summary>Takes OptiScaler out again. Null when it worked, "locked" while the game holds the files, else why not.</summary>
        public string Remove(string folder, string root)
        {
            var record = Record(folder);
            if (record == null) return "OptiScaler is not installed in this game";
            var proxy = Path.Combine(folder, record.Proxy);
            if (Loaded(proxy) == true) return "locked";
            var kept = Undo(folder, record.Files);
            try { File.Delete(RecordPath(folder)); } catch { }
            Scanner.Forget(root);
            Log.Write("optiscaler: removed from " + folder + (kept > 0 ? " (" + kept + " changed files left)" : ""));
            return kept == 0 ? null : kept + " file(s) you changed since were left in place";
        }

        /// <summary>Saves the player's choices to the ini (for the next launch) and, when the live plugin is running in
        /// the game, applies them right now. Returns "live", "restart" (needs a restart to take effect) or "saved".</summary>
        public string SetChoices(string folder, string upscaler, string frameGen, string stats, string overlay, string latency, string fgInput, string hudFix, int fgMulti, bool running)
        {
            var r = Record(folder);
            if (r == null) return "saved";
            var before = Chosen(r);
            var oldUp = r.Upscaler; var oldFg = r.FrameGen; var oldStats = r.Stats; var oldOverlay = r.Overlay;
            if (overlay != null) r.Overlay = overlay;
            if (latency != null)
            {
                r.Latency = latency;
                // Off Intel cards XeLL only lowers latency together with XeSS frame generation, so they go on together.
                if (latency == "xell" && Scanner.Gpu() != "intel" && r.FrameGen != "xefg") frameGen = "xefg";
            }
            var oldMulti = r.FgMulti;
            if (fgMulti >= 2 && fgMulti <= 4) r.FgMulti = fgMulti;
            if (fgInput != null) r.FgInput = fgInput;
            if (hudFix != null) r.HudFix = hudFix;
            if (upscaler != null) r.Upscaler = upscaler;
            if (frameGen != null) r.FrameGen = frameGen;
            if (stats != null) r.Stats = stats;
            if (frameGen != null && frameGen != "off") r.FgType = frameGen;
            PlacePlugin(r);   // a running game picks it up on its next launch
            var live = running ? LiveLink.Status(folder) : null;
            var cmds = new List<string>();
            if (r.InUse == null) r.InUse = before;
            var used = r.InUse;
            if (LiveLink.Ready(live))
            {
                if (upscaler != null && upscaler != oldUp)
                {
                    var code = Backend(upscaler, LiveLink.Api(live));
                    if (code != null && LiveLink.CanSwitchUpscaler(live))   // "auto" is decided at launch
                    {
                        used.Upscaler = upscaler;
                        var major = FfxMajor(upscaler);
                        if (major != null)
                        {
                            if (major == "4") cmds.Add("set Fsr4ForceEnableInt8 i32 " + (upscaler == "fsr4lite" ? "3" : "0"));
                            var idx = LiveLink.FfxIndex(live, major);
                            if (idx < 0) idx = major == "4" ? 0 : major == "3" ? 1 : 2; // 0.9.5 order: FSR4, 3.1.5, 2.3.4
                            if (idx >= 0) cmds.Add("ffxupscaler " + idx);
                        }
                        cmds.Add("backend " + code);
                    }
                }
                if (frameGen != null && frameGen != oldFg)
                {
                    // Frame generation can be switched on and off live, but its kind (FSR or XeSS) is picked at launch.
                    var launchedWith = r.LaunchFg ?? "off";
                    if (frameGen == "off") { cmds.Add("set FGEnabled bool 0"); used.FrameGen = "off"; }
                    else if (launchedWith == frameGen) { cmds.Add("set FGEnabled bool 1"); used.FrameGen = frameGen; }
                }
                if (stats != null && stats != oldStats)
                {
                    cmds.Add("set ShowFps bool " + (stats == "off" ? "0" : "1"));
                    if (stats != "off") cmds.Add("set FpsOverlayType i32 " + StatsType(stats));
                    used.Stats = stats;
                }
                if (overlay != null && overlay != oldOverlay) { cmds.Add("set FpsScale f32 " + overlay); used.Overlay = overlay; }
                if (r.FgMulti != oldMulti) { cmds.Add("set FGXeFGInterpolationCount i32 " + (r.FgMulti - 1)); used.FgMulti = r.FgMulti; }
                if (cmds.Count > 0) { r.LiveSeq = LiveLink.Send(folder, cmds); r.LiveChanged = Json.Now(); }
            }
            // The latency method changes live: fakenvapi re-reads its ini (written by Apply below).
            if (running && latency != null && File.Exists(Path.Combine(folder, "fakenvapi.log"))) { used.Latency = latency; r.LiveChanged = Json.Now(); }
            // The frame gen input and the HUD fix stay as they were: OptiScaler reads them when the game starts.
            Save(r);
            Apply(r);
            if (!running) return "saved";
            var waiting = NeedsRestart(r, Scanner.Gpu());
            var waits = upscaler != null && waiting.Contains("upscaler") || frameGen != null && waiting.Contains("frameGen") || fgMulti > 0 && waiting.Contains("fgMulti")
                || fgInput != null && waiting.Contains("fgInput") || hudFix != null && waiting.Contains("hudFix") || latency != null && waiting.Contains("latency")
                || stats != null && waiting.Contains("stats") || overlay != null && waiting.Contains("overlay");
            return waits ? "restart" : "live";
        }

        private static UsedSettings Chosen(InstallRecord r)
        {
            return new UsedSettings { Upscaler = r.Upscaler, FrameGen = r.FrameGen, FgMulti = r.FgMulti, FgInput = r.FgInput, HudFix = r.HudFix, Latency = r.Latency, Stats = r.Stats, Overlay = r.Overlay, FgType = r.FgType };
        }

        /// <summary>
        /// The chosen settings the running game has not got. Putting a setting back takes it off this list again, and
        /// frame generation's own settings only count while frame generation is on.
        /// </summary>
        public static List<string> NeedsRestart(InstallRecord r, string gpu)
        {
            return r == null || r.InUse == null ? new List<string>() : Differences(Chosen(r), r.InUse, gpu);
        }

        /// <summary>Brings an install made by an older OptiHelper up to date (live plugin, ini values). Game closed only.</summary>
        public void Refresh(InstallRecord r)
        {
            if (r == null) return;
            if (r.Upscaler == "ffx") r.Upscaler = "fsr31";
            PlacePlugin(r);
            Save(r);
            Apply(r);
        }

        /// <summary>Marks what the game was started with (frame generation kind), once per launch.</summary>
        public void NoteLaunch(InstallRecord r, DateTime started)
        {
            var ms = new DateTimeOffset(started).ToUnixTimeMilliseconds();
            if (r == null || r.LaunchedAt == ms) return;
            // An install from before crashes were watched: what it last ran with is taken to work.
            if (!r.Watched) { r.Watched = true; if (r.LastGood == null && r.LaunchedAt > 0) r.LastGood = (r.InUse ?? Chosen(r)).Copy(); }
            r.LaunchedAt = ms;
            r.Crash = null;
            r.LaunchFg = r.FrameGen ?? "off";
            r.InUse = Chosen(r);
            Save(r);
        }

        /// <summary>
        /// "active" (running with the chosen settings), "applying" (a live change is on its way), "restart" (a change
        /// needs the game restarted), "notloaded" (installed after the game started) or "" when the game is closed.
        /// </summary>
        public string Live(InstallRecord r, bool running, DateTime started)
        {
            if (r == null) return "";
            if (!running) return "";
            var loaded = Loaded(Path.Combine(r.Folder, r.Proxy));
            if (loaded == false) return "notloaded";
            var startedMs = new DateTimeOffset(started).ToUnixTimeMilliseconds();
            if (r.LaunchedAt == startedMs && NeedsRestart(r, Scanner.Gpu()).Count > 0) return "restart";
            var live = LiveLink.Status(r.Folder);
            if (r.LiveSeq > startedMs && LiveLink.Ready(live) && LiveLink.Applied(live) < r.LiveSeq) return "applying";
            return "active";
        }

        /// <summary>A number the live plugin reports (fps, presented_ms), or 0 when it is not there.</summary>
        public static double LiveNumber(string folder, string key)
        {
            var live = LiveLink.Status(folder);
            if (!LiveLink.Ready(live)) return 0;
            double v;
            return double.TryParse(LiveLink.Get(live, key), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        /// <summary>True when the upscaler the player chose is not the one the game is running with yet.</summary>
        public static bool LiveUpscalerPending(string folder, string chosen)
        {
            var live = LiveLink.Status(folder);
            if (!LiveLink.Ready(live) || string.IsNullOrEmpty(chosen) || chosen == "auto") return false;
            var api = LiveLink.Api(live);
            var want = Backend(chosen, api);
            var now = LiveLink.Get(live, api == "dx11" ? "dx11_upscaler" : api == "vulkan" ? "vulkan_upscaler" : "dx12_upscaler");
            return want != null && now.Length > 0 && now != want;
        }

        /// <summary>The stats overlay as the game reports it right now (off, fps, simple, detailed, latency), or null when unknown.</summary>
        public static string LiveStats(string folder)
        {
            var live = LiveLink.Status(folder);
            if (!LiveLink.Ready(live)) return null;
            if (LiveLink.Get(live, "show_fps") == "0") return "off";
            switch (LiveLink.Get(live, "fps_overlay"))
            {
                case "0": return "fps";
                case "1": return "simple";
                case "2": case "3": case "4": case "5": return "detailed";
                case "6": return "latency";
                default: return null;
            }
        }

        /// <summary>Whether the live plugin answered from inside the running game.</summary>
        public static bool LiveConnected(string folder) { return LiveLink.Ready(LiveLink.Status(folder)); }

        /// <summary>The upscaler id OptiScaler uses for a choice, per graphics API, or null for "auto".</summary>
        private static string Backend(string choice, string api)
        {
            switch (choice)
            {
                case "fsr4": case "fsr4lite": return api == "dx11" ? "fsr31_12" : "fsr31";
                case "fsr31": case "fsr2": case "ffx": return "fsr31";
                case "fsr22": return "fsr22";
                case "xess": return api == "dx11" ? "xess_12" : "xess";
                case "dlss": return "dlss";
                default: return null;
            }
        }

        /// <summary>FSR 4, 3.1 and 2.3 all run through OptiScaler's FFX upscaler, picked by version.</summary>
        private static string FfxMajor(string choice)
        {
            switch (choice) { case "fsr4": case "fsr4lite": return "4"; case "fsr31": case "ffx": return "3"; case "fsr2": return "2"; default: return null; }
        }

        private static string StatsType(string stats) { return stats == "simple" ? "1" : stats == "fps" ? "0" : stats == "latency" ? "6" : "2"; }

        /// <summary>Puts the live plugin in the game's plugins folder. Safe while the game runs: OptiScaler only loads
        /// plugins when the game starts, so a running game picks it up on its next launch.</summary>
        public void PlacePlugin(InstallRecord r)
        {
            var src = LiveLink.Source;
            if (src == null) return;
            var rel = Path.Combine("plugins", LiveLink.AsiName);
            var dest = Path.Combine(r.Folder, rel);
            try
            {
                var existing = r.Files.FirstOrDefault(f => f.Path.Equals(rel, StringComparison.OrdinalIgnoreCase));
                var want = Sha(src);
                if (existing != null && File.Exists(dest) && Sha(dest) == want) return;
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(src, dest, true);
                if (existing != null) existing.Sha256 = want;
                else r.Files.Add(new PlacedFile { Path = rel, Sha256 = want, Backup = null });
                Save(r);
                Log.Write("optiscaler: live plugin placed in " + r.Folder);
            }
            catch (Exception ex) { Log.Write("optiscaler: live plugin not placed: " + ex.Message); }
        }

        /// <summary>
        /// True when a process has the DLL loaded (Windows refuses to let anyone write a loaded DLL, so a write-open that
        /// fails with a sharing violation means the game loaded it), false when not, null when this cannot tell.
        /// </summary>
        public static bool? Loaded(string path)
        {
            if (!File.Exists(path)) return false;
            try { using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) return false; }
            catch (IOException ex) { return Locked(ex) ? (bool?)true : false; }
            catch (UnauthorizedAccessException) { return null; }
            catch { return false; }
        }

        private static bool Locked(Exception ex)
        {
            var io = ex as IOException;
            if (io == null) return false;
            var code = io.HResult & 0xFFFF;
            return code == 32 || code == 33;   // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
        }

        private static bool IsDoc(string rel)
        {
            var n = Path.GetFileName(rel).ToLowerInvariant();
            var top = rel.Split('\\')[0].ToLowerInvariant();
            return n.EndsWith(".md") || n.EndsWith(".txt") && (n.StartsWith("license") || n.StartsWith("readme")) || n.EndsWith(".bat") || n.EndsWith(".sh")
                   || top == "licenses" || n == ".ready";
        }

        private static string Sha(string path)
        {
            using (var s = File.OpenRead(path))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "");
        }

        /// <summary>Deletes placed files and restores backups. Returns how many were left because they changed since.</summary>
        private static int Undo(string folder, List<PlacedFile> files)
        {
            var kept = 0;
            for (var i = files.Count - 1; i >= 0; i--)
            {
                var f = files[i];
                var path = Path.Combine(folder, f.Path);
                try
                {
                    // These settings files are ours to rewrite; anything else that changed since install is left alone.
                    var ours = !File.Exists(path) || f.Path.Equals("OptiScaler.ini", StringComparison.OrdinalIgnoreCase) || f.Path.Equals("fakenvapi.ini", StringComparison.OrdinalIgnoreCase) || Sha(path) == f.Sha256;
                    if (!ours) { kept++; continue; }
                    if (File.Exists(path)) File.Delete(path);
                    if (f.Backup != null && File.Exists(Path.Combine(folder, f.Backup))) File.Move(Path.Combine(folder, f.Backup), path);
                }
                catch { kept++; }
            }
            var backup = Path.Combine(folder, ".optihelper-backup");
            try { if (Directory.Exists(backup) && !Directory.EnumerateFiles(backup, "*", SearchOption.AllDirectories).Any()) Directory.Delete(backup, true); } catch { }
            // Empty folders the release brought (D3D12_Optiscaler and the like)
            foreach (var d in files.Select(f => Path.GetDirectoryName(Path.Combine(folder, f.Path))).Distinct().OrderByDescending(d => d.Length))
                try { if (!d.Equals(folder, StringComparison.OrdinalIgnoreCase) && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            return kept;
        }

        /// <summary>The latency choice in today's terms: older versions offered "reflexon", the best method forced on.</summary>
        public static string LatencyOf(InstallRecord r, string gpu) { return LatencyOf(r.Latency, r.FrameGen, gpu); }

        private static string LatencyOf(string latency, string frameGen, string gpu)
        {
            var l = latency ?? "game";
            if (l == "reflexon") l = gpu == "intel" ? "xell" : "antilag2";
            // XeSS frame generation brings XeLL with it, whatever was chosen before.
            return frameGen == "xefg" ? "xell" : l == "xell" && gpu != "intel" ? "antilag2" : l;
        }

        /// <summary>
        /// Writes the latency choice to fakenvapi.ini next to the game. fakenvapi watches that file, so this also works
        /// while the game runs. It reads whole numbers only: force_reflex 0 = the game decides, 1 = off, 2 = on;
        /// force_latencyflex 1 = LatencyFlex, 0 = the best the card has (Anti-Lag 2 on AMD, XeLL on Intel Arc).
        /// </summary>
        private void ApplyLatency(InstallRecord r)
        {
            var l = r.Latency ?? "game";
            try
            {
                var path = Path.Combine(r.Folder, "fakenvapi.ini");
                if (!File.Exists(path))
                {
                    File.WriteAllText(path, "[fakenvapi]" + Environment.NewLine);
                    // Recorded, so that removing OptiScaler takes it along
                    if (!r.Files.Any(f => f.Path.Equals("fakenvapi.ini", StringComparison.OrdinalIgnoreCase)))
                    {
                        r.Files.Add(new PlacedFile { Path = "fakenvapi.ini", Sha256 = Sha(path) });
                        Save(r);
                    }
                }
                var ini = new Ini(path);
                ini.Set("fakenvapi", "force_reflex", l == "reflexoff" && r.FrameGen != "xefg" ? "1" : l == "game" ? "0" : "2");
                ini.Set("fakenvapi", "force_latencyflex", l == "latencyflex" ? "1" : "0");
                ini.Set("fakenvapi", "latencyflex_mode", "0");
                ini.Save();
            }
            catch (Exception ex) { Log.Write("optiscaler: latency setting not written: " + ex.Message); }
        }

        /// <summary>The highest multiplier XeSS frame generation offered on this card (0 until a game has reported it).</summary>
        public int MultiMax(InstallRecord r, bool running)
        {
            if (running)
            {
                // The plugin reports generated frames per rendered one, and 1 until XeSS frame generation has started.
                var max = (int)LiveNumber(r.Folder, "xefg_max") + 1;
                if (max > 2 && max != r.FgMultiMax) { r.FgMultiMax = max; Save(r); }
            }
            return r.FgMultiMax;
        }

        /// <summary>Writes the player's choices into the game's OptiScaler.ini (keys from OptiScaler's own documented ini).</summary>
        private void Apply(InstallRecord r)
        {
            var path = Path.Combine(r.Folder, "OptiScaler.ini");
            if (!File.Exists(path)) return;
            var ini = new Ini(path);
            var up = r.Upscaler ?? "auto";
            // Values from OptiScaler 0.9.5's ini: fsr31 carries FSR 4 too, picked by [FSR] UpscalerIndex (0 = FSR 4, 1 = FSR 3.1).
            ini.Set("Upscalers", "Dx12Upscaler", Backend(up, "dx12") ?? "auto");
            ini.Set("Upscalers", "Dx11Upscaler", Backend(up, "dx11") ?? "auto");
            ini.Set("Upscalers", "VulkanUpscaler", Backend(up, "vulkan") ?? "auto");
            // 0 = FSR 4.1.2, 1 = FSR 3.1.5, 2 = FSR 2.3.4; Fsr4ForceEnableInt8 3 = the INT8 Lite model.
            var major = FfxMajor(up);
            ini.Set("FSR", "UpscalerIndex", major == "4" ? "0" : major == "3" ? "1" : major == "2" ? "2" : "auto");
            ini.Set("FSR", "Fsr4Update", major == "4" ? "true" : "auto");
            ini.Set("FSR", "Fsr4ForceEnableInt8", up == "fsr4lite" ? "3" : "auto");
            var fg = r.FrameGen ?? "off";
            // A game with its own XeSS frame gen cannot take a second one: fall back to FSR frame gen.
            if (fg == "xefg" && File.Exists(Path.Combine(r.Folder, "libxess_fg.dll")) && !r.Files.Any(f => f.Path.Equals("libxess_fg.dll", StringComparison.OrdinalIgnoreCase))) fg = "fsrfg";
            // Once the player has used frame generation in this game, keep its kind set so it can be switched off and
            // on live; a game that never had it keeps OptiScaler's frame generation out entirely.
            var kind = fg != "off" ? fg : r.FgType;
            ini.Set("FrameGen", "Enabled", fg == "off" ? "false" : "true");
            ini.Set("FrameGen", "FGOutput", kind ?? "nofg");
            // FG input: OptiFG (upscaler) works in any game and needs the HUD fix; dlssg / fsrfg read the game's own frame gen.
            var input = r.FgInput == "dlssg" || r.FgInput == "fsrfg" ? r.FgInput : "upscaler";
            if (kind != null) ini.Set("FrameGen", "FGInput", input);
            ini.Set("OptiFG", "HUDFix", r.HudFix == "off" ? "false" : "true");
            // Stats overlay (OptiScaler's own): 0 just FPS, 1 simple, 2 detailed with the upscaler and its ratio.
            var stats = r.Stats ?? "off";
            ini.Set("Menu", "ShowFps", stats == "off" ? "false" : "true");
            if (stats != "off") ini.Set("Menu", "FpsOverlayType", StatsType(stats));
            // The live plugin
            ini.Set("Plugins", "LoadAsiPlugins", "true");
            ini.Set("Menu", "FpsScale", r.Overlay ?? "2");
            ApplyLatency(r);
            // Frames shown per rendered one: XeSS frame gen only, and more than 2x on Intel Arc only (OptiScaler caps it).
            ini.Set("XeFG", "InterpolationCount", r.FgMulti > 2 ? (r.FgMulti - 1).ToString() : "auto");
            ini.Set("Plugins", "Path", Path.Combine(r.Folder, "plugins"));
            ini.Save();
        }
    }

    /// <summary>Minimal ini editor that keeps every comment and line it does not touch.</summary>
    internal sealed class Ini
    {
        private readonly string _path;
        private readonly List<string> _lines;

        public Ini(string path) { _path = path; _lines = File.ReadAllLines(path).ToList(); }

        public void Set(string section, string key, string value)
        {
            int start, end;
            Section(section, out start, out end);
            if (start < 0)
            {
                _lines.Add("");
                _lines.Add("[" + section + "]");
                _lines.Add(key + "=" + value);
                return;
            }
            for (var i = start + 1; i < end; i++)
            {
                var t = _lines[i].TrimStart();
                if (t.StartsWith(";") || t.StartsWith("#")) continue;
                var eq = t.IndexOf('=');
                if (eq > 0 && t.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { _lines[i] = key + "=" + value; return; }
            }
            _lines.Insert(end, key + "=" + value);
        }

        private void Section(string name, out int start, out int end)
        {
            start = -1; end = _lines.Count;
            for (var i = 0; i < _lines.Count; i++)
            {
                var t = _lines[i].Trim();
                if (!t.StartsWith("[") || !t.EndsWith("]")) continue;
                if (start >= 0) { end = i; return; }
                if (t.Substring(1, t.Length - 2).Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) start = i;
            }
        }

        public void Save() { File.WriteAllLines(_path, _lines); }
    }
}
