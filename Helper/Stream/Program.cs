using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using TaskWidget.Agent;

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
        private static string _gamesOf;                           // the PC the list belongs to
        private static bool _listing, _listWanted;
        private static DateTime _listTried = DateTime.MinValue, _wakeUntil = DateTime.MinValue, _streamSeen = DateTime.MinValue;
        private static Client _client = new Client();
        private static volatile bool _stop, _watched = true;

        internal static int Start(string[] args)
        {
            // Outside the package, for tests: "--dir <state> --root <player folder> --registry <key> --client <program>"
            Func<string, string> option = n => { var i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; };
            _work = option("--dir") ?? PackageFolder();
            if (_work == null) return 2;
            if (option("--root") != null) Places.Root = option("--root");
            if (option("--registry") != null) Moonlight.RegistryPath = option("--registry");
            _testClient = option("--client");
            foreach (var n in new[] { "--root", "--registry", "--client" }) if (option(n) != null) _testArguments += " " + n + " \"" + option(n) + "\"";
            _art = Path.Combine(_work, "art");
            Directory.CreateDirectory(_work);
            Log.Init(Path.Combine(_work, "streaming.log"));

            bool created;
            using (new Mutex(true, "Local\\LibraryManagerStream" + (_work.IndexOf("LibraryManager.Test", StringComparison.OrdinalIgnoreCase) >= 0 ? "Test" : ""), out created))
            {
                if (!created) return 0;   // already running: the widget just reads its state
                Log.Write("streaming " + typeof(Program).Assembly.GetName().Version.ToString(3) + " started");
                _settings = Places.Load();
                Places.InstallPlayer();
                foreach (var old in Directory.GetFiles(_work, "req-*")) File.Delete(old);   // never act on a press from an earlier session
                _xboxLogo = Logos.OfXboxApp(_art);
                LookAround();
                new Thread(Watch) { IsBackground = true }.Start();
                try { Run(); } finally { _stop = true; }
                Log.Write("streaming stopped");
            }
            return 0;
        }

        internal static string PackageFolder(string job = "Streaming")
        {
            var n = 0;
            Native.GetCurrentPackageFamilyName(ref n, null);
            if (n == 0) return null;
            var sb = new StringBuilder(n);
            if (Native.GetCurrentPackageFamilyName(ref n, sb) != 0) return null;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", sb.ToString(), "LocalState", job);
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
                if (quiet > TimeSpan.FromSeconds(15) && _busy == null) return;
                try
                {
                    var acted = false;
                    foreach (var r in Requests()) { if (r.Cmd == "exit") return; Do(r); acted = true; }
                    if (DateTime.UtcNow >= look) { look = DateTime.UtcNow.AddSeconds(5); LookAround(); }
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

        private static IEnumerable<Request> Requests()
        {
            foreach (var f in Directory.GetFiles(_work, "req-*.json").OrderBy(x => x, StringComparer.Ordinal))
            {
                var r = Json.Read<Request>(File.ReadAllText(f));
                File.Delete(f);
                if (r != null) yield return r;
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
                    _listWanted = true;
                    break;
                case "set":
                    Set(r.Key, r.Value ?? "");
                    Places.Save(_settings);
                    if (r.Key == "stats" && Moonlight.StreamWindow() != IntPtr.Zero) Act("stats", () => Moonlight.ToggleStats() ? null : "The stats change when the stream starts again");
                    break;
                case "play":
                    if (host != null) Act("starting", () => Play(host, r.Key));
                    break;
                case "end":
                    Act("ending", () => Moonlight.End() ? "Stream ended. The game is still open on the PC" : "The stream did not close. Try Ctrl+Alt+Shift+Q");
                    break;
                case "quit":
                    if (host != null) Act("quitting", () => Quit(host));
                    break;
                case "again":
                    if (host != null) Act("reconnecting", () => Again(host));
                    break;
            }
        }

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
            lock (Gate) { if (_busy != null) return; _busy = what; }
            Task.Run(() =>
            {
                string note;
                try { note = work(); } catch (Exception ex) { Log.Write(what + ": " + ex); note = "That did not work: " + ex.Message; }
                Log.Write(what + ": " + (note ?? "ok"));
                lock (Gate) { if (note != null) { _note = note; _noteId = Json.Now(); } _busy = null; }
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
                    running = new Session { Id = host.Current, Name = g == null ? null : g.Name, Host = host.Id };
                }
                if (window)
                {
                    var own = Places.ReadSession();
                    stream = own ?? new Session { Id = running == null ? 0 : running.Id, Name = running == null ? null : running.Name, Since = new DateTimeOffset(_streamSeen).ToUnixTimeMilliseconds() };
                    if (stream.Id == 0) { var g = games.FirstOrDefault(x => x.Name == stream.Name); if (g != null) stream.Id = g.Id; }
                }
                return new State
                {
                    Beat = Json.Now(), XboxLogo = _xboxLogo, Client = _client, Hosts = Shown(), Host = host == null ? null : host.Id, Link = LinkTo(host), Games = games,
                    Listing = _listing, ListError = _listError, Stream = stream, Running = running, Busy = _busy, Quality = _settings.Quality, Own = Moonlight.Own(), Screen = Screen(), AutoKbps = _settings.Quality.Fitting(),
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
                    if (before != null) { h.Address = before.Address; h.Online = before.Online; h.Asked = before.Asked; h.Kind = before.Kind; h.Ms = before.Ms; h.Current = before.Current; if (before.Online) h.Name = before.Name; }
                    string mac;
                    if (_settings.Macs.TryGetValue(h.Id, out mac)) h.Mac = Pc.Parse(mac) ?? h.Mac;
                    h.CanWake = h.Mac != null;
                }
                _hosts = now;
            }
            LoadCached();
        }

        /// <summary>
        /// The PCs to choose from. Reinstalling Sunshine gives a PC a new identity and Moonlight keeps the old one under
        /// the same name, so of every name only the one that answers is shown, or else the newest.
        /// </summary>
        private static List<Host> Shown()
        {
            return _hosts.Where(h => h.Paired).GroupBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(h => h.Online).ThenByDescending(h => h.Order).First()).OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static Host Chosen()
        {
            lock (Gate)
            {
                var shown = Shown();
                var saved = _hosts.FirstOrDefault(h => h.Id == _settings.Host);
                return (saved == null ? null : shown.FirstOrDefault(h => string.Equals(h.Name, saved.Name, StringComparison.OrdinalIgnoreCase))) ?? shown.FirstOrDefault(h => h.Online) ?? shown.FirstOrDefault();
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
                    if (_watched || _busy != null)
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
            GameList list = null;
            try { if (File.Exists(CacheFile(h.Id))) list = Json.Read<GameList>(File.ReadAllText(CacheFile(h.Id))); } catch (IOException) { }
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
            _listWanted = false;
            _listing = true;
            _listTried = DateTime.UtcNow;
            Task.Run(() =>
            {
                try
                {
                    string error;
                    var games = Moonlight.List(_client.Path, h.Id, _art, out error);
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
            if (!_client.Found) return "Moonlight is not on this device";
            if (string.IsNullOrEmpty(name) || name.Contains("\"")) return "This game's name cannot be passed on";
            using (var p = Process.Start(new ProcessStartInfo(Places.Player, Player.Arguments(h.Id, h.Name, name) + _testArguments) { UseShellExecute = true, WorkingDirectory = Places.Root }))
            {
                // The player wakes the PC first when needed, and says on screen what it waits for
                for (var i = 0; i < 450; i++)
                {
                    if (Moonlight.StreamWindow() != IntPtr.Zero) return null;
                    if (p == null || p.HasExited) return "The stream did not start";
                    Thread.Sleep(200);
                }
            }
            return "The stream did not start";
        }

        private static string Quit(Host h)
        {
            var name = Places.ReadSession();
            string game = name == null ? null : name.Name;
            if (game != null && !Moonlight.IsTool(game) && Moonlight.StreamWindow() != IntPtr.Zero)
            {
                var pressed = Moonlight.CloseGame();
                Log.Write("close game: " + (pressed ? "Alt+F4 sent" : "shortcut not taken"));
                if (pressed) for (var i = 0; i < 25 && Moonlight.StreamWindow() != IntPtr.Zero; i++) Thread.Sleep(200);   // time to save and close
            }
            if (!Moonlight.End()) return "The stream did not close, so the game was left open";
            var error = Moonlight.Quit(_client.Path, h.Id);
            return error ?? (name == null || name.Name == null ? "Game closed on " + h.Name : name.Name + " closed on " + h.Name);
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
            for (var i = 0; i < 200; i++) { Thread.Sleep(200); if (Moonlight.StreamWindow() != IntPtr.Zero) return null; }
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
