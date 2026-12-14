using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace LibraryManager.Tasks
{
    /// <summary>The process list, added up per app. Listing only ever asks a process for its file name and app id; it is
    /// never opened for reading or writing memory, so anti-cheat has nothing to object to.</summary>
    internal sealed class Processes
    {
        private sealed class Proc
        {
            public int Pid, Parent, Session, Priority;
            public long Created, Cpu;
            public double Ram, CpuPct;
            public string Image, Path, Aumid;
            public bool Critical, Seen;
        }

        private sealed class Look { public string Name, Icon; }

        private static readonly HashSet<string> WindowsCore = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System", "Registry", "Secure System", "Memory Compression", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe",
            "lsass.exe", "lsaiso.exe", "svchost.exe", "dwm.exe", "fontdrvhost.exe", "sihost.exe", "ctfmon.exe", "SteamGridDB.Xbox.exe", "LibraryManagerHelper.exe"   // the widget itself
        };
        // Windows does not let a normal program read these files' own descriptions
        private static readonly Dictionary<string, string> KnownNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "svchost.exe", "Windows services" }, { "dwm.exe", "Desktop Window Manager" }, { "MsMpEng.exe", "Windows Defender" }, { "NisSrv.exe", "Windows Defender network" },
            { "csrss.exe", "Windows client runtime" }, { "lsass.exe", "Windows sign-in security" }, { "services.exe", "Windows service manager" },
            { "wininit.exe", "Windows start-up" }, { "winlogon.exe", "Windows sign-in" }, { "smss.exe", "Windows session manager" },
            { "fontdrvhost.exe", "Windows font driver" }, { "Memory Compression", "Compressed memory" }
        };
        private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

        private readonly string _icons;
        private readonly Dictionary<int, Proc> _procs = new Dictionary<int, Proc>();
        private readonly Dictionary<string, Look> _looks = new Dictionary<string, Look>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, List<Proc>> _groups = new Dictionary<string, List<Proc>>();
        private Dictionary<string, Row> _rows = new Dictionary<string, Row>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private int _bufSize = 1 << 20;
        private IntPtr _buf = Marshal.AllocHGlobal(1 << 20);

        public int Count { get { return _procs.Count; } }

        public Processes(string icons) { _icons = icons; Directory.CreateDirectory(icons); }

        public List<Row> Sample(Counters c)
        {
            Snapshot();
            var windows = WindowTitles();
            var groups = new Dictionary<string, List<Proc>>();
            foreach (var p in _procs.Values)
            {
                var key = KeyOf(Root(p));
                List<Proc> list;
                if (!groups.TryGetValue(key, out list)) groups[key] = list = new List<Proc>();
                list.Add(p);
            }

            var rows = new Dictionary<string, Row>();
            foreach (var g in groups)
            {
                g.Value.Sort((a, b) => a.Created.CompareTo(b.Created));
                var lead = g.Value.FirstOrDefault(p => KeyOf(p) == g.Key) ?? g.Value[0];
                string title = null;
                foreach (var p in g.Value) if (windows.TryGetValue(p.Pid, out title)) break;
                var look = LookOf(lead, title);
                var row = new Row
                {
                    Key = g.Key, Name = look.Name, Icon = look.Icon, Exe = lead.Image, Count = g.Value.Count, Priority = PriorityName(lead.Priority),
                    App = title != null || lead.Image.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase),
                    System = g.Value.Any(p => p.Session == 0 || p.Critical || WindowsCore.Contains(p.Image))
                };
                foreach (var p in g.Value)
                {
                    double v;
                    row.Cpu += p.CpuPct; row.Ram += p.Ram;
                    if (c.GpuByPid.TryGetValue(p.Pid, out v)) row.Gpu += v;
                    if (c.VramByPid.TryGetValue(p.Pid, out v)) row.Vram += v;
                }
                row.Cpu = Math.Round(Math.Min(100, row.Cpu), 1); row.Gpu = Math.Round(Math.Min(100, row.Gpu), 1);
                row.Ram = Math.Round(row.Ram, 1); row.Vram = Math.Round(row.Vram, 1);
                rows[g.Key] = row;
            }
            _groups = groups; _rows = rows;
            return rows.Values.ToList();
        }

        // ------------------------------------------------------------------ reading

        /// <summary>One system call that lists every process with its times and memory: no handles needed.</summary>
        private void Snapshot()
        {
            int needed, status;
            while ((status = Native.NtQuerySystemInformation(5, _buf, _bufSize, out needed)) == unchecked((int)0xC0000004))
            {
                _bufSize = needed + 65536;
                Marshal.FreeHGlobal(_buf);
                _buf = Marshal.AllocHGlobal(_bufSize);
            }
            if (status != 0) throw new Win32Exception("process list: 0x" + status.ToString("x8"));
            var elapsed = _clock.Elapsed.Ticks * (double)Environment.ProcessorCount;
            _clock.Restart();

            foreach (var p in _procs.Values) p.Seen = false;
            var at = _buf;
            while (true)
            {
                var next = Marshal.ReadInt32(at);
                var pid = (int)Marshal.ReadInt64(at, 80);
                if (pid != 0)
                {
                    var created = Marshal.ReadInt64(at, 32);
                    var cpu = Marshal.ReadInt64(at, 40) + Marshal.ReadInt64(at, 48);
                    Proc p;
                    if (!_procs.TryGetValue(pid, out p) || p.Created != created)
                    {
                        p = new Proc { Pid = pid, Created = created, Cpu = cpu, Parent = (int)Marshal.ReadInt64(at, 88), Session = Marshal.ReadInt32(at, 100) };
                        var len = Marshal.ReadInt16(at, 56) / 2;
                        p.Image = len > 0 ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(at, 64), len) : "System";
                        Identify(p);
                        _procs[pid] = p;
                    }
                    p.CpuPct = elapsed > 0 ? 100.0 * (cpu - p.Cpu) / elapsed : 0;
                    p.Cpu = cpu;
                    p.Ram = Marshal.ReadInt64(at, 8) / 1048576.0;   // private working set: the number Task Manager shows
                    p.Priority = Marshal.ReadInt32(at, 72);
                    p.Seen = true;
                }
                if (next == 0) break;
                at += next;
            }
            foreach (var gone in _procs.Values.Where(p => !p.Seen).Select(p => p.Pid).ToList()) _procs.Remove(gone);
        }

        private static void Identify(Proc p)
        {
            var h = Native.OpenProcess(Native.QueryLimited, false, p.Pid);
            if (h == IntPtr.Zero) return;
            try
            {
                var sb = new StringBuilder(1024); var n = sb.Capacity;
                if (Native.QueryFullProcessImageName(h, 0, sb, ref n)) p.Path = sb.ToString();
                var id = new StringBuilder(256); n = id.Capacity;
                if (Native.GetApplicationUserModelId(h, ref n, id) == 0) p.Aumid = id.ToString();
                bool critical;
                p.Critical = Native.IsProcessCritical(h, out critical) && critical;
            }
            finally { Native.CloseHandle(h); }
        }

        /// <summary>The file, or just its name where Windows hides the path (some services): services always count as one.</summary>
        private static string KeyOf(Proc p) { return (p.Image.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ? p.Image : p.Path ?? p.Image).ToLowerInvariant(); }

        /// <summary>The program a helper process belongs to: the furthest parent whose folder contains it (Steam's browser
        /// processes count as Steam; a game Steam started stays its own app).</summary>
        private Proc Root(Proc p)
        {
            if (p.Path == null || p.Path.StartsWith(WindowsDir, StringComparison.OrdinalIgnoreCase)) return p;
            Proc root = p, cur = p, up;
            for (var depth = 0; depth < 8; depth++)
            {
                if (!_procs.TryGetValue(cur.Parent, out up) || up.Created > cur.Created || up.Path == null) break;
                var dir = Path.GetDirectoryName(up.Path).TrimEnd('\\') + "\\";
                if (p.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && !p.Path.StartsWith(dir + "steamapps\\", StringComparison.OrdinalIgnoreCase)) root = up;
                cur = up;
            }
            return root;
        }

        /// <summary>Process ids that own a real window on the desktop or taskbar, with its title.</summary>
        private static Dictionary<int, string> WindowTitles()
        {
            var found = new Dictionary<int, string>();
            Native.EnumWindows((h, l) =>
            {
                if (!Native.IsWindowVisible(h) || Native.GetWindow(h, 4) != IntPtr.Zero) return true;
                if ((Native.GetWindowLong(h, -20) & 0x80) != 0) return true;                     // tool windows are not apps
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                var sb = new StringBuilder(256);
                if (Native.GetWindowText(h, sb, sb.Capacity) == 0) return true;
                var title = sb.ToString();
                int pid;
                Native.GetWindowThreadProcessId(h, out pid);
                sb.Clear();
                Native.GetClassName(h, sb, sb.Capacity);
                var cls = sb.ToString();
                if (cls == "Progman") return true;
                if (cls == "ApplicationFrameWindow")
                {
                    // A Store app's window belongs to a Windows host process; the app itself owns the window inside it.
                    var host = pid;
                    Native.EnumChildWindows(h, (child, _) =>
                    {
                        int cp;
                        Native.GetWindowThreadProcessId(child, out cp);
                        if (cp == host) return true;
                        pid = cp;
                        return false;
                    }, IntPtr.Zero);
                    if (pid == host) return true;
                }
                if (!found.ContainsKey(pid)) found[pid] = title;
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private static string PriorityName(int b)
        {
            return b >= 16 ? "realtime" : b >= 13 ? "high" : b >= 10 ? "above" : b >= 7 ? "normal" : b >= 5 ? "below" : "idle";
        }

        // ------------------------------------------------------------------ names and icons

        private Look LookOf(Proc p, string title)
        {
            var key = KeyOf(p);
            Look look;
            if (_looks.TryGetValue(key, out look)) return look;
            look = new Look { Name = NameOf(p, title) };
            _looks[key] = look;
            try { look.Icon = IconOf(p, key); }
            catch (Exception ex) { Log.Write("icon for " + p.Image + ": " + ex.Message); }
            return look;
        }

        private static string NameOf(Proc p, string title)
        {
            string known;
            if (KnownNames.TryGetValue(p.Image, out known)) return known;
            if (p.Aumid != null)
            {
                try
                {
                    string s;
                    Item("shell:AppsFolder\\" + p.Aumid).GetDisplayName(0, out s);
                    if (!string.IsNullOrWhiteSpace(s)) return s;
                }
                catch (Exception) { }   // an app Windows does not list: its file names it instead
            }
            if (p.Path != null)
            {
                try
                {
                    var d = (FileVersionInfo.GetVersionInfo(p.Path).FileDescription ?? "").Trim();
                    if (d.Length > 1 && !d.Equals("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase)) return d;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (!string.IsNullOrWhiteSpace(title)) return title;
            }
            return p.Image.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p.Image.Substring(0, p.Image.Length - 4) : p.Image;
        }

        private static Native.IShellItem Item(string path)
        {
            object o;
            Native.SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(Native.IShellItem).GUID, out o);
            return (Native.IShellItem)o;
        }

        private string IconOf(Proc p, string key)
        {
            if (p.Path == null) return null;
            var file = Hash(key) + ".png";
            var dest = Path.Combine(_icons, file);
            if (File.Exists(dest) && File.GetLastWriteTimeUtc(dest) > DateTime.UtcNow.AddDays(-14)) return file;
            Native.IShellItem item = null;
            if (p.Aumid != null) try { item = Item("shell:AppsFolder\\" + p.Aumid); } catch (Exception) { }
            if (item == null) item = Item(p.Path);
            const int BiggerOk = 0x1, IconOnly = 0x4;
            IntPtr bmp;
            if (((Native.IShellItemImageFactory)item).GetImage(new Native.SIZE { W = 48, H = 48 }, IconOnly | BiggerOk, out bmp) != 0) return null;
            var dc = Native.GetDC(IntPtr.Zero);
            try
            {
                int w, h;
                using (var probe = Image.FromHbitmap(bmp)) { w = probe.Width; h = probe.Height; }
                var info = new Native.BITMAPINFOHEADER { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
                var bits = new byte[w * h * 4];
                if (Native.GetDIBits(dc, bmp, 0, (uint)h, bits, ref info, 0) == 0) return null;
                using (var img = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
                {
                    var data = img.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                    Marshal.Copy(bits, 0, data.Scan0, bits.Length);
                    img.UnlockBits(data);
                    img.Save(dest, ImageFormat.Png);
                }
                return file;
            }
            finally { Native.ReleaseDC(IntPtr.Zero, dc); Native.DeleteObject(bmp); }
        }

        private static string Hash(string s)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s)), 0, 8).Replace("-", "").ToLowerInvariant();
        }

        // ------------------------------------------------------------------ actions

        public string End(string key)
        {
            List<Proc> list;
            if (key == null || !_groups.TryGetValue(key, out list)) return "It has already closed";
            var name = _rows[key].Name;
            if (_rows[key].System) return name + " is left alone: it is part of Windows or of this widget";
            int ended = 0, denied = 0;
            var refused = new List<Proc>();
            foreach (var p in list) With(p, Native.Terminate, h => { if (Native.TerminateProcess(h, 1)) ended++; else refused.Add(p); }, () => denied++);
            // Helpers often close by themselves the moment their parent goes, which also looks like a refusal: look again.
            if (refused.Count > 0) System.Threading.Thread.Sleep(250);
            foreach (var p in refused) With(p, Native.Terminate, h => { if (Native.TerminateProcess(h, 1)) ended++; else denied++; }, () => denied++);
            Log.Write("end " + key + ": " + ended + " ended, " + denied + " refused");
            if (denied == 0) return name + " ended";
            return ended > 0 ? name + " ended, except parts Windows protects" : "Windows would not end " + name + ": it runs as administrator or is protected";
        }

        public string SetPriority(string key, string value)
        {
            List<Proc> list;
            if (key == null || !_groups.TryGetValue(key, out list)) return "It has already closed";
            var name = _rows[key].Name;
            if (_rows[key].System) return name + " is left alone: it is part of Windows or of this widget";
            uint cls; string label;
            switch (value)
            {
                case "high": cls = 0x80; label = "high"; break;
                case "above": cls = 0x8000; label = "above normal"; break;
                case "normal": cls = 0x20; label = "normal"; break;
                case "below": cls = 0x4000; label = "below normal"; break;
                case "idle": cls = 0x40; label = "low"; break;
                default: return "Unknown priority";
            }
            int ok = 0, denied = 0;
            foreach (var p in list) With(p, Native.SetInformation, h => { if (Native.SetPriorityClass(h, cls)) ok++; else denied++; }, () => denied++);
            Log.Write("priority " + key + " " + value + ": " + ok + " set, " + denied + " refused");
            return ok > 0 ? name + " set to " + label + " priority" : "Windows would not change " + name + ": it runs as administrator or is protected";
        }

        /// <summary>Opens a process for one action, after checking it is still the one that was listed (Windows reuses ids).</summary>
        private static void With(Proc p, uint access, Action<IntPtr> act, Action denied)
        {
            var h = Native.OpenProcess(access | Native.QueryLimited, false, p.Pid);
            if (h == IntPtr.Zero) { if (Marshal.GetLastWin32Error() == 5) denied(); return; }
            try
            {
                long created, exited, kernel, user;
                if (Native.GetProcessTimes(h, out created, out exited, out kernel, out user) && created == p.Created && exited == 0) act(h);
            }
            finally { Native.CloseHandle(h); }
        }
    }
}
