using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;

namespace OptiHelper.Companion
{
    /// <summary>
    /// The player's own Lossless Scaling (THS, sold on Steam), driven through its settings file: a game gets its own
    /// profile (matched by its executable) with Auto Scale on, so Lossless Scaling starts by itself whenever that game is
    /// in front. Lossless Scaling reads its settings only at start and writes them on exit, so a change closes it,
    /// edits the file and starts it again, back in the tray. It captures the screen and never touches the game, so it
    /// is fine with anti-cheat. OptiHelper only edits the settings; it never copies or changes Lossless Scaling itself.
    /// </summary>
    internal static class Lossless
    {
        public static string SettingsPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lossless Scaling", "Settings.xml"); }
        }

        private static string _exe;
        private static DateTime _lookedAt = DateTime.MinValue;

        /// <summary>LosslessScaling.exe from any Steam library, or null.</summary>
        public static string Exe
        {
            get
            {
                if (_exe != null && File.Exists(_exe)) return _exe;
                if (DateTime.UtcNow - _lookedAt < TimeSpan.FromMinutes(2)) return null;
                _lookedAt = DateTime.UtcNow;
                foreach (var lib in SteamLibraries())
                {
                    var p = Path.Combine(lib, "steamapps", "common", "Lossless Scaling", "LosslessScaling.exe");
                    if (File.Exists(p)) return _exe = p;
                }
                return null;
            }
        }

        public static bool Installed { get { return Exe != null && File.Exists(SettingsPath); } }

        public static IEnumerable<string> SteamLibraries()
        {
            var steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            steam = steam.Replace('/', '\\');
            yield return steam;
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) yield break;
            string text;
            try { text = File.ReadAllText(vdf); } catch { yield break; }
            foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                yield return m.Groups[1].Value.Replace("\\\\", "\\");
        }

        // ------------------------------------------------------------------ the settings OptiHelper changes

        private sealed class Field
        {
            public readonly string Element; public readonly Regex Allowed;
            public Field(string element, string allowed) { Element = element; Allowed = new Regex("^(" + allowed + ")$"); }
        }

        /// <summary>Widget key -> profile element, with the values Lossless Scaling accepts. Anything else is refused.</summary>
        private static readonly Dictionary<string, Field> Fields = new Dictionary<string, Field>
        {
            { "scaling",   new Field("ScalingType", "Off|LS1|FSR|NIS|SGSR|Integer|Nearest|Anime4K") },
            { "sharpness", new Field("Sharpness", "[0-9]|10") },
            { "fit",       new Field("ScalingFitMode", "AspectRatio|Fullscreen") },
            { "flow",      new Field("LSFGFlowScale", "2[5-9]|[3-9][0-9]|100") },
            { "target",    new Field("LSFG3Target", "[3-9][0-9]|1[0-9][0-9]|2[0-4][0-9]") },
            { "perf",      new Field("LSFGSize", "PERFORMANCE|BALANCED") },
            { "fps",       new Field("DrawFps", "true|false") },
            { "sync",      new Field("SyncMode", "OFF|DEFAULT|VSYNC1") },
            { "capture",   new Field("CaptureApi", "DXGI|WGC") },
            { "latency",   new Field("MaxFrameLatency", "[1-5]") },
        };

        // ------------------------------------------------------------------ reading

        private static XDocument _cachedDoc;
        private static DateTime _cachedStamp;
        private static int _readErrors;

        /// <summary>The settings file, parsed again only when it changes.</summary>
        private static XDocument Cached()
        {
            var stamp = File.GetLastWriteTimeUtc(SettingsPath);
            var doc = _cachedDoc;
            if (doc == null || stamp != _cachedStamp)
            {
                try
                {
                    using (var f = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        doc = XDocument.Load(f);
                    _cachedDoc = doc;
                    _cachedStamp = stamp;
                }
                catch (Exception) when (_cachedDoc != null)
                {
                    // Lossless Scaling was still writing the file: keep the last good copy and try again next time
                    // (the stamp is not updated, so the next call reads the file again).
                    doc = _cachedDoc;
                }
            }
            return doc;
        }

        private static int _askedAt = Environment.TickCount - 60000;
        private static bool _isRunning, _isStarting, _isActive;

        public static LosslessState Read(string gameExe, IntPtr gameHwnd)
        {
            var state = new LosslessState
            {
                Installed = Installed, FrameGen = "x2", Flow = 100, Scaling = "Off", Sharpness = 5, Fit = "AspectRatio",
                Target = 120, Perf = true, Fps = false, Sync = "OFF", Capture = "DXGI", Busy = _working
            };
            if (!state.Installed || gameExe == null) return state;
            // Asking Windows for a program by name goes through the whole process list, so not on every look.
            if (_working || unchecked(Environment.TickCount - _askedAt) > 2000)
            {
                _askedAt = Environment.TickCount;
                _isRunning = _isStarting = false;
                // Fresh out of a start: Lossless Scaling loads for a moment before it can take the hotkey.
                foreach (var pr in Running())
                {
                    _isRunning = true;
                    try { if (DateTime.Now - pr.StartTime < TimeSpan.FromSeconds(15)) _isStarting = true; } catch { }
                    pr.Dispose();
                }
                _isActive = _isRunning && gameHwnd != IntPtr.Zero && IsScaling(gameHwnd);
            }
            state.Running = _isRunning;
            state.Starting = _isStarting;
            try
            {
                var doc = Cached();
                var p = Find(doc, gameExe);
                if (p != null)
                {
                    state.Enabled = Bool(p, "AutoScale");
                    state.Scaling = Str(p, "ScalingType", "Off");
                    state.Flow = Int(p, "LSFGFlowScale", 100);
                    state.Sharpness = Int(p, "Sharpness", 5);
                    state.Fit = Str(p, "ScalingFitMode", "AspectRatio");
                    state.Target = Int(p, "LSFG3Target", 120);
                    state.Perf = Str(p, "LSFGSize", "PERFORMANCE") == "PERFORMANCE";
                    state.Fps = Bool(p, "DrawFps");
                    state.Sync = Str(p, "SyncMode", "OFF");
                    state.Capture = Str(p, "CaptureApi", "DXGI");
                    var fg = Str(p, "FrameGeneration", "Off");
                    if (fg.Equals("Off", StringComparison.OrdinalIgnoreCase)) state.FrameGen = "off";
                    else if (Str(p, "LSFG3Mode1", "FIXED").Equals("ADAPTIVE", StringComparison.OrdinalIgnoreCase)) state.FrameGen = "adaptive";
                    else state.FrameGen = "x" + Str(p, "LSFG3Multiplier", "2");
                }
                _readErrors = 0;
            }
            catch (Exception ex) { if (_readErrors++ == 3) Log.Write("lossless: read failed: " + ex.Message); }
            // While a change is on its way, show it rather than the file (Lossless Scaling is being restarted).
            var want = _want;
            if (_working && want != null && want.Exe.Equals(gameExe, StringComparison.OrdinalIgnoreCase) && want.Enabled.HasValue) state.Enabled = want.Enabled.Value;
            state.Active = _isActive && gameHwnd != IntPtr.Zero;
            return state;
        }

        private static XElement Find(XDocument doc, string gameExe)
        {
            var profiles = doc.Root == null ? null : doc.Root.Element("GameProfiles");
            if (profiles == null) return null;
            var name = Path.GetFileName(gameExe);
            return profiles.Elements("Profile").FirstOrDefault(p =>
            {
                var path = Str(p, "Path", "");
                return path.Length > 0 && (path.Equals(gameExe, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase));
            });
        }

        private static string Str(XElement p, string name, string fallback) { var e = p.Element(name); return e == null || e.Value.Length == 0 ? fallback : e.Value; }
        private static bool Bool(XElement p, string name) { return Str(p, name, "false").Equals("true", StringComparison.OrdinalIgnoreCase); }
        private static int Int(XElement p, string name, int fallback) { int v; return int.TryParse(Str(p, name, ""), out v) ? v : fallback; }

        // ------------------------------------------------------------------ writing

        private sealed class Change
        {
            public string Exe, Name; public bool? Enabled;
            public readonly Dictionary<string, string> Sets = new Dictionary<string, string>();
        }
        private static readonly object QueueGate = new object();
        private static Change _want;            // changes not yet written, merged
        private static volatile bool _working;

        /// <summary>Queues a change (key from Fields, or "framegen"). Changes that arrive while one is being written are
        /// merged into the next write, so quick taps never run two writes (or two restarts) at once.</summary>
        public static string Queue(string gameExe, string gameName, bool? enabled, string key, string value, Action<string> say)
        {
            if (key != null)
            {
                Field f;
                if (key == "framegen") { if (!Regex.IsMatch(value ?? "", "^(off|adaptive|x([2-9]|1[0-9]|20))$")) return "Unknown frame generation setting"; }
                else if (!Fields.TryGetValue(key, out f) || !f.Allowed.IsMatch(value ?? "")) return "Unknown Lossless Scaling setting";
            }
            lock (QueueGate)
            {
                if (_want == null || !_want.Exe.Equals(gameExe, StringComparison.OrdinalIgnoreCase)) _want = new Change { Exe = gameExe, Name = gameName };
                if (enabled.HasValue) _want.Enabled = enabled;
                if (key != null) _want.Sets[key] = value;
                if (_working) return null;
                _working = true;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                while (true)
                {
                    Change c;
                    lock (QueueGate)
                    {
                        c = _want;
                        if (c == null) { _working = false; return; }
                        _want = null;
                    }
                    var why = Write(c);
                    _cachedDoc = null;
                    _kickedGame = 0;   // Lossless Scaling restarted: it may need starting in the game again
                    say(why ?? (c.Enabled == true ? "Lossless Scaling is on for " + c.Name
                        : c.Enabled == false ? "Lossless Scaling is off for " + c.Name
                        : "Lossless Scaling settings saved"));
                }
            });
            return null;
        }

        /// <summary>Creates or updates this game's profile and restarts Lossless Scaling so it reads it. Null when it worked.</summary>
        private static string Write(Change c)
        {
            if (!Installed) return "Lossless Scaling is not installed (it is sold on Steam)";
            var wasRunning = Running().Any();
            // Close it first: it writes its settings on exit and would overwrite the change.
            if (wasRunning && !Close()) return "Lossless Scaling did not close, so nothing was changed";
            try
            {
                XDocument doc = null;
                for (var i = 0; doc == null; i++)
                {
                    try
                    {
                        using (var f = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                            doc = XDocument.Load(f, LoadOptions.PreserveWhitespace);
                    }
                    catch (IOException) when (i < 20) { Thread.Sleep(250); }
                }
                var profiles = doc.Root.Element("GameProfiles");
                if (profiles == null) { profiles = new XElement("GameProfiles"); doc.Root.Add(profiles); }
                var p = Find(doc, c.Exe);
                if (p == null)
                {
                    // A new profile starts as a copy of the player's Default one, so their other settings carry over.
                    var def = profiles.Elements("Profile").FirstOrDefault();
                    p = def != null ? new XElement(def) : new XElement("Profile");
                    Set(p, "Title", c.Name ?? Path.GetFileNameWithoutExtension(c.Exe));
                    Set(p, "Path", c.Exe, "Title");
                    Set(p, "AutoScaleDelay", "1");
                    Set(p, "DrawFps", "true");   // FPS counter on by default for new profiles
                    profiles.Add(p);
                }
                if (c.Enabled.HasValue) Set(p, "AutoScale", c.Enabled.Value ? "true" : "false");
                foreach (var kv in c.Sets)
                {
                    if (kv.Key == "framegen")
                    {
                        if (kv.Value == "off") Set(p, "FrameGeneration", "Off");
                        else
                        {
                            Set(p, "FrameGeneration", "LSFG3");
                            if (kv.Value == "adaptive") Set(p, "LSFG3Mode1", "ADAPTIVE");
                            else { Set(p, "LSFG3Mode1", "FIXED"); Set(p, "LSFG3Multiplier", kv.Value.TrimStart('x')); }
                        }
                    }
                    else Set(p, Fields[kv.Key].Element, kv.Value);
                }
                // Keep it out of the way: closing its window hides it in the tray instead of quitting.
                Set(doc.Root, "MinimizeToTray", "true");
                Set(doc.Root, "CloseToTray", "true");
                File.Copy(SettingsPath, SettingsPath + ".optihelper.bak", true);
                // It can hold the file for a moment after it exits.
                for (var i = 0; ; i++)
                {
                    try { doc.Save(SettingsPath); break; }
                    catch (IOException) when (i < 20) { Thread.Sleep(250); }
                }
            }
            catch (Exception ex)
            {
                Log.Write("lossless: write failed: " + ex);
                if (wasRunning) Start();
                return "Could not change Lossless Scaling's settings: " + ex.Message;
            }
            if (wasRunning || c.Enabled == true) Start();
            return null;
        }

        private static void Set(XElement parent, string name, string value, string after = null)
        {
            var e = parent.Element(name);
            if (e != null) { e.Value = value; return; }
            e = new XElement(name, value);
            var anchor = after == null ? null : parent.Element(after);
            if (anchor != null) anchor.AddAfterSelf(e); else parent.Add(e);
        }

        // ------------------------------------------------------------------ scaling now?

        /// <summary>Lossless Scaling draws the scaled game in its own window over the game's screen; seeing that window
        /// is how OptiHelper knows it is scaling.</summary>
        public static bool IsScaling(IntPtr gameHwnd)
        {
            var mon = Native.MonitorRect(gameHwnd);
            foreach (var p in Running())
                using (p)
                {
                    var pid = p.Id;
                    var found = false;
                    EnumWindows((h, _) =>
                    {
                        uint owner;
                        Native.GetWindowThreadProcessId(h, out owner);
                        if (owner != pid || !Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
                        Native.RECT r;
                        Native.GetWindowRect(h, out r);
                        if (r.Left <= mon.Left + 2 && r.Top <= mon.Top + 2 && r.Right >= mon.Right - 2 && r.Bottom >= mon.Bottom - 2) { found = true; return false; }
                        return true;
                    }, IntPtr.Zero);
                    if (found) return true;
                }
            return false;
        }

        private static int _kickedGame;    // game pid the hotkey has already been pressed for (a second press would switch scaling off again)
        private static string _warmedExe;  // game whose Auto Scale profile already had Lossless Scaling started for it

        /// <summary>Starts Lossless Scaling silently in the tray as soon as a game with Auto Scale on is detected, before
        /// the game is in front, so pressing its hotkey later takes effect at once and no window appears mid-game.</summary>
        public static void Warm(string gameExe)
        {
            if (_working || gameExe == null || gameExe.Equals(_warmedExe, StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var doc = Cached();
                var p = doc == null ? null : Find(doc, gameExe);
                if (p == null || !Bool(p, "AutoScale")) return;
                _warmedExe = gameExe;
                var running = Running().ToList();
                var any = running.Count > 0;
                foreach (var x in running) x.Dispose();
                if (any) return;
                Log.Write("lossless: starting in the tray ahead of " + Path.GetFileName(gameExe));
                Start();
            }
            catch (Exception ex) { Log.Write("lossless: warm-up failed: " + ex.Message); }
        }

        private static int _startedFor;   // game pid Lossless Scaling was started for

        /// <summary>Lossless Scaling's Auto Scale only reacts when a game *becomes* the front window, so a game that
        /// was already in front when Lossless Scaling (re)started is missed. This makes sure it is running (silently,
        /// in the tray) for a game whose profile has Auto Scale on, waits out the profile's own delay, and only if
        /// nothing is scaling then presses the player's hotkey once, as they would.</summary>
        public static void Kick(int gamePid, IntPtr gameHwnd, string gameExe, TimeSpan inFront)
        {
            if (_working || gamePid == 0 || _kickedGame == gamePid || !Auto(gameExe)) return;
            var ls = Running().ToList();
            try
            {
                var doc = Cached();
                if (ls.Count == 0)
                {
                    if (_startedFor == gamePid || inFront < TimeSpan.FromSeconds(2)) return;
                    _startedFor = gamePid;
                    Log.Write("lossless: Auto Scale is on for this game, starting Lossless Scaling in the tray");
                    Start();
                    return;
                }
                // Its hotkey is only registered a few seconds after it starts; a press before then does nothing.
                DateTime lsStart;
                try { lsStart = ls[0].StartTime; } catch { return; }
                if (DateTime.Now - lsStart < TimeSpan.FromSeconds(5)) return;
                _kickedGame = gamePid;   // one press per game run, even if scaling does not show up
                if (IsScaling(gameHwnd)) { Log.Write("lossless: Auto Scale started scaling by itself"); return; }
                var vk = KeyCode(Str(doc.Root, "Hotkey", "S"));
                if (vk == 0) { Log.Write("lossless: hotkey not understood, cannot start scaling"); return; }
                var mods = Str(doc.Root, "HotkeyModifierKeys", "Alt Control");
                Log.Write("lossless: not scaling, pressing its hotkey (" + mods + " + " + Str(doc.Root, "Hotkey", "S") + ")");
                Native.PressChord(vk, mods.Contains("Control"), mods.Contains("Alt"), mods.Contains("Shift"), mods.Contains("Windows"));
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(3000);
                    Log.Write("lossless: after hotkey, scaling: " + (IsScaling(gameHwnd) ? "yes" : "no") + " (front window " + (Native.GetForegroundWindow() == gameHwnd ? "is" : "is not") + " the game)");
                });
            }
            catch (Exception ex) { Log.Write("lossless: kick failed: " + ex.Message); }
            finally { foreach (var x in ls) x.Dispose(); }
        }

        /// <summary>Whether Auto Scale is on for this game.</summary>
        private static bool Auto(string gameExe)
        {
            try
            {
                if (!Installed) return false;
                var p = Find(Cached(), gameExe);
                return p != null && Bool(p, "AutoScale");
            }
            catch { return false; }
        }

        /// <summary>Whether Kick still has something to do for the game in front.</summary>
        public static bool Waits(int gamePid, string gameExe) { return _kickedGame != gamePid && Auto(gameExe); }

        /// <summary>Whether Auto Scale is on for any game.</summary>
        public static bool AnyAuto()
        {
            try { return Installed && Cached().Descendants("Profile").Any(p => Str(p, "Path", "").Length > 0 && Bool(p, "AutoScale")); }
            catch { return true; }   // cannot tell: stay
        }

        private static ushort KeyCode(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            if (name.Length == 1 && char.IsLetterOrDigit(name[0])) return char.ToUpperInvariant(name[0]);
            if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1])) return name[1];
            int f;
            if (name[0] == 'F' && int.TryParse(name.Substring(1), out f) && f >= 1 && f <= 24) return (ushort)(0x70 + f - 1);
            switch (name)
            {
                case "Home": return 0x24; case "End": return 0x23; case "Insert": return 0x2D; case "PageUp": return 0x21;
                case "PageDown": return 0x22; case "Scroll": return 0x91; case "Pause": return 0x13;
            }
            return 0;
        }

        // ------------------------------------------------------------------ process

        private static IEnumerable<Process> Running() { return Process.GetProcessesByName("LosslessScaling"); }

        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr l);
        private delegate bool EnumProc(IntPtr hwnd, IntPtr l);

        private static List<IntPtr> WindowsOf(int pid)
        {
            var list = new List<IntPtr>();
            EnumWindows((h, _) =>
            {
                uint owner;
                Native.GetWindowThreadProcessId(h, out owner);
                if (owner == pid && Native.GetWindow(h, Native.GW_OWNER) == IntPtr.Zero && Native.Text(h).Length > 0) list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        /// <summary>Closes it the way its tray menu's Exit does (WM_CLOSE goes to the tray, so the process is ended last).</summary>
        private static bool Close()
        {
            foreach (var p in Running())
                using (p)
                {
                    try
                    {
                        p.CloseMainWindow();
                        if (!p.WaitForExit(1500)) { p.Kill(); p.WaitForExit(5000); }
                    }
                    catch { }
                }
            return !Running().Any();
        }

        /// <summary>Starts it straight into the tray (-StartMinimized, its own startup switch); tucks a window away if one shows anyway.</summary>
        private static void Start()
        {
            var exe = Exe;
            if (exe == null) return;
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(exe, "-StartMinimized") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe), WindowStyle = ProcessWindowStyle.Minimized }))
                {
                    var pid = p.Id;
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        for (var i = 0; i < 200; i++)
                        {
                            Thread.Sleep(50);
                            var wins = WindowsOf(pid).Where(Native.IsWindowVisible).ToList();
                            if (wins.Count == 0) continue;
                            foreach (var w in wins) PostMessage(w, 0x0010 /* WM_CLOSE: to the tray */, IntPtr.Zero, IntPtr.Zero);
                            return;
                        }
                    });
                }
            }
            catch (Exception ex) { Log.Write("lossless: start failed: " + ex.Message); }
        }
    }
}
