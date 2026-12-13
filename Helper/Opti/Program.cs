using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OptiHelper.Companion
{
    /// <summary>
    /// OptiHelper's full-trust companion. The widget runs in Game Bar's sandbox and may not touch other programs'
    /// windows or game folders, so it starts this program and talks to it through files in its LocalState\Companion
    /// folder: it drops req-*.json requests there, and this program answers by rewriting state.json every second.
    ///
    /// It keeps running in the background so borderless can be re-applied whenever a chosen game opens. It never opens
    /// a game's memory, never injects into or hooks a game, and never places files in a game with anti-cheat.
    /// </summary>
    internal static class Program
    {
        public static string Work;
        private static Settings _settings;
        private static OptiScaler _opti;
        private static Tracked _game;
        private static CrashWatch _crashes;
        private static string _message;
        private static long _messageId;
        private static string _pending;                     // "install" or "remove", waiting for the game to close
        private static string _pendingUpscaler, _pendingFrameGen, _pendingStats;
        private static IntPtr _inFrontHwnd;                 // the game window last seen in front, and since when
        private static DateTime _inFrontSince;
        private static List<LibraryGame> _library = new List<LibraryGame>();
        private static volatile bool _scanning;
        private static string _losslessIcon;
        private static readonly ConcurrentDictionary<string, Tuple<string, string, string>> _artCache = new ConcurrentDictionary<string, Tuple<string, string, string>>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _pluginChecked = new HashSet<string>(); // installs whose live plugin was checked this run
        private static readonly HashSet<string> _refreshed = new HashSet<string>();   // installs brought up to date this run
        private static string _gpu;
        private static string _gpuName;
        private static readonly Dictionary<IntPtr, DateTime> _borderlessDone = new Dictionary<IntPtr, DateTime>();
        private static readonly object Gate = new object();      // message and state snapshot only: never held for slow work
        private static readonly object OpGate = new object();    // one OptiScaler install or removal at a time
        private static volatile string _busy;                    // "install" or "remove" while files are copied
        private static string _lastStateJson;                    // the last state written, for the backup heartbeat
        private static DateTime _lastWrite = DateTime.MinValue;

        [STAThread]
        internal static int Start(string[] args)
        {
            // "--dir <folder>" runs outside the package for testing; Windows adds its own arguments when the widget starts it.
            var dirAt = Array.FindIndex(args, a => a.Equals("--dir", StringComparison.OrdinalIgnoreCase));
            Work = dirAt >= 0 && dirAt + 1 < args.Length ? args[dirAt + 1] : PackageWorkFolder();
            if (Work == null) return 2;
            Directory.CreateDirectory(Work);
            Log.Init(Path.Combine(Work, "companion.log"));

            if (args.Length > 0 && args[0] == "scan") return Cli.Scan(args.Skip(1).FirstOrDefault(a => !a.StartsWith("--")));

            bool created;
            using (var single = new Mutex(true, "Local\\LibraryManagerOpti" + (Work.Contains("LibraryManager.Test") ? "Test" : ""), out created))
            {
                if (!created) return 0;   // already running: the widget just reads its state
                Log.Write("companion " + Version + " started in " + Work);
                ImportStandalone();
                _settings = Json.Load<Settings>(Path.Combine(Work, "settings.json")) ?? new Settings();
                _opti = new OptiScaler(Work);
                _crashes = new CrashWatch(_opti);
                _gpu = Scanner.Gpu();
                _gpuName = Scanner.GpuName();
                new Thread(Heartbeat) { IsBackground = true, Name = "heartbeat" }.Start();
                _library = Json.Load<List<LibraryGame>>(Path.Combine(Work, "library.json")) ?? new List<LibraryGame>();
                Loop();
            }
            return 0;
        }

        /// <summary>First run only: takes over what the separate OptiHelper widget remembered (which games it put
        /// OptiScaler in, the OptiScaler it downloaded, per-game choices), so those games can still be changed and restored.</summary>
        private static void ImportStandalone()
        {
            try
            {
                if (Directory.Exists(Path.Combine(Work, "optiscaler")) || PackageWorkFolder() == null) return;
                var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
                var from = Directory.GetDirectories(packages, "OptiHelper*").Select(d => Path.Combine(d, @"LocalState\Companion"))
                    .FirstOrDefault(d => Directory.Exists(Path.Combine(d, @"optiscaler\installs")));
                if (from == null) return;
                foreach (var f in Directory.GetFiles(Path.Combine(from, "optiscaler"), "*", SearchOption.AllDirectories))
                {
                    var dest = Path.Combine(Work, f.Substring(from.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(f, dest, true);
                }
                var settings = Path.Combine(from, "settings.json");
                if (File.Exists(settings)) File.Copy(settings, Path.Combine(Work, "settings.json"), false);
                Log.Write("took over the separate OptiHelper widget's games from " + from);
            }
            catch (Exception ex) { Log.Write("import: " + ex.Message); }
        }

        public static string Version { get { return typeof(Program).Assembly.GetName().Version.ToString(3); } }

        private static string PackageWorkFolder()
        {
            var length = 0;
            Native.GetCurrentPackageFamilyName(ref length, null);
            if (length == 0) return null;
            var sb = new StringBuilder(length);
            if (Native.GetCurrentPackageFamilyName(ref length, sb) != 0) return null;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", sb.ToString(), "LocalState", "Companion");
        }

        private static readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private static readonly ManualResetEvent _watchedNow = new ManualResetEvent(false);
        private static readonly TimeSpan Linger = TimeSpan.FromSeconds(60);   // how long to stay after the tab closed, with nothing to do

        private static void Loop()
        {
            var lastState = "";
            var lastBeat = DateTime.MinValue;
            var lastWatched = DateTime.UtcNow;
            var errors = 0;
            Rest.Start(Work, _wake);
            FindRunning();
            while (true)
            {
                var wait = 1000;
                try
                {
                    var watched = Rest.Watched();
                    if (watched) { lastWatched = DateTime.UtcNow; Rest.Quiet(false); _watchedNow.Set(); } else _watchedNow.Reset();
                    Track();
                    foreach (var req in TakeRequests())
                    {
                        if (req.Cmd == "quit") { Log.Write("quit requested"); return; }
                        Handle(req);
                    }
                    FinishPending();
                    if (watched)
                    {
                        var built = BuildState(0);
                        var state = Json.Write(built);
                        // Rewrite on change, and at least every 2 s as the heartbeat.
                        if (state != lastState || DateTime.UtcNow - lastBeat > TimeSpan.FromSeconds(2))
                        {
                            built.Beat = Json.Now();
                            WriteState(built);
                            lastState = state;
                            lastBeat = DateTime.UtcNow;
                        }
                        wait = 400;   // requests and changes of the front window do not wait for this
                    }
                    else
                    {
                        wait = Unwatched();
                        var working = _busy != null || _scanning || _pending != null || _opti.Busy;
                        var rested = DateTime.UtcNow - lastWatched;
                        if (!working && rested > Linger && !Needed()) { Log.Write("nothing to look after, stopping"); return; }
                        if (!working && rested > TimeSpan.FromSeconds(5)) Rest.Quiet(true);
                        else wait = Math.Min(wait, 1000);
                        if (rested < Linger) wait = Math.Min(wait, 10000);
                    }
                    Borderless.Prune();
                }
                catch (Exception ex)
                {
                    if (errors++ < 20) Log.Write("loop: " + ex);
                }
                _wake.WaitOne(wait);
            }
        }

        private static DateTime _frontChanged;   // when another window last came to the front
        private static IntPtr _front;

        /// <summary>What a game needs while nobody looks at the tab. Returns how long nothing else is due, in milliseconds.</summary>
        private static int Unwatched()
        {
            var front = Native.GetForegroundWindow();
            if (front != _front) { _front = front; _frontChanged = DateTime.UtcNow; }
            // A game's window is often small or untitled at first, so a new one gets a few more looks.
            var wait = !Rest.Reports || DateTime.UtcNow - _frontChanged < TimeSpan.FromSeconds(10) ? 1000 : 60000;
            var g = _game;
            if (g == null) return wait;
            var running = Games.Alive(g.Pid);
            var folder = Path.GetDirectoryName(g.Exe);
            var record = _opti.Record(folder);
            if (record != null && running)
            {
                Scanner.IgnorePlaced(record.Files.Select(f => Path.Combine(folder, f.Path)));
                EnsurePlugin(folder, record);
                _opti.NoteLaunch(record, g.Started);
                double a, b, c;
                StatsFor(folder, true, out a, out b, out c);   // the average and 1% low cover the whole session
                wait = Math.Min(wait, 3000);
            }
            var crashed = _crashes.Tick(g, record);
            if (crashed != null) Say(crashed);
            if (!running) return wait;
            var inFront = Native.GetForegroundWindow() == g.Hwnd;
            if (inFront && WantsBorderless(g.Exe)) wait = Math.Min(wait, 1000);   // a game can draw its border again at any time
            if (inFront && Lossless.Waits((int)g.Pid, g.Exe)) wait = Math.Min(wait, 1000);
            return wait;
        }

        /// <summary>Whether something the player set up has to happen without the widget open.</summary>
        private static bool Needed()
        {
            return _settings.Borderless.Count > 0 || _opti.AnyInstalled || Lossless.AnyAuto();
        }

        /// <summary>The helper can be started in the middle of a game, with Game Bar in front: looks for it behind that.</summary>
        private static void FindRunning()
        {
            try
            {
                _game = Games.Behind(exe => exe.IndexOf("\\steamapps\\common\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    _library.Any(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)) || XboxLibrary.For(exe, Games.RootOf(exe)) != null);
                if (_game != null) { Log.Write("game: " + _game.Name + " (" + _game.Exe + "), already running"); Lossless.Warm(_game.Exe); }
            }
            catch (Exception ex) { Log.Write("looking for a running game: " + ex.Message); }
        }

        /// <summary>Finds every game OptiScaler could go into, in the background.</summary>
        private static void ScanLibrary()
        {
            if (_scanning) return;
            _scanning = true;
            Task.Run(() =>
            {
                try
                {
                    var list = Library.Scan(_opti);
                    foreach (var lg in list.Where(x => x.Installed))
                    {
                        var dir = Path.GetDirectoryName(lg.Exe);
                        var rec = _opti.Record(dir);
                        EnsurePlugin(dir, rec);
                    }
                    _library = list;
                    _artCache.Clear();   // covers may have changed on the Library tab
                    Json.Save(Path.Combine(Work, "library.json"), list);
                    Library.PruneArt(list);
                    _losslessIcon = Library.LosslessIcon();
                    Log.Write("library: " + list.Count + " games OptiScaler can go into");
                }
                catch (Exception ex) { Log.Write("library: scan failed: " + ex.Message); }
                finally { _scanning = false; }
            });
        }

        /// <summary>Marks a library game installed or not after OptiHelper changed it.</summary>
        private static void UpdateLibrary(string exe)
        {
            var folder = Path.GetDirectoryName(exe);
            foreach (var g in _library.Where(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)))
            {
                g.Installed = _opti.Record(folder) != null;
                g.Other = g.Installed ? null : _opti.Foreign(folder, fresh: true);
                g.Damaged = _opti.Damaged(_opti.Record(folder), fresh: true);
            }
        }

        private static void WriteState(State s)
        {
            lock (Gate)
            {
                // Serialized once: the same text is written to state.json and kept for the heartbeat.
                var text = Json.Write(s);
                Json.SaveText(Path.Combine(Work, "state.json"), text);
                _lastStateJson = text;
                _lastWrite = DateTime.UtcNow;
            }
        }

        /// <summary>Keeps the heartbeat going if the main loop is held up (a slow disk, a big first scan), so the
        /// widget never thinks the companion died and starts another one.</summary>
        private static void Heartbeat()
        {
            while (true)
            {
                _watchedNow.WaitOne();   // nobody reads it otherwise
                Thread.Sleep(1000);
                try
                {
                    State s = null;
                    lock (Gate)
                        if (_lastStateJson != null && DateTime.UtcNow - _lastWrite > TimeSpan.FromSeconds(2.5))
                            s = Json.Read<State>(_lastStateJson);
                    if (s == null) continue;
                    s.Beat = Json.Now();
                    lock (Gate) { s.Message = _message; s.MessageId = _messageId; }
                    if (s.Game != null) s.Game.Busy = _busy ?? "";
                    WriteState(s);
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------ the game

        private static void Track()
        {
            var fg = Games.Foreground(_game);
            if (fg != null)
            {
                if (_game == null || _game.Pid != fg.Pid || _game.Hwnd != fg.Hwnd)
                {
                    if (_game == null || !_game.Exe.Equals(fg.Exe, StringComparison.OrdinalIgnoreCase)) Log.Write("game: " + fg.Name + " (" + fg.Exe + ")");
                    _game = fg;
                    Lossless.Warm(fg.Exe);   // silent start in the tray before the game is in front
                }
                // Lossless Scaling: start it in the game if Auto Scale did not (see Lossless.Kick).
                if (Native.GetForegroundWindow() == fg.Hwnd)
                {
                    if (_inFrontHwnd != fg.Hwnd) { _inFrontHwnd = fg.Hwnd; _inFrontSince = DateTime.UtcNow; }
                    Lossless.Kick((int)fg.Pid, fg.Hwnd, fg.Exe, DateTime.UtcNow - _inFrontSince);
                }
                else _inFrontHwnd = IntPtr.Zero;
                // Borderless is the player's choice per game: put it back whenever the game (re)draws its border.
                if (WantsBorderless(fg.Exe) && Borderless.HasFrame(fg.Hwnd))
                {
                    DateTime at;
                    if (!_borderlessDone.TryGetValue(fg.Hwnd, out at) || DateTime.UtcNow - at > TimeSpan.FromSeconds(1))
                    {
                        _borderlessDone[fg.Hwnd] = DateTime.UtcNow;
                        var why = Borderless.Apply(fg.Hwnd);
                        if (why != null) Say(why);
                    }
                }
            }
        }

        /// <summary>Makes sure an OptiScaler install has the live plugin, once per run per folder.</summary>
        private static void EnsurePlugin(string folder, InstallRecord record)
        {
            if (record == null || folder == null) return;
            lock (_pluginChecked) if (!_pluginChecked.Add(folder.ToLowerInvariant())) return;
            if (AntiCheat.InFolder(Games.RootOf(Path.Combine(folder, "x")), fresh: true).Count > 0) return;   // never into a game with anti-cheat
            lock (OpGate) _opti.PlacePlugin(record);
        }

        /// <summary>Records the game's current frame time and returns the rolling stats (false until there are enough samples).</summary>
        private static bool StatsFor(string folder, bool live, out double avg, out double low1, out double jitter)
        {
            avg = 0; low1 = 0; jitter = 0;
            if (!live || folder == null) return false;
            FrameStats.Sample(folder, OptiScaler.LiveNumber(folder, "presented_ms"));
            FrameStats.Get(out avg, out low1, out jitter);
            return avg > 0;
        }

        private static bool WantsBorderless(string exe) { return _settings.Borderless.Contains(exe.ToLowerInvariant()); }

        private static GameState GameStateOf(Tracked g)
        {
            if (g == null) return null;
            var folder = Path.GetDirectoryName(g.Exe);
            var root = Games.RootOf(g.Exe);
            var added = XboxLibrary.For(g.Exe, root);
            var running = Games.Alive(g.Pid);
            var tech = Scanner.Upscalers(root);
            var record = _opti.Record(folder);
            if (record != null) Scanner.IgnorePlaced(record.Files.Select(f => Path.Combine(folder, f.Path)));
            EnsurePlugin(folder, record);
            if (record != null && running) _opti.NoteLaunch(record, g.Started);
            var crashed = _crashes.Tick(g, record);
            if (crashed != null) { Say(crashed); record = _opti.Record(folder); }
            if (record != null && !running && _refreshed.Add(folder.ToLowerInvariant()))
                try { _opti.Refresh(record); record = _opti.Record(folder); } catch (Exception ex) { Log.Write("refresh: " + ex.Message); }
            var s = new GameState
            {
                Exe = g.Exe,
                Name = added != null && added.Title.Length > 0 ? added.Title : g.Name,
                Folder = folder,
                Root = root,
                Running = running,
                Window = running ? Borderless.Kind(g.Hwnd) : "none",
                Borderless = WantsBorderless(g.Exe),
                Tech = tech,
                AntiCheat = AntiCheat.InFolder(root),
                NativeXeFg = tech.Contains("XeSS frame gen"),
                Installed = record != null,
                InstalledVersion = record == null ? null : record.Version,
                Proxy = record == null ? null : record.Proxy,
                Upscaler = record == null ? _pendingUpscaler ?? "auto" : record.Upscaler == "ffx" ? "fsr31" : record.Upscaler,
                Stats = record == null ? _pendingStats ?? "off" : record.Stats ?? "off",
                Overlay = record == null ? "2" : record.Overlay ?? "2",
                Latency = record == null ? "game" : OptiScaler.LatencyOf(record, _gpu),
                LiveLatency = record != null && running ? LatencyLog.Method(folder, g.Started) : null,
                NeedsRestart = running ? OptiScaler.NeedsRestart(record, _gpu) : new List<string>(),
                FgMulti = record == null || record.FgMulti < 2 ? 2 : record.FgMulti,
                FgMultiMax = record == null ? 0 : _opti.MultiMax(record, running),
                FgInput = record == null ? "upscaler" : record.FgInput ?? "upscaler",
                HudFix = record == null ? "on" : record.HudFix ?? "on",
                LiveLink = record != null && running && OptiScaler.LiveConnected(folder),
                LiveStats = record != null && running ? OptiScaler.LiveStats(folder) : null,
                LiveFps = record != null && running ? OptiScaler.LiveNumber(folder, "fps") : 0,
                LiveFrameMs = record != null && running ? OptiScaler.LiveNumber(folder, "presented_ms") : 0,
                LiveAvgFps = StatsFor(folder, record != null && running, out var avgFps, out var low1, out var jit) ? avgFps : 0,
                LiveLow1Fps = low1,
                LiveJitterMs = jit,
                LiveUpscalerPending = record != null && running && OptiScaler.LiveUpscalerPending(folder, record.Upscaler),
                FrameGen = record == null ? _pendingFrameGen ?? "off" : record.FrameGen,
                Live = _opti.Live(record, running, g.Started),
                Pending = _pending ?? "",
                Busy = _busy ?? "",
                OtherOpti = record == null ? _opti.Foreign(folder) : null,
                Known = added != null || tech.Count > 0 || root.IndexOf("\\steamapps\\common\\", StringComparison.OrdinalIgnoreCase) >= 0 || _library.Any(x => x.Exe.Equals(g.Exe, StringComparison.OrdinalIgnoreCase)),
                Crash = running || record == null ? null : record.Crash,
                Damaged = _busy == null && _opti.Damaged(record),
                Lossless = Lossless.Read(g.Exe, running ? g.Hwnd : IntPtr.Zero)
            };
            Tuple<string, string, string> art;
            if (!_artCache.TryGetValue(g.Exe, out art))
            {
                try { Library.ArtFor(s); } catch { }
                _artCache[g.Exe] = art = Tuple.Create(s.Art, s.Icon, s.Cover);
            }
            s.Art = art.Item1; s.Icon = art.Item2; s.Cover = art.Item3;
            // OptiScaler takes over an upscaler the game already has; frame gen rides on that upscaler's inputs.
            s.CanUpscale = tech.Any(t => t == "DLSS" || t == "XeSS" || t.StartsWith("FSR 2") || t.StartsWith("FSR 3") || t == "FSR 4");
            s.CanFrameGen = s.CanUpscale;
            if (s.Window == "fullscreen" && !s.Borderless) s.BorderlessNote = "The game is in exclusive fullscreen. Switch it to windowed in its settings first.";
            return s;
        }

        private static State BuildState(long beat)
        {
            var s = new State
            {
                Beat = beat,
                Version = Version,
                Gpu = _gpu,
                GpuName = _gpuName,
                Game = GameStateOf(_game),
                OptiScaler = new ReleaseState { Cached = _opti.Cached, Latest = _opti.Latest, Phase = _opti.Phase, Progress = _opti.Progress },
                Library = _library,
                LibraryScanning = _scanning,
                LosslessIcon = _losslessIcon,
                BusyExe = _busyExe
            };
            lock (Gate) { s.Message = _message; s.MessageId = _messageId; }
            return s;
        }

        private static void Say(string message)
        {
            lock (Gate) { _message = message; _messageId++; }
            _wake.Set();
            Log.Write("say: " + message);
        }

        // ------------------------------------------------------------------ requests

        private static IEnumerable<Request> TakeRequests()
        {
            var list = new List<Request>();
            foreach (var f in Directory.GetFiles(Work, "req-*.json").OrderBy(x => x))
            {
                try
                {
                    var r = Json.Read<Request>(File.ReadAllText(f));
                    File.Delete(f);
                    if (r != null) list.Add(r);
                }
                catch (IOException) { }   // still being written: next round
            }
            return list;
        }

        private static void Handle(Request r)
        {
            Log.Write("request " + r.Cmd);
            var g = _game;
            switch (r.Cmd)
            {
                case "borderless":
                    if (g == null) { Say("Open a game first"); return; }
                    var key = g.Exe.ToLowerInvariant();
                    _settings.Borderless.Remove(key);
                    if (r.On) _settings.Borderless.Add(key);
                    Json.Save(Path.Combine(Work, "settings.json"), _settings);
                    if (r.On)
                    {
                        var why = Borderless.Apply(g.Hwnd);
                        Say(why ?? "Borderless on for " + g.Name);
                    }
                    else { Borderless.Restore(g.Hwnd); Say("Borderless off for " + g.Name); }
                    return;

                case "download":
                    _ = Task.Run(async () => Say(await _opti.DownloadAsync()));
                    return;

                case "install":
                    if (r.Exe != null) g = LibraryTarget(r.Exe);
                    if (g == null) { Say("Open a game first"); return; }
                    if (r.Stats != null) _pendingStats = r.Stats;
                    _ = Task.Run(async () =>
                    {
                        if (_opti.Cached == null)
                        {
                            Say("Downloading OptiScaler first");
                            var msg = await _opti.DownloadAsync();
                            if (_opti.Cached == null) { Say(msg); return; }
                        }
                        InstallNow(g, r.Upscaler, r.FrameGen);
                    });
                    return;

                case "remove":
                    if (r.Exe != null) g = LibraryTarget(r.Exe);
                    if (g == null) return;
                    _ = Task.Run(() => RemoveNow(g));
                    return;

                case "repair":
                    if (r.Exe != null) g = LibraryTarget(r.Exe);
                    if (g == null) return;
                    _ = Task.Run(async () =>
                    {
                        if (RepairNow(g) != "download") return;
                        Say("Downloading OptiScaler first");
                        var msg = await _opti.DownloadAsync();
                        if (_opti.Cached == null) Say(msg); else RepairNow(g);
                    });
                    return;

                case "putback":
                    if (g != null && !Games.Alive(g.Pid)) Say(_opti.PutBack(Path.GetDirectoryName(g.Exe)) ? "The old settings are back" : "There are no older settings to put back");
                    return;

                case "keep":
                    if (g != null) _opti.ForgetCrash(Path.GetDirectoryName(g.Exe));
                    return;

                case "set":
                    if (g == null) return;
                    var folder = Path.GetDirectoryName(g.Exe);
                    if (_opti.Record(folder) != null)
                    {
                        var how = _opti.SetChoices(folder, r.Upscaler, r.FrameGen, r.Stats, r.Overlay, r.Latency, r.FgInput, r.HudFix, r.FgMulti, Games.Alive(g.Pid));
                        Say(how == "live" ? "Switched in the game" : how == "restart" ? "Saved. Restart the game to use it" : "Saved for the next launch");
                    }
                    else { if (r.Upscaler != null) _pendingUpscaler = r.Upscaler; if (r.FrameGen != null) _pendingFrameGen = r.FrameGen; if (r.Stats != null) _pendingStats = r.Stats; }
                    return;

                case "lossless":
                case "lsset":
                    if (g == null) { Say("Open a game first"); return; }
                {
                    string lsKey = r.LsKey, lsValue = r.LsValue;
                    if (lsKey == null && r.LsFrameGen != null) { lsKey = "framegen"; lsValue = r.LsFrameGen; }
                    else if (lsKey == null && r.LsScaling != null) { lsKey = "scaling"; lsValue = r.LsScaling; }
                    else if (lsKey == null && r.LsFlow > 0) { lsKey = "flow"; lsValue = r.LsFlow.ToString(); }
                    var bad = Lossless.Queue(g.Exe, g.Name, r.Cmd == "lossless" ? (bool?)r.On : null, lsKey, lsValue, Say);
                    if (bad != null) Say(bad);
                    return;
                }

                case "library":
                    _ = Task.Run(async () => { try { await _opti.LatestAsync(); } catch { } });
                    ScanLibrary();
                    return;

                case "refresh":
                    if (g != null) { Scanner.Forget(Games.RootOf(g.Exe)); }
                    return;
            }
        }

        private static void InstallNow(Tracked g, string upscaler, string frameGen)
        {
            lock (OpGate)
            {
                _busy = "install"; _busyExe = g.Exe;
                try { InstallLocked(g, upscaler, frameGen); }
                finally { _busy = null; _busyExe = null; UpdateLibrary(g.Exe); }
            }
        }

        private static string RepairNow(Tracked g)
        {
            lock (OpGate)
            {
                _busy = "repair"; _busyExe = g.Exe;
                try
                {
                    var why = _opti.Repair(Path.GetDirectoryName(g.Exe), Games.RootOf(g.Exe));
                    if (why != "download") Say(why == "locked" ? "Close " + g.Name + " first, then repair" : why ?? "OptiScaler repaired. Your settings are kept");
                    return why;
                }
                finally { _busy = null; _busyExe = null; UpdateLibrary(g.Exe); }
            }
        }

        private static volatile string _busyExe;

        /// <summary>A library game as an install target (it is not running, or it is the one in front).</summary>
        private static Tracked LibraryTarget(string exe)
        {
            var known = _library.FirstOrDefault(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
            if (known == null) return null;
            if (_game != null && _game.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)) return _game;
            return new Tracked { Exe = exe, Name = known.Name, Pid = 0, Hwnd = IntPtr.Zero, Started = DateTime.MinValue };
        }

        private static void InstallLocked(Tracked g, string upscaler, string frameGen)
        {
            var folder = Path.GetDirectoryName(g.Exe);
            var why = _opti.Install(folder, Games.RootOf(g.Exe), upscaler ?? _pendingUpscaler, frameGen ?? _pendingFrameGen, _pendingStats);
            if (why == "locked" && g.Pid == 0) { Say("Close " + g.Name + " first, then install"); return; }
            if (why == "locked")
            {
                _pending = "install"; _pendingUpscaler = upscaler ?? _pendingUpscaler; _pendingFrameGen = frameGen ?? _pendingFrameGen;
                Say("The game is using its upscaler files. OptiScaler goes in as soon as you close the game");
                return;
            }
            _pending = null;
            Say(why ?? (Games.Alive(g.Pid) ? "OptiScaler installed. It loads the next time the game starts; after that, changes apply live" : "OptiScaler installed"));
        }

        private static void RemoveNow(Tracked g)
        {
            lock (OpGate)
            {
                _busy = "remove"; _busyExe = g.Exe;
                try { RemoveLocked(g); }
                finally { _busy = null; _busyExe = null; UpdateLibrary(g.Exe); }
            }
        }

        private static void RemoveLocked(Tracked g)
        {
            var why = _opti.Remove(Path.GetDirectoryName(g.Exe), Games.RootOf(g.Exe));
            if (why == "locked" && g.Pid == 0) { Say("Close " + g.Name + " first, then remove"); return; }
            if (why == "locked")
            {
                _pending = "remove";
                Say("OptiScaler is loaded in the game. It comes out as soon as you close the game");
                return;
            }
            _pending = null;
            Say(why ?? "OptiScaler removed. The game's own files are back");
        }

        /// <summary>Finishes an install or removal that waited for the game to close.</summary>
        private static void FinishPending()
        {
            var g = _game;
            if (_pending == null || g == null || _busy != null || Games.Alive(g.Pid)) return;
            var what = _pending;
            _pending = null;   // the worker sets it again if the files are still locked
            if (what == "install") _ = Task.Run(() => InstallNow(g, null, null));
            else if (what == "remove") _ = Task.Run(() => RemoveNow(g));
        }
    }

    internal static class Log
    {
        private static string _path;
        private static readonly object Gate = new object();

        private const long MaxBytes = 512 * 1024;   // the log is moved to <name>.1 once it reaches this
        private static int _writes;

        public static void Init(string path)
        {
            _path = path;
        }

        public static void Write(string line)
        {
            if (_path == null) return;
            lock (Gate) try
            {
                // Checked every 100 lines, not every line: cheap, and the log still never grows far past the limit.
                if (++_writes % 100 == 0 && File.Exists(_path) && new FileInfo(_path).Length > MaxBytes)
                {
                    var old = _path + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(_path, old);
                }
                File.AppendAllText(_path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + Environment.NewLine);
            }
            catch { }
        }
    }

    /// <summary>Command line checks for development: "OptiHelperCompanion scan &lt;exe&gt; --dir &lt;folder&gt;".</summary>
    internal static class Cli
    {
        public static int Scan(string exe)
        {
            if (exe == null || !File.Exists(exe)) { Console.WriteLine("usage: scan <game exe> --dir <work folder>"); return 1; }
            var root = Games.RootOf(exe);
            var sb = new StringBuilder();
            sb.AppendLine("root: " + root);
            sb.AppendLine("upscalers: " + string.Join(", ", Scanner.Upscalers(root)));
            sb.AppendLine("anti-cheat: " + string.Join(", ", AntiCheat.InFolder(root)));
            sb.AppendLine("gpu: " + Scanner.Gpu());
            var ls = Lossless.Read(exe, IntPtr.Zero);
            sb.AppendLine("lossless: installed=" + ls.Installed + " enabled=" + ls.Enabled + " fg=" + ls.FrameGen + " flow=" + ls.Flow + " scaling=" + ls.Scaling);
            File.WriteAllText(Path.Combine(Program.Work, "scan.txt"), sb.ToString());
            return 0;
        }
    }
}
