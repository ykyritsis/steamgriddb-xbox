using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;


namespace LibraryManager.Stream
{
    /// <summary>
    /// What a streamed game's cover in the Xbox app starts: wakes the PC when it is asleep, opens the game in Moonlight
    /// and waits until the stream is over, so the Xbox app comes back afterwards and counts the time played.
    /// </summary>
    internal static class Player
    {
        public static string Arguments(string host, string pc, string name) { return "play --host " + host + " --pc \"" + pc.Replace("\"", "") + "\" --name \"" + name + "\""; }

        internal static int Start(string[] args)
        {
            Func<string, string> option = n => { var i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; };
            string id = option("--host"), pc = option("--pc"), name = option("--name");
            if (id == null || name == null || name.Contains("\"")) return 2;
            if (option("--root") != null) Places.Root = option("--root");
            if (option("--registry") != null) Moonlight.RegistryPath = option("--registry");
            Directory.CreateDirectory(Places.Root);
            Log.Init(Path.Combine(Places.Root, "player.log"));

            var settings = Places.Load();
            var exe = option("--client") ?? Moonlight.Find(settings.Client);
            if (exe == null) return Splash.Tell(name, "Moonlight is not installed on this device", null);

            var host = Reach(id, pc, settings);
            if (host == null)
            {
                string problem = null;
                using (var splash = new Splash(name, "Waking " + (pc ?? "your PC")))
                {
                    splash.Run(stop =>
                    {
                        var clock = Stopwatch.StartNew();
                        while (!stop.IsCancellationRequested && clock.Elapsed.TotalSeconds < 75)
                        {
                            var known = Known(id, pc, settings);
                            if (known.Length == 0) { problem = "Moonlight does not know this PC any more"; break; }
                            if (known.All(h => h.Mac == null)) problem = (pc ?? "The PC") + " is off, and cannot be woken from here";
                            foreach (var h in known.Where(h => h.Mac != null)) Pc.Wake(h.Mac);
                            host = Reach(id, pc, settings);
                            if (host != null) { problem = null; break; }
                            if (problem != null) break;
                            stop.WaitHandle.WaitOne(1000);
                        }
                    });
                    if (host == null && splash.Cancelled) return 0;
                }
                if (host == null) return Splash.Tell(name, problem ?? (pc ?? "The PC") + " did not wake up", problem == null ? "Check that Wake-on-LAN is on, or turn the PC on" : null);
            }

            return Play(exe, host, name);
        }

        // Reinstalling Sunshine gives the PC a new identity; a cover made before that still finds it by its name
        private static Host[] Known(string id, string pc, Settings settings)
        {
            // Another port is another streaming program on the same PC, not this one reinstalled
            var hosts = Moonlight.Hosts();
            var exact = hosts.FirstOrDefault(h => h.Id == id);
            var all = hosts.Where(h => h.Paired && (h.Id == id || pc != null && string.Equals(h.Name, pc, StringComparison.OrdinalIgnoreCase) && (exact == null || h.Port == exact.Port))).ToArray();
            string mac;
            foreach (var h in all) if (settings.Macs.TryGetValue(h.Id, out mac)) h.Mac = Pc.Parse(mac) ?? h.Mac;
            return all;
        }

        private static Host Reach(string id, string pc, Settings settings)
        {
            var known = Known(id, pc, settings);
            Task.WaitAll(known.Select(h => Task.Run(() => Pc.Ask(h, 1200))).ToArray());
            return known.Where(h => h.Online).OrderByDescending(h => h.Id == id).ThenByDescending(h => h.Order).FirstOrDefault();
        }

        private static int Play(string exe, Host host, string name)
        {
            FileStream session = null;
            Places.EndLater = null;
            try
            {
                try
                {
                    // Gone by itself when this program ends, however that happens
                    session = new FileStream(Places.SessionFile, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete, 4096, FileOptions.DeleteOnClose);
                    var json = System.Text.Encoding.UTF8.GetBytes("{\"id\":0,\"name\":" + Quote(name) + ",\"since\":" + Json.Now() + ",\"host\":" + Quote(host.Id) + "}");
                    session.Write(json, 0, json.Length);
                    session.Flush();
                }
                catch (IOException) { }

                File.Delete(Places.AgainFile);
                for (; ; )
                {
                    var clock = Stopwatch.StartNew();
                    var started = DateTime.UtcNow;
                    var shown = false;
                    Log.Write("stream " + name + Places.Load().Quality.Arguments());
                    using (var p = Process.Start(new ProcessStartInfo(exe, "stream " + host.Id + " \"" + name + "\"" + Places.Load().Quality.Arguments()) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }))
                    {
                        Task.Run(() => { for (var i = 0; i < 100; i++) { Thread.Sleep(200); if (Moonlight.StreamWindow() != IntPtr.Zero) { shown = true; Places.Open = new Session { Name = name, Host = host.Id, Since = Json.Now() }; Thread.Sleep(300); Moonlight.BringForward(); return; } } });
                        p.WaitForExit();
                        Log.Write("over after " + (int)clock.Elapsed.TotalSeconds + " s, code " + p.ExitCode);
                    }
                    if (Moonlight.EndedByPc(started)) Places.Open = null;
                    if (!shown)
                    {
                        File.Delete(Places.AgainFile);
                        return Failed(exe, host, name, started);
                    }
                    // The widget closes the stream to apply other settings, and asks for it back with this file
                    if (!File.Exists(Places.AgainFile)) return 0;
                    File.Delete(Places.AgainFile);
                    Thread.Sleep(600);
                }
            }
            finally { if (session != null) session.Dispose(); }
        }

        /// <summary>
        /// No picture came. The PC may have opened it all the same, with its own screen off: what it opened just now is closed
        /// again, and what was open before stays on the tab, where it can be ended.
        /// </summary>
        private static int Failed(string exe, Host host, string name, DateTime started)
        {
            bool opened = Moonlight.OpenedNew(started), blocked = Moonlight.Blocked(started);
            Log.Write("no picture" + (opened ? ", opened on the PC" : Moonlight.WentBack(started) ? ", was open on the PC" : "") + (blocked ? ", video blocked" : ""));
            if (opened || Moonlight.WentBack(started))
            {
                var before = Places.Open;
                Places.Open = new Session { Name = name, Host = host.Id, Since = before != null && before.Host == host.Id ? before.Since : Json.Now() };
            }
            if (opened)
            {
                var problem = Moonlight.Quit(exe, host.Id, 30);
                Log.Write("closed again: " + (problem ?? "confirmed"));
                if (problem == null) Places.Open = null;
            }
            // Left by the player before the PC answered
            if (!opened && !blocked) return 1;
            return blocked ? Splash.Tell(name, host.Name + " answers, but the picture does not get through", "Check it for a mobile hotspot, VPN or firewall") : Splash.Tell(name, "The stream did not start", null);
        }

        private static string Quote(string s) { return new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(s); }
    }

    /// <summary>Fills the screen while the PC wakes up, so a pressed cover never seems to do nothing.</summary>
    internal sealed class Splash : Form
    {
        [StructLayout(LayoutKind.Sequential)] private struct Pad { public uint Packet; public ushort Buttons; public byte L, R; public short Lx, Ly, Rx, Ry; }
        [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint user, out Pad state);

        private readonly string _title;
        private string _text, _hint;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 33 };
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private bool _waiting = true, _wasDown = true;

        public bool Cancelled { get { return _cancel.IsCancellationRequested; } }

        public Splash(string title, string text)
        {
            _title = title; _text = text; _hint = "B  Cancel";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            BackColor = Color.FromArgb(0x14, 0x15, 0x17);
            DoubleBuffered = true;
            Text = title;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape || !_waiting) Stop(); };
            MouseClick += (s, e) => { if (!_waiting) Stop(); };
            _timer.Tick += (s, e) => { if (Pressed()) Stop(); else if (!_waiting && _clock.Elapsed.TotalSeconds > 12) Stop(); else Invalidate(); };
            Shown += (s, e) => { Activate(); _timer.Start(); Cursor.Hide(); };
        }

        private void Stop() { _cancel.Cancel(); Close(); }

        private bool Pressed()
        {
            var down = false;
            try { for (uint i = 0; i < 4; i++) { Pad p; if (XInputGetState(i, out p) == 0 && (p.Buttons & (_waiting ? 0x2000 : 0xF000)) != 0) down = true; } }
            catch (DllNotFoundException) { }
            // The press that opened the cover may still be held
            var pressed = down && !_wasDown;
            _wasDown = down;
            return pressed;
        }

        /// <summary>Shows this while the work runs.</summary>
        public void Run(Action<CancellationToken> work)
        {
            Shown += (s, e) => Task.Run(() => { try { work(_cancel.Token); } catch (Exception ex) { Log.Write("wake: " + ex); } finally { try { BeginInvoke((Action)Close); } catch (InvalidOperationException) { } } });
            Application.Run(this);
        }

        /// <summary>Says what went wrong, until a button is pressed or a few seconds have passed.</summary>
        public static int Tell(string title, string text, string more)
        {
            Log.Write(title + ": " + text);
            using (var s = new Splash(title, text) { _waiting = false, _hint = more ?? "Press any button" }) Application.Run(s);
            return 1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float u = Math.Min(Width, Height * 1.6f) / 100f, y = Height / 2f;
            using (var center = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
            using (var icons = new Font("Segoe MDL2 Assets", 5.4f * u, GraphicsUnit.Pixel))
            using (var big = new Font("Segoe UI Semibold", 2.6f * u, GraphicsUnit.Pixel))
            using (var normal = new Font("Segoe UI", 1.7f * u, GraphicsUnit.Pixel))
            using (var green = new SolidBrush(Color.FromArgb(0x6C, 0xCB, 0x6E)))
            using (var amber = new SolidBrush(Color.FromArgb(0xE0, 0xB0, 0x60)))
            using (var muted = new SolidBrush(Color.FromArgb(0x9A, 0x9C, 0xA1)))
            {
                g.DrawString(_waiting ? "" : "", icons, _waiting ? green : amber, new RectangleF(0, y - 13 * u, Width, 7 * u), center);
                g.DrawString(_title, big, Brushes.White, new RectangleF(0, y - 5 * u, Width, 4 * u), center);
                g.DrawString(_text, normal, muted, new RectangleF(0, y - 0.6f * u, Width, 3 * u), center);
                if (_waiting)
                {
                    // A short bar running from side to side
                    float w = 22 * u, x = (Width - w) / 2, part = 6 * u, at = (float)((1 - Math.Cos(_clock.Elapsed.TotalSeconds * 2.4)) / 2) * (w - part);
                    using (var line = new SolidBrush(Color.FromArgb(0x33, 0x35, 0x3A))) g.FillRectangle(line, x, y + 4 * u, w, 0.35f * u);
                    g.FillRectangle(green, x + at, y + 4 * u, part, 0.35f * u);
                }
                g.DrawString(_hint, normal, muted, new RectangleF(0, Height - 7 * u, Width, 3 * u), center);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _timer.Dispose(); _cancel.Dispose(); Cursor.Show(); }
            base.Dispose(disposing);
        }
    }
}
