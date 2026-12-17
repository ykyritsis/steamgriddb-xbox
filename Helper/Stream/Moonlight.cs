using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

using Microsoft.Win32;
using Native = LibraryManager.Tasks.Native;

namespace LibraryManager.Stream
{
    /// <summary>
    /// Everything that has to do with the Moonlight program on this device. It is used through its own command line and
    /// windows. Its saved certificate and key are never read.
    /// </summary>
    internal static class Moonlight
    {
        public static string RegistryPath = @"Software\Moonlight Game Streaming Project\Moonlight";

        private static readonly string[] Tools = { "Desktop", "Steam Big Picture", "Virtual Display", "Virtual Desktop", "Playnite" };

        public static bool IsTool(string name) { return Tools.Contains(name, StringComparer.OrdinalIgnoreCase); }

        // Only of use next to a stream that is already open
        private static readonly string[] Extras = { "Remote Input", "Remote Monitor", "Terminate" };

        private static volatile bool _listStop;

        /// <summary>Ends a list that is being read, so it is not in the way of a stream.</summary>
        public static void StopListing() { _listStop = true; }

        /// <summary>Call before starting a list, not inside it: a stop asked for while the program starts has to count.</summary>
        public static void AllowListing() { _listStop = false; }

        private static IntPtr _job;

        /// <summary>
        /// Windows closes this program when ours is gone, however that happens. The tab can be left, or the device put to sleep,
        /// in the middle of a list, and Moonlight then stays behind without a window and never stops by itself.
        /// </summary>
        private static void DieWithUs(Process p)
        {
            try
            {
                if (_job == IntPtr.Zero)
                {
                    _job = Native.CreateJobObject(IntPtr.Zero, null);
                    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION with only "kill on close" set
                    int size = IntPtr.Size == 8 ? 144 : 112;
                    var info = Marshal.AllocHGlobal(size);
                    for (var i = 0; i < size; i++) Marshal.WriteByte(info, i, 0);
                    Marshal.WriteInt32(info, 16, 0x2000);
                    if (!Native.SetInformationJobObject(_job, 9, info, size)) Log.Write("job: not set");
                    Marshal.FreeHGlobal(info);
                }
                if (!Native.AssignProcessToJobObject(_job, p.Handle)) Log.Write("job: not joined");
            }
            catch (InvalidOperationException) { }   // over already
        }

        /// <summary>Ends lists that earlier versions left behind. Only ours look like this; nobody else asks Moonlight for a list in this form.</summary>
        public static void ClearLeftLists()
        {
            foreach (var p in Process.GetProcessesByName("Moonlight"))
                using (p)
                {
                    var line = CommandLine(p.Id);
                    if (line == null || !System.Text.RegularExpressions.Regex.IsMatch(line, @"\blist [0-9A-Za-z-]+ --csv\s*$")) continue;
                    Stop(p);
                    Log.Write("ended a list that was left behind");
                }
        }

        private static string CommandLine(int pid)
        {
            var h = Native.OpenProcess(Native.QueryLimited, false, pid);
            if (h == IntPtr.Zero) return null;
            const int size = 70000;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                int needed;
                if (Native.NtQueryInformationProcess(h, 60, buffer, size, out needed) != 0) return null;
                return Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, IntPtr.Size), Marshal.ReadInt16(buffer) / 2);
            }
            finally { Marshal.FreeHGlobal(buffer); Native.CloseHandle(h); }
        }

        // ------------------------------------------------------------------ the program

        public static string Find(string last)
        {
            foreach (var p in Candidates(last))
                try { if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p; } catch (ArgumentException) { }
            return null;
        }

        private static IEnumerable<string> Candidates(string last)
        {
            const string exe = "Moonlight.exe", folder = "Moonlight Game Streaming";
            yield return last;
            foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") })
                if (!string.IsNullOrEmpty(root)) yield return Path.Combine(root, folder, exe);

            // Installed somewhere else
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                foreach (var key in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                    using (var list = hive.OpenSubKey(key))
                        if (list != null) foreach (var name in list.GetSubKeyNames())
                            using (var app = list.OpenSubKey(name))
                            {
                                var title = app == null ? null : app.GetValue("DisplayName") as string;
                                var place = app == null ? null : app.GetValue("InstallLocation") as string;
                                if (title != null && title.StartsWith("Moonlight", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(place)) yield return Path.Combine(place.Trim('"'), exe);
                            }

            // The portable version is found by itself once it has been opened
            foreach (var p in Process.GetProcessesByName("Moonlight"))
                using (p) yield return PathOf(p.Id);
        }

        private static string PathOf(int pid)
        {
            var h = Native.OpenProcess(Native.QueryLimited, false, pid);
            if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); var n = sb.Capacity; return Native.QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; }
            finally { Native.CloseHandle(h); }
        }

        public static string Version(string path)
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(path);
                return v.FileMajorPart == 0 ? null : v.FileMajorPart + "." + v.FileMinorPart + (v.FileBuildPart > 0 ? "." + v.FileBuildPart : "");
            }
            catch (IOException) { return null; }
        }

        /// <summary>The quality set in Moonlight itself, shown where the player has not chosen another.</summary>
        public static Quality Own()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                if (k == null) return new Quality();
                int w = Number(k, "width"), h = Number(k, "height");
                return new Quality { Size = w > 0 && h > 0 ? w + "x" + h : null, Fps = Number(k, "fps"), Kbps = Number(k, "bitrate"), Hdr = Flag(k, "hdr") ? "on" : "off", Stats = Flag(k, "showperfoverlay") ? "on" : "off",
                    Vrr = (k.GetValue("enablevrr") != null ? Flag(k, "enablevrr") && Flag(k, "vsync") : k.GetValue("vsync") != null && !Flag(k, "vsync")) ? "on" : "off" };
            }
        }

        /// <summary>A build of Moonlight that has VRR as a setting of its own (Nonary's). It needs V-Sync on, where the normal one needs it off.</summary>
        public static bool HasVrr
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RegistryPath)) return k != null && k.GetValue("enablevrr") != null; }
        }

        public static bool FullColour
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RegistryPath)) return k != null && Flag(k, "yuv444"); }
        }

        /// <summary>Whether Moonlight changes its bitrate along with the resolution and frame rate. It does until the player moves its slider.</summary>
        public static bool AdjustsBitrate
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RegistryPath)) return k == null || k.GetValue("autoadjustbitrate") == null || Flag(k, "autoadjustbitrate"); }
        }

        private static int Number(RegistryKey k, string name) { int n; return int.TryParse(Convert.ToString(k.GetValue(name)), out n) ? n : 0; }
        private static bool Flag(RegistryKey k, string name) { return string.Equals(Convert.ToString(k.GetValue(name)), "true", StringComparison.OrdinalIgnoreCase); }

        // ------------------------------------------------------------------ the PCs it knows

        public static List<Host> Hosts()
        {
            var found = new List<Host>();
            using (var hosts = Registry.CurrentUser.OpenSubKey(RegistryPath + @"\hosts"))
                if (hosts != null) foreach (var name in hosts.GetSubKeyNames())
                    using (var k = hosts.OpenSubKey(name))
                    {
                        var id = k == null ? null : k.GetValue("uuid") as string;
                        if (string.IsNullOrEmpty(id) || !id.All(c => char.IsLetterOrDigit(c) || c == '-')) continue;   // it goes on command lines
                        int order; int.TryParse(name, out order);
                        var port = Number(k, "localport");
                        found.Add(new Host
                        {
                            Id = id, Name = k.GetValue("hostname") as string ?? "PC", Order = order, Port = port > 0 && port < 65536 ? port : 47989,
                            Paired = (Convert.ToString(k.GetValue("srvcert")) ?? "").Length > 20,   // only whether there is one
                            Mac = Mac(k.GetValue("mac") as string),
                            // The router may have given the PC a new address since: Moonlight keeps the latest, and the name helps too
                            Addresses = new[] { "localaddress", "manualaddress", "hostname", "remoteaddress" }.Select(n => k.GetValue(n) as string)
                                .Where(a => !string.IsNullOrEmpty(a) && Uri.CheckHostName(a) != UriHostNameType.Unknown).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                        });
                    }
            return found;
        }

        // Moonlight keeps it as text, one character for every byte
        private static byte[] Mac(string text)
        {
            const string start = "@ByteArray(";
            if (text == null || !text.StartsWith(start, StringComparison.Ordinal) || !text.EndsWith(")", StringComparison.Ordinal)) return null;
            var mac = text.Substring(start.Length, text.Length - start.Length - 1);
            return mac.Length == 6 && mac.All(c => c < 256) && mac.Any(c => c != 0) ? mac.Select(c => (byte)c).ToArray() : null;
        }

        // ------------------------------------------------------------------ the games on a PC

        /// <summary>Names as Moonlight saved them: what it prints has lost letters that are not in the system's code page.</summary>
        private static Dictionary<long, string> Names(string host)
        {
            var names = new Dictionary<long, string>();
            using (var hosts = Registry.CurrentUser.OpenSubKey(RegistryPath + @"\hosts"))
                if (hosts != null) foreach (var n in hosts.GetSubKeyNames())
                    using (var k = hosts.OpenSubKey(n))
                        if (k != null && string.Equals(k.GetValue("uuid") as string, host, StringComparison.OrdinalIgnoreCase))
                            using (var apps = k.OpenSubKey("apps"))
                                if (apps != null) foreach (var a in apps.GetSubKeyNames())
                                    using (var app = apps.OpenSubKey(a))
                                    {
                                        long id;
                                        var name = app == null ? null : app.GetValue("name") as string;
                                        if (name != null && long.TryParse(Convert.ToString(app.GetValue("id")), out id)) names[id] = name;
                                    }
            return names;
        }

        public static string NameOf(string host, long id) { string name; return Names(host).TryGetValue(id, out name) ? name : null; }

        /// <summary>
        /// Asks Moonlight for the PC's games; nothing is shown on screen. Moonlight writes down the games at once and then
        /// waits for every picture, so what it has written is passed on meanwhile.
        /// </summary>
        public static List<Game> List(string exe, string host, string artFolder, Action<List<Game>> known, out string error)
        {
            error = null;
            var start = new ProcessStartInfo(exe, "list " + host + " --csv") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.Default };
            string text;
            using (var p = Process.Start(start))
            {
                DieWithUs(p);
                var output = p.StandardOutput.ReadToEndAsync();
                p.StandardError.ReadToEndAsync();
                string last = Key(Saved(host, artFolder)), before = last;
                for (var i = 1; i <= 300 && !_listStop && !p.WaitForExit(100); i++)
                {
                    if (i % 10 != 0) continue;
                    var now = Saved(host, artFolder);
                    string key = Key(now), seen = before;
                    before = key;
                    // Twice the same: it can be in the middle of writing them down
                    if (now.Count == 0 || key == last || key != seen) continue;
                    last = key;
                    known(now);
                }
                if (!p.HasExited)
                {
                    // It waits for every cover picture, and the PC can take very long over one. What it got so far is kept
                    try { p.Kill(); } catch (InvalidOperationException) { }
                    Log.Write(_listStop ? "list stopped for something else" : "list not finished after 30 s, using the saved one");
                    var saved = Saved(host, artFolder);
                    if (saved.Count == 0) error = "Moonlight did not answer";
                    return saved.Count == 0 ? null : saved;
                }
                p.WaitForExit();
                text = output.Wait(3000) ? output.Result : "";
                if (p.ExitCode != 0) { error = "Moonlight could not read the games"; Log.Write("list failed, code " + p.ExitCode); return null; }
            }

            var names = Names(host);
            var games = new List<Game>();
            foreach (var line in text.Split('\n').Skip(1))
            {
                var f = Fields(line.Trim());
                long id;
                if (f.Count < 7 || !long.TryParse(f[1], out id) || f[4] == "true") continue;   // hidden in Moonlight
                string name;
                if (!names.TryGetValue(id, out name)) name = f[0];
                if (name.Length == 0 || name.Contains("\"") || name.EndsWith("\\", StringComparison.Ordinal)) continue;   // cannot be passed on safely
                games.Add(new Game { Id = id, Name = name, Hdr = f[2] == "true", Tool = Tools.Contains(name, StringComparer.OrdinalIgnoreCase), Art = Thumbnail(f[6], id, artFolder) });
            }
            return Sorted(games);
        }

        private static string Key(List<Game> games) { return string.Join("|", games.Select(g => g.Id + g.Name)); }

        private static List<Game> Sorted(List<Game> games)
        {
            return games.Where(g => !Extras.Contains(g.Name, StringComparer.OrdinalIgnoreCase)).OrderBy(g => g.Tool).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>The games as Moonlight itself remembers them, with the pictures it has. Takes no time and starts nothing.</summary>
        public static List<Game> Saved(string host, string artFolder)
        {
            var games = new List<Game>();
            var pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Moonlight Game Streaming Project\Moonlight\cache\boxart", host);
            using (var hosts = Registry.CurrentUser.OpenSubKey(RegistryPath + @"\hosts"))
                if (hosts != null) foreach (var n in hosts.GetSubKeyNames())
                    using (var apps = hosts.OpenSubKey(n + @"\apps"))
                    using (var h = hosts.OpenSubKey(n))
                        if (apps != null && string.Equals(h.GetValue("uuid") as string, host, StringComparison.OrdinalIgnoreCase)) foreach (var a in apps.GetSubKeyNames())
                            using (var k = apps.OpenSubKey(a))
                            {
                                var name = k.GetValue("name") as string;
                                long id;
                                if (string.IsNullOrEmpty(name) || name.Contains("\"") || name.EndsWith("\\", StringComparison.Ordinal) || !long.TryParse(Convert.ToString(k.GetValue("id")), out id) || Flag(k, "hidden")) continue;
                                games.Add(new Game { Id = id, Name = name, Hdr = Flag(k, "hdr"), Tool = Tools.Contains(name, StringComparer.OrdinalIgnoreCase), Art = Thumbnail(new Uri(Path.Combine(pictures, id + ".png")).AbsoluteUri, id, artFolder) });
                            }
            return Sorted(games);
        }

        private static List<string> Fields(string line)
        {
            var fields = new List<string>();
            var field = new StringBuilder();
            var quoted = false;
            foreach (var c in line)
            {
                if (c == '"') quoted = !quoted;
                else if (c == ',' && !quoted) { fields.Add(field.ToString()); field.Clear(); }
                else field.Append(c);
            }
            fields.Add(field.ToString());
            return fields;
        }

        /// <summary>Moonlight's pictures are about a megabyte each; the tab needs them small.</summary>
        private static string Thumbnail(string url, long id, string folder)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != "file" || uri.IsUnc) return null;
            try
            {
                var source = new FileInfo(uri.LocalPath);
                if (!source.Exists || source.Length > 20000000) return null;
                var name = id + "-" + source.LastWriteTimeUtc.Ticks.ToString("x") + ".jpg";
                var target = Path.Combine(folder, name);
                if (File.Exists(target)) return name;
                Directory.CreateDirectory(folder);
                foreach (var old in Directory.GetFiles(folder, id + "-*.jpg")) try { File.Delete(old); } catch (IOException) { }
                using (var image = Image.FromFile(source.FullName))
                using (var small = new Bitmap(240, 320))
                using (var g = Graphics.FromImage(small))
                {
                    var scale = Math.Max(240.0 / image.Width, 320.0 / image.Height);
                    float w = (float)(image.Width * scale), h = (float)(image.Height * scale);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.Clear(Color.FromArgb(0x23, 0x24, 0x28));
                    g.DrawImage(image, (240 - w) / 2, (320 - h) / 2, w, h);
                    small.Save(target, ImageFormat.Jpeg);
                }
                return name;
            }
            catch (Exception ex) when (ex is IOException || ex is OutOfMemoryException || ex is ExternalException || ex is UnauthorizedAccessException) { return null; }
        }

        // ------------------------------------------------------------------ the stream

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

        /// <summary>The window Moonlight draws the stream in, whoever started it. Its other windows are of another kind.</summary>
        public static IntPtr StreamWindow()
        {
            var ids = new HashSet<int>();
            foreach (var p in Process.GetProcessesByName("Moonlight")) using (p) ids.Add(p.Id);
            if (ids.Count == 0) return IntPtr.Zero;
            var found = IntPtr.Zero;
            Native.EnumWindows((h, l) =>
            {
                int pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (!ids.Contains(pid) || !Native.IsWindowVisible(h)) return true;
                var sb = new StringBuilder(64);
                GetClassName(h, sb, 64);
                if (sb.ToString() != "SDL_app") return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>Disconnects, the way closing its window does. Everything stays open on the PC.</summary>
        public static bool End()
        {
            var w = StreamWindow();
            if (w == IntPtr.Zero) return true;
            PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero);
            for (var i = 0; i < 60; i++)
            {
                Thread.Sleep(100);
                if (StreamWindow() == IntPtr.Zero) return true;
            }
            return false;
        }

        /// <summary>
        /// Makes sure nothing streams here any more: politely first, then by force. Also while it is still connecting, when there is
        /// no stream window to close yet. True when something had to be stopped.
        /// </summary>
        public static bool ForceEnd(string player)
        {
            var window = StreamWindow() != IntPtr.Zero;
            var hung = window && !End();
            // The player goes by itself once its stream is over
            for (var i = 0; window && !hung && i < 15 && Players(player).Count > 0; i++) Thread.Sleep(100);
            var stopped = window;
            foreach (var p in Players(player)) using (p) { Stop(p); stopped = true; }
            int owner = 0;
            if (hung) Native.GetWindowThreadProcessId(StreamWindow(), out owner);
            foreach (var p in Process.GetProcessesByName("Moonlight"))
                using (p)
                    if (p.Id == owner || System.Text.RegularExpressions.Regex.IsMatch(CommandLine(p.Id) ?? "", @"\bstream [0-9A-Za-z-]+ "))
                    {
                        Stop(p);
                        stopped = true;
                        Log.Write("Moonlight closed by force");
                    }
            return stopped;
        }

        private static List<Process> Players(string path)
        {
            var found = new List<Process>();
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
                if (string.Equals(PathOf(p.Id), path, StringComparison.OrdinalIgnoreCase)) found.Add(p); else p.Dispose();
            return found;
        }

        // ------------------------------------------------------------------ Moonlight's own shortcuts

        private const int Control = 0x1D0011, Alt = 0x380012, Shift = 0x2A0010, S = 0x1F0053, K = 0x25004B, F4 = 0x3E0073;   // scan code and key


        /// <summary>Presses keys in the stream's window only, whatever is in front.</summary>
        internal static void Press(IntPtr window, params int[] keys)
        {
            foreach (var k in keys) PostMessage(window, 0x100, (IntPtr)(k & 0xFFFF), (IntPtr)(1 | (k & 0xFF0000)));
            foreach (var k in keys.Reverse()) PostMessage(window, 0x101, (IntPtr)(k & 0xFFFF), (IntPtr)unchecked((int)0xC0000001 | (k & 0xFF0000)));
        }

        /// <summary>Counts a line in the log Moonlight is writing now: the only way to know that it did something.</summary>
        private static int Logged(string text, DateTime since = default(DateTime))
        {
            try
            {
                // Since a moment: every log from then on, because the stream's own is followed by that of the command that ends it
                var logs = new DirectoryInfo(Path.GetTempPath()).GetFiles("Moonlight-*.log").OrderByDescending(f => f.CreationTimeUtc);
                var n = 0;
                foreach (var log in since == default(DateTime) ? logs.Take(1) : logs.TakeWhile(f => f.CreationTimeUtc >= since))
                    using (var reader = new StreamReader(new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                        for (var line = reader.ReadLine(); line != null; line = reader.ReadLine()) if (line.Contains(text)) n++;
                return n;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return 0; }
        }

        /// <summary>Whether the PC closed the stream since then because what it streamed is over, rather than this side leaving it open.</summary>
        public static bool EndedByPc(DateTime since) { return Logged("termination reason: 0x80030023", since) > 0; }

        /// <summary>Whether the PC opened something new for the stream started then, rather than going back to what was open.</summary>
        public static bool OpenedNew(DateTime since) { return Logged("<gamesession>", since) > 0; }

        /// <summary>Whether the PC went back to what was open already.</summary>
        public static bool WentBack(DateTime since) { return Logged("<resume>", since) > 0; }

        /// <summary>The PC answered and opened it, but picture, sound and buttons could not get through: they travel another way (UDP).</summary>
        public static bool Blocked(DateTime since) { return Logged("Failed to establish ENet connection", since) > 0; }

        private static bool Shortcut(string logged, params int[] keys)
        {
            var w = StreamWindow();
            if (w == IntPtr.Zero) return false;
            var before = Logged(logged);
            Press(w, keys);
            for (var i = 0; i < 12; i++) { Thread.Sleep(100); if (Logged(logged) > before) return true; }
            return false;
        }

        /// <summary>Shows or hides the statistics in the open stream.</summary>
        public static bool ToggleStats() { return Shortcut("stats toggle combo", Control, Alt, Shift, S); }

        /// <summary>
        /// Presses Alt+F4 in the game on the PC. The PC can lose track of a game that starts slowly and then leaves it running
        /// when told to quit, but this reaches whatever is being played. Moonlight only passes Alt+F4 on while it captures
        /// system keys; otherwise that would close the stream.
        /// </summary>
        public static bool CloseGame()
        {
            bool captures;
            using (var k = Registry.CurrentUser.OpenSubKey(RegistryPath)) captures = k != null && Number(k, "capturesyskeys") != 0;
            if (!captures && !Shortcut("keyboard grab toggle combo", Control, Alt, Shift, K)) return false;
            var w = StreamWindow();
            if (w == IntPtr.Zero) return false;
            Press(w, Alt, F4);
            return true;
        }

        /// <summary>
        /// Closes the game on the PC with Moonlight's own command, which also gives the PC its own screen back. Null when the PC
        /// confirmed it. While a game is still starting the PC can take minutes to get round to it, and
        /// Moonlight gives up before that, so this asks again: the PC only says yes once nothing is open any more.
        /// </summary>
        public static string Quit(string exe, string host, int seconds = 240)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            for (var attempt = 1; DateTime.UtcNow < until; attempt++)
            {
                var asked = DateTime.UtcNow;
                using (var p = Process.Start(new ProcessStartInfo(exe, "quit " + host) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized }))
                {
                    if (p == null) return "Moonlight did not start";
                    for (var i = 0; i < 150; i++)
                    {
                        var left = p.WaitForExit(200);
                        // Some builds keep their window open after the PC has agreed
                        if (Logged("<cancel>1", asked) > 0 || left && p.ExitCode == 0)
                        {
                            if (!left && !p.WaitForExit(1000)) Stop(p);
                            if (attempt > 1) Log.Write("quit: confirmed at attempt " + attempt);
                            return null;
                        }
                        if (left) break;
                    }
                    Stop(p);
                }
                Log.Write("quit: no answer yet, attempt " + attempt);
                Thread.Sleep(1500);
            }
            return "The PC has not confirmed yet. The game can still close by itself";
        }

        private static void Stop(Process p)
        {
            try { if (!p.HasExited) p.Kill(); } catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
        }

        /// <summary>Game Bar is in front when the widget starts a stream, so the stream has to be brought forward.</summary>
        public static void BringForward()
        {
            var w = StreamWindow();
            if (w == IntPtr.Zero || GetForegroundWindow() == w) return;
            // F24: Windows only lets the program with the last key press do this
            keybd_event(0x87, 0, 0, UIntPtr.Zero);
            keybd_event(0x87, 0, 2, UIntPtr.Zero);
            SetForegroundWindow(w);
        }
    }
}
