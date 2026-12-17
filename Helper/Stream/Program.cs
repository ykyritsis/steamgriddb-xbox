using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;


namespace LibraryManager.Stream
{
    /// <summary>
    /// Works for the Streaming tab while it is on screen. The widget touches "ping" and drops req-*.json in the package's
    /// LocalState\Streaming; this program writes state.json there. It exits a few seconds after the tab is left, so
    /// nothing runs during a stream unless someone looks.
    /// </summary>
    internal static class Program
    {
        private static readonly object Gate = new object();
        private static readonly TimeSpan ListAge = TimeSpan.FromMinutes(10);

        private static string _xboxLogo, _work, _art, _note, _busy, _listError, _testClient, _testArguments = "";
        private static long _noteId;
        private static Settings _settings;
        private static List<Host> _hosts = new List<Host>();
        private static GameList _games = new GameList();
        private static string _auto;                             // the PC picked while the player has not chosen one
        private static string _gamesOf;                           // the PC the list belongs to
        private static bool _listing, _listWanted, _listShown;
        private static DateTime _listTried = DateTime.MinValue, _wakeUntil = DateTime.MinValue, _streamSeen = DateTime.MinValue;
        private static Client _client = new Client();
        private static volatile bool _stop, _watched = true;

        internal static int Start(string[] args)
        {
            // Outside the package, for tests: "--dir <state> --root <player folder> --registry <key> --client <program>"
            Func<string, string> option = n => { var i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; };
            _work = Work.Folder(args, "Streaming");
            if (_work == null) return 2;
            if (option("--root") != null) Places.Root = option("--root");
            if (option("--registry") != null) Moonlight.RegistryPath = option("--registry");
            _testClient = option("--client");
            foreach (var n in new[] { "--root", "--registry", "--client" }) if (option(n) != null) _testArguments += " " + n + " \"" + option(n) + "\"";
            _art = Path.Combine(_work, "art");
            Directory.CreateDirectory(_work);
            Log.Init(Path.Combine(_work, "streaming.log"));

            using (var only = Work.Only("Stream", _work))
            {
                if (only == null) return 0;   // already running: the widget just reads its state
                Log.Write("streaming " + typeof(Program).Assembly.GetName().Version.ToString(3) + " started");
                _settings = Places.Load();
                Places.InstallPlayer();
                Work.Forget(_work);
                Moonlight.ClearLeftLists();
                _xboxLogo = Logos.OfXboxApp(_art);
                LookAround();
                new Thread(Watch) { IsBackground = true }.Start();
                try { Run(); } finally { _stop = true; }
                Log.Write("streaming stopped");
            }
            return 0;
        }

        // ------------------------------------------------------------------ requests and state

        private static void Run()
        {
            var ping = Path.Combine(_work, "ping");
            var started = DateTime.UtcNow;
            DateTime due = DateTime.MinValue, look = DateTime.UtcNow.AddSeconds(5);
            var errors = 0;
            while (true)
            {
                var last = File.GetLastWriteTimeUtc(ping);
                var quiet = DateTime.UtcNow - (last < started ? started : last);
                _watched = quiet < TimeSpan.FromSeconds(5);
                if (quiet > TimeSpan.FromSeconds(15) && _busy == null && !Waiting()) return;
                try
                {
                    var acted = false;
                    foreach (var r in Work.Requests<Request>(_work)) { if (r.Cmd == "exit") return; Do(r); acted = true; }
                    if (DateTime.UtcNow >= look) { look = DateTime.UtcNow.AddSeconds(5); LookAround(); }
                    MaybeEndLater();
                    MaybeList();
                    if (_watched && (acted || DateTime.UtcNow >= due))
                    {
                        due = DateTime.UtcNow.AddSeconds(1);
                        Json.Save(Path.Combine(_work, "state.json"), Build());
                    }
                }
                catch (Exception ex) { if (errors++ < 20) Log.Write("loop: " + ex); }
                Thread.Sleep(_watched ? 100 : 400);
            }
        }

        private static void Do(Request r)
        {
            var host = Chosen();
            switch (r.Cmd)
            {
                case "select":
                    lock (Gate) { _settings.Host = r.Key; _games = new GameList(); _gamesOf = null; _listTried = DateTime.MinValue; _listError = null; _wakeUntil = DateTime.MinValue; }
                    Places.Save(_settings);
                    LoadCached();
                    break;
                case "wake":
                    if (host == null || host.Online) break;
                    Pc.Wake(host.Mac);
                    _wakeUntil = DateTime.UtcNow.AddSeconds(60);
                    break;
                case "open":
                    if (_client.Found) Process.Start(new ProcessStartInfo(_client.Path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(_client.Path) }).Dispose();
                    break;
                case "refresh":
                    if (_listing) _listShown = true; else _listWanted = true;
                    break;
                case "set":
                    var stats = Stats();
                    Set(r.Key, r.Value ?? "");
                    Places.Save(_settings);
                    if (r.Key == "stats" && Stats() != stats && Moonlight.StreamWindow() != IntPtr.Zero) Act("stats", () => Moonlight.ToggleStats() ? null : "The stats change when the stream starts again");
                    break;
                case "play":
                    // What is still open can belong to another streaming program on the same PC
                    lock (Gate) host = _hosts.FirstOrDefault(h => h.Paired && h.Id == r.Value) ?? host;
                    if (host != null) Act("starting", () => Play(host, r.Key));
                    break;
                case "disconnect":
                    Act("disconnecting", () => Moonlight.End() ? "Disconnected. Everything stays open on the PC" : "The stream did not close. Try Ctrl+Alt+Shift+Q");
                    break;
                case "end":
                    if (host != null) ActEnd(host);
                    break;
                case "again":
                    if (host != null) Act("reconnecting", () => Again(host));
                    break;
            }
        }

        private static string Stats() { return _settings.Quality.Stats ?? Moonlight.Own().Stats; }

        private static void Set(string key, string value)
        {
            int n;
            int.TryParse(value, out n);
            var q = _settings.Quality;
            switch (key)
            {
                case "size": q.Size = System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d{3,4}x\d{3,4}$") ? value : null; break;
                case "fps": q.Fps = n >= 10 && n <= 480 ? n : 0; break;
                case "kbps": q.Kbps = value == "auto" ? Quality.Automatic : n >= 500 && n <= 500000 ? n : 0; break;
                case "hdr": q.Hdr = value == "on" || value == "off" ? value : null; break;
                case "vrr": q.Vrr = value == "on" || value == "off" ? value : null; break;
                case "stats": q.Stats = value == "on" || value == "off" ? value : null; break;
            }
            // Moonlight's own bitrate was meant for its own resolution and frame rate
            if ((key == "size" && q.Size != null || key == "fps" && q.Fps > 0) && q.Kbps == 0 && Moonlight.AdjustsBitrate) q.Kbps = Quality.Automatic;
        }

        /// <summary>One action at a time, next to the loop so the tab keeps showing what goes on.</summary>
        private static void Act(string what, Func<string> work)
        {
            Moonlight.StopListing();
            for (var i = 0; i < 40 && _busy == "stats"; i++) Thread.Sleep(50);   // over in a second, and the buttons stay usable meanwhile
            lock (Gate) { if (_busy != null || _ending) return; _busy = what; }
            Task.Run(() =>
            {
                string note;
                try { note = work(); } catch (Exception ex) { Log.Write(what + ": " + ex); note = "That did not work: " + ex.Message; }
                Log.Write(what + ": " + (note ?? "ok"));
                lock (Gate) { if (note != null && !_ending) { _note = note; _noteId = Json.Now(); } if (_busy == what) _busy = null; }
            });
        }

        private static volatile bool _ending;

        /// <summary>Ending goes before everything else: what is starting or reconnecting is broken off.</summary>
        private static void ActEnd(Host host)
        {
            if (_ending) return;
            _ending = true;
            Moonlight.StopListing();
            Task.Run(() =>
            {
                string note;
                try
                {
                    var interrupted = _busy == "starting" || _busy == "reconnecting" ? _busy : null;
                    if (interrupted != null) { File.Delete(Places.AgainFile); Moonlight.ForceEnd(Places.Player); }
                    for (var i = 0; i < 200; i++)
                    {
                        lock (Gate) if (_busy == null || i == 199) { _busy = "ending"; break; }
                        Thread.Sleep(50);
                    }
                    note = End(host, interrupted);
                }
                catch (Exception ex) { Log.Write("ending: " + ex); Places.EndLater = host.Id; note = "It did not end yet. Trying again by itself"; }
                Log.Write("ending: " + note);
                lock (Gate) { _note = note; _noteId = Json.Now(); _busy = null; }
                _ending = false;
            });
        }

        private static State Build()
        {
            var host = Chosen();
            var window = Moonlight.StreamWindow() != IntPtr.Zero;
            if (!window) _streamSeen = DateTime.MinValue; else if (_streamSeen == DateTime.MinValue) _streamSeen = DateTime.UtcNow;
            lock (Gate)
            {
                var games = host != null && _gamesOf == host.Id ? _games.Games : new List<Game>();
                Session running = null, stream = null;
                if (host != null && host.Current != 0)
                {
                    var g = games.FirstOrDefault(x => x.Id == host.Current);
                    running = new Session { Id = host.Current, Name = g == null ? Moonlight.NameOf(host.Id, host.Current) : g.Name, Host = host.Id };
                }
                else if (host != null)
                {
                    var other = _hosts.FirstOrDefault(h => h.Current != 0 && SamePc(h, host));
                    if (other != null) running = new Session { Id = other.Current, Name = Moonlight.NameOf(other.Id, other.Current), Host = other.Id };
                }
                if (running == null)
                {
                    running = Places.Open;
                    if (running != null && !_hosts.Any(h => h.Id == running.Host)) running = null;
                    if (running != null) { var g = games.FirstOrDefault(x => x.Name == running.Name); if (g != null) running.Id = g.Id; }
                }
                if (window)
                {
                    if (!_ending && Places.EndLater != null) Places.EndLater = null;   // something new is being played
                    var own = Places.ReadSession();
                    stream = own ?? new Session { Id = running == null ? 0 : running.Id, Name = running == null ? null : running.Name, Since = new DateTimeOffset(_streamSeen).ToUnixTimeMilliseconds() };
                    // Started in Moonlight itself: from here it can still be ended, also after a disconnect
                    if (own == null && running == null && host != null && _busy == null) Places.Open = new Session { Host = host.Id, Since = Json.Now() };
                    if (stream.Id == 0) { var g = games.FirstOrDefault(x => x.Name == stream.Name); if (g != null) stream.Id = g.Id; }
                }
                return new State
                {
                    Beat = Json.Now(), XboxLogo = _xboxLogo, Client = _client, Hosts = Shown(), Host = host == null ? null : host.Id, Link = LinkTo(host), Games = games,
                    Listing = _listing && _listShown, ListError = _listError, Stream = stream, Running = running, Busy = _busy ?? (_ending ? "ending" : null), Quality = _settings.Quality, Own = Moonlight.Own(), Screen = Screen(), AutoKbps = _settings.Quality.Fitting(),
                    Player = Places.Player, Note = _note, NoteId = _noteId
                };
            }
        }

        private static string LinkTo(Host h)
        {
            if (h == null) return _hosts.Count > 0 ? "unpaired" : "none";
            if (h.Online) return "online";
            if (DateTime.UtcNow < _wakeUntil) return "waking";
            return h.Asked ? "offline" : "checking";
        }

        private static Quality Screen()
        {
            var d = new DevMode { Size = (short)System.Runtime.InteropServices.Marshal.SizeOf(typeof(DevMode)) };
            return DevMode.EnumDisplaySettings(null, -1, ref d) ? new Quality { Size = Math.Max(d.Width, d.Height) + "x" + Math.Min(d.Width, d.Height), Fps = d.Frequency } : new Quality();
        }

        // ------------------------------------------------------------------ what is there

        private static void LookAround()
        {
            var path = _testClient ?? Moonlight.Find(_settings.Client);
            if (path != _client.Path) _client = new Client { Found = path != null, Path = path, Version = path == null ? null : Moonlight.Version(path), Logo = path == null ? null : Logos.OfProgram(path, _art) };
            if (path != null && path != _settings.Client) { _settings.Client = path; Places.Save(_settings); }

            var now = Moonlight.Hosts();
            lock (Gate)
            {
                foreach (var h in now)
                {
                    var before = _hosts.FirstOrDefault(x => x.Id == h.Id);
                    if (before != null) { h.Address = before.Address; h.Online = before.Online; h.Asked = before.Asked; h.Kind = before.Kind; h.Ms = before.Ms; h.Current = before.Current; h.Seen = before.Seen; if (before.Online) h.Name = before.Name; }
                    string mac;
                    if (_settings.Macs.TryGetValue(h.Id, out mac)) h.Mac = Pc.Parse(mac) ?? h.Mac;
                    h.CanWake = h.Mac != null;
                }
                _hosts = now;
            }
            LoadCached();
        }

        /// <summary>
        /// The PCs to choose from. Reinstalling Sunshine gives a PC a new identity and Moonlight keeps the old one under the
        /// same name, so of every name only those that answer are shown, or else the newest. One PC can also run two streaming
        /// programs at once: both answer and both are real. A PC that misses an answer for a moment keeps its place, because
        /// changing over to the other program in the middle of a stream leaves the first one holding the PC's screen.
        /// </summary>
        private static List<Host> Shown()
        {
            return _hosts.Where(h => h.Paired).GroupBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
                .SelectMany(g => g.Any(Here) ? g.Where(Here) : g.OrderByDescending(h => h.Seen).ThenByDescending(h => h.Order).Take(1))
                .OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(h => h.Port != 47989).ThenByDescending(h => h.Order).ToList();
        }

        private static bool Here(Host h) { return h.Online || DateTime.UtcNow - h.Seen < TimeSpan.FromSeconds(60); }

        private static bool SamePc(Host a, Host b) { return a.Paired && a.Id != b.Id && a.Online && string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); }

        private static Host Chosen()
        {
            lock (Gate)
            {
                var shown = Shown();
                var saved = _hosts.FirstOrDefault(h => h.Id == _settings.Host);
                var chosen = shown.FirstOrDefault(h => h.Id == _settings.Host) ?? (saved == null ? null : shown.FirstOrDefault(h => string.Equals(h.Name, saved.Name, StringComparison.OrdinalIgnoreCase)))
                    ?? shown.FirstOrDefault(h => h.Id == _auto && Here(h)) ?? shown.FirstOrDefault(h => h.Online);
                if (chosen != null) _auto = chosen.Id;
                return chosen ?? shown.FirstOrDefault();
            }
        }

        /// <summary>Keeps asking the chosen PC whether it is there, and the others now and then.</summary>
        private static void Watch()
        {
            var others = DateTime.MinValue;
            while (!_stop)
            {
                try
                {
                    if (_watched || _busy != null || Waiting())
                    {
                        var chosen = Chosen();
                        Host[] ask;
                        lock (Gate) ask = _hosts.Where(h => h.Paired && (h == chosen || DateTime.UtcNow >= others)).ToArray();
                        if (DateTime.UtcNow >= others) others = DateTime.UtcNow.AddSeconds(15);
                        Task.WaitAll(ask.Select(h => Task.Run(() => { if (Pc.Ask(h, 1200)) Remember(h); })).ToArray());
                        if (chosen != null && !chosen.Online && DateTime.UtcNow < _wakeUntil) Pc.Wake(chosen.Mac);
                    }
                }
                catch (Exception ex) { Log.Write("watch: " + ex.Message); }
                // A PC that answers is asked half as often as one that is awaited
                var known = Chosen();
                for (var i = 0; i < (known != null && known.Online && _busy == null ? 30 : 15) && !_stop; i++) Thread.Sleep(100);
            }
        }

        private static void Remember(Host h)
        {
            if (_settings.Macs.ContainsKey(h.Id)) return;
            var mac = Pc.MacOf(h.Address);
            if (mac == null) return;
            lock (Gate) { _settings.Macs[h.Id] = Pc.Text(mac); h.Mac = mac; h.CanWake = true; Places.Save(_settings); }
        }

        // ------------------------------------------------------------------ games

        private static string CacheFile(string host) { return Path.Combine(_work, "games-" + host + ".json"); }

        private static void LoadCached()
        {
            var h = Chosen();
            if (h == null || _gamesOf == h.Id) return;
            var list = Json.Load<GameList>(CacheFile(h.Id));
            if (list == null || list.Games == null || list.Games.Count == 0) list = new GameList { Games = Moonlight.Saved(h.Id, _art) };   // read again soon: At is 0
            lock (Gate) { _games = list; if (_games.Games == null) _games.Games = new List<Game>(); _gamesOf = h.Id; _listTried = DateTime.MinValue; }
        }

        /// <summary>Reads the list again when it is old. Never during a stream: that would start a second Moonlight.</summary>
        private static void MaybeList()
        {
            var h = Chosen();
            if (_listing || !_watched || h == null || !h.Online || !_client.Found || _busy != null || _gamesOf != h.Id) return;
            var old = Json.Now() - _games.At > ListAge.TotalMilliseconds && DateTime.UtcNow - _listTried > TimeSpan.FromMinutes(1);
            if (!_listWanted && !old || Moonlight.StreamWindow() != IntPtr.Zero) return;
            // Only said when somebody asked or there is nothing to show yet. Otherwise the games on screen change by themselves
            _listShown = _listWanted || _games.Games.Count == 0;
            _listWanted = false;
            _listing = true;
            Moonlight.AllowListing();
            _listTried = DateTime.UtcNow;
            Task.Run(() =>
            {
                try
                {
                    string error;
                    var games = Moonlight.List(_client.Path, h.Id, _art, now => { lock (Gate) if (_gamesOf == h.Id) _games = new GameList { At = _games.At, Games = now }; }, out error);
                    lock (Gate)
                    {
                        _listError = error;
                        if (games == null || games.Count == 0 && _games.Games.Count > 0 || _gamesOf != h.Id) return;
                        _games = new GameList { At = Json.Now(), Games = games };
                    }
                    Json.Save(CacheFile(h.Id), _games);
                }
                catch (Exception ex) { Log.Write("list: " + ex); _listError = "The games could not be read"; }
                finally { _listing = false; }
            });
        }

        // ------------------------------------------------------------------ playing

        private static string Play(Host h, string name)
        {
            var started = DateTime.UtcNow;
            if (!_client.Found) return "Moonlight is not on this device";
            if (string.IsNullOrEmpty(name) || name.Contains("\"")) return "This game's name cannot be passed on";
            using (var p = Process.Start(new ProcessStartInfo(Places.Player, Player.Arguments(h.Id, h.Name, name) + _testArguments) { UseShellExecute = true, WorkingDirectory = Places.Root }))
            {
                // The player wakes the PC first when needed, and says on screen what it waits for
                for (var i = 0; i < 450; i++)
                {
                    if (Moonlight.StreamWindow() != IntPtr.Zero) return null;
                    if (_ending) return null;
                    if (p == null || p.HasExited) return NotStarted(h, started);
                    Thread.Sleep(200);
                }
            }
            return "The stream did not start";
        }

        private static string NotStarted(Host h, DateTime started)
        {
            return Moonlight.Blocked(started) ? h.Name + " answers, but the picture does not get through. Check it for a mobile hotspot, VPN or firewall" : "The stream did not start";
        }

        /// <summary>
        /// Ends it for good, whatever state things are in: closes the game, then tells the PC to close what it streamed, which is when
        /// it takes its own screen back. Only closing Moonlight's window leaves the PC waiting with its screen off. Nothing that goes
        /// wrong on this side may keep the PC from being told, and a PC that does not answer is told as soon as it does.
        /// </summary>
        private static string End(Host chosen, string interrupted)
        {
            Session own = Places.ReadSession(), open = Places.Open;
            try { File.Delete(Places.AgainFile); } catch (IOException) { }   // or the player would connect once more
            try
            {
                string name = own == null ? null : own.Name;
                if (interrupted == null && name != null && !Moonlight.IsTool(name) && Moonlight.StreamWindow() != IntPtr.Zero)
                {
                    var pressed = Moonlight.CloseGame();
                    Log.Write("close game: " + (pressed ? "Alt+F4 sent" : "shortcut not taken"));
                    if (pressed) for (var i = 0; i < 25 && Moonlight.StreamWindow() != IntPtr.Zero; i++) Thread.Sleep(200);   // time to save and close
                }
            }
            catch (Exception ex) { Log.Write("close game: " + ex.Message); }
            try { Moonlight.ForceEnd(Places.Player); } catch (Exception ex) { Log.Write("close stream: " + ex.Message); }

            // Another streaming program on the same PC can hold the screen too
            Host[] hosts;
            string holder = own != null ? own.Host : open != null ? open.Host : null;
            lock (Gate) hosts = _hosts.Where(h => h.Paired && (h.Id == chosen.Id || h.Id == holder || h.Current != 0 && SamePc(h, chosen))).ToArray();
            string error = null;
            foreach (var h in hosts)
            {
                // Nothing of ours is there when it is another one than the stream's: not worth waiting for
                var needed = holder == null ? h.Id == chosen.Id : h.Id == holder;
                var there = false;
                for (var i = 0; i < (needed ? 4 : 1) && !there; i++) there = Pc.Ask(h, 2000);
                if (!there)
                {
                    if (!needed) continue;
                    Log.Write("end on " + h.Name + ":" + h.Port + ": no answer, later");
                    Places.EndLater = h.Id;
                    error = h.Name + " does not answer. The stream is ended as soon as it does";
                    continue;
                }
                // Always, whatever the PC says about itself: only Moonlight gets a true answer, and it checks that nothing is open any more
                var problem = Moonlight.Quit(_client.Path, h.Id);
                if (problem == null && interrupted != null && needed)
                {
                    // What was still being opened when it was interrupted can come up just after the first answer
                    Thread.Sleep(3000);
                    problem = Moonlight.Quit(_client.Path, h.Id, 60);
                }
                Log.Write("end on " + h.Name + ":" + h.Port + ": " + (problem ?? "confirmed"));
                if (problem != null && needed) Places.EndLater = h.Id;
                error = problem ?? error;
                Pc.Ask(h, 3000);
            }
            if (error == null) { Places.Open = null; Places.EndLater = null; }
            return error ?? "Stream ended on " + chosen.Name;
        }

        /// <summary>A PC that did not answer is waited for, for ten minutes after the tab is left; after that, until the tab is opened again.</summary>
        private static bool Waiting() { return Places.EndLater != null && DateTime.UtcNow - Places.EndAsked < TimeSpan.FromMinutes(10); }

        private static DateTime _laterTried = DateTime.MinValue;

        /// <summary>Ends what could not be ended before, once that PC answers again.</summary>
        private static void MaybeEndLater()
        {
            if (_busy != null || DateTime.UtcNow - _laterTried < TimeSpan.FromSeconds(15)) return;
            var id = Places.EndLater;
            if (id == null) return;
            Host h;
            lock (Gate) h = _hosts.FirstOrDefault(x => x.Id == id);
            if (h == null || !h.Online || Moonlight.StreamWindow() != IntPtr.Zero) return;
            _laterTried = DateTime.UtcNow;
            ActEnd(h);
        }

        /// <summary>Connects again so new quality settings take effect. The game stays open meanwhile.</summary>
        private static string Again(Host h)
        {
            var own = Places.ReadSession();
            string name = own == null ? null : own.Name;
            if (own != null) File.WriteAllText(Places.AgainFile, "");
            else lock (Gate) { var g = _games.Games.FirstOrDefault(x => x.Id == h.Current); name = g == null ? null : g.Name; }
            if (name == null) return "Start the game from here to change its quality";
            if (!Moonlight.End()) { File.Delete(Places.AgainFile); return "The stream did not close"; }
            if (own == null) return Play(h, name);
            var started = DateTime.UtcNow;
            for (var i = 0; i < 200; i++)
            {
                Thread.Sleep(200);
                if (Moonlight.StreamWindow() != IntPtr.Zero) return null;
                if (_ending) return null;
                if (i > 15 && Places.ReadSession() == null) return NotStarted(h, started);   // the player gave up
            }
            return "The stream did not come back. The game is still open on " + h.Name;
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    internal struct DevMode
    {
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public short Spec, Driver, Size, Extra;
        public int Fields, X, Y, Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TrueType, Collate;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public short LogPixels;
        public int Bits, Width, Height, Flags, Frequency, IcmMethod, IcmIntent, Media, Dither, Reserved1, Reserved2, PanningWidth, PanningHeight;

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        public static extern bool EnumDisplaySettings(string device, int mode, ref DevMode d);
    }
}
