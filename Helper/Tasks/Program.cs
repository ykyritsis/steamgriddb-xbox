using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace TaskWidget.Agent
{
    /// <summary>
    /// Reads the process list and hardware load for the Task Manager widget, and ends or reprioritises what the player
    /// picks. The widget is sandboxed and can do neither. They talk through files in the package's LocalState\Agent:
    /// the widget touches "ping" while it is on screen and drops req-*.json; this program writes state.json every second.
    /// With no ping it stops sampling, and after a minute it exits: nothing runs while you play with the widget closed.
    /// </summary>
    internal static class Program
    {
        private const int HistoryLength = 60;
        private static readonly Dictionary<string, Queue<double>> History = new Dictionary<string, Queue<double>>();
        private static string _work, _note;
        private static long _noteId;

        [STAThread]
        internal static int Start(string[] args)
        {
            // "--dir <folder>" runs outside the package for testing.
            var at = Array.IndexOf(args, "--dir");
            _work = at >= 0 && at + 1 < args.Length ? args[at + 1] : PackageFolder();
            if (_work == null) return 2;
            Directory.CreateDirectory(_work);
            Log.Init(Path.Combine(_work, "agent.log"));
            bool created;
            using (new Mutex(true, at >= 0 ? "Local\\LibraryManagerTasksTest" : "Local\\LibraryManagerTasks", out created))
            {
                if (!created) return 0;   // already running: the widget just reads its state
                Log.Write("agent " + typeof(Program).Assembly.GetName().Version.ToString(3) + " started");
                Run();
                Log.Write("agent stopped");
            }
            return 0;
        }

        private static string PackageFolder()
        {
            var n = 0;
            Native.GetCurrentPackageFamilyName(ref n, null);
            if (n == 0) return null;
            var sb = new StringBuilder(n);
            if (Native.GetCurrentPackageFamilyName(ref n, sb) != 0) return null;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", sb.ToString(), "LocalState", "Agent");
        }

        private static void Run()
        {
            var counters = new Counters();
            var procs = new Processes(Path.Combine(_work, "icons"));
            foreach (var old in Directory.GetFiles(_work, "req-*")) File.Delete(old);   // never act on a press from an earlier session
            var ping = Path.Combine(_work, "ping");
            var started = DateTime.UtcNow;
            var due = DateTime.MinValue;
            var errors = 0;
            while (true)
            {
                var last = File.GetLastWriteTimeUtc(ping);
                if (last < started) last = started;
                var quietFor = DateTime.UtcNow - last;
                if (quietFor > TimeSpan.FromMinutes(1)) return;
                var watched = quietFor < TimeSpan.FromSeconds(5);
                try
                {
                    var acted = false;
                    foreach (var r in Requests())
                    {
                        if (r.Cmd == "quit") return;
                        _note = r.Cmd == "end" ? procs.End(r.Key) : r.Cmd == "priority" ? procs.SetPriority(r.Key, r.Value) : null;
                        _noteId = r.Id;
                        acted = true;
                    }
                    if (watched && (acted || DateTime.UtcNow >= due))
                    {
                        if (acted) Thread.Sleep(150);   // let Windows finish closing it, so the list is already right
                        due = DateTime.UtcNow.AddSeconds(1);
                        Json.Save(Path.Combine(_work, "state.json"), Build(counters, procs));
                    }
                }
                catch (Exception ex) { if (errors++ < 20) Log.Write("loop: " + ex); }
                Thread.Sleep(watched ? 100 : 400);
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

        private static State Build(Counters c, Processes procs)
        {
            c.Sample();
            var rows = procs.Sample(c);
            Keep("cpu", c.Cpu); Keep("gpu", c.Gpu); Keep("ram", c.Ram); Keep("vram", c.Vram); Keep("disk", c.Disk); Keep("net", c.Net);
            return new State
            {
                Beat = Json.Now(), Cpu = c.Cpu, Gpu = c.Gpu, Ram = c.Ram, Vram = c.Vram, Disk = c.Disk, Net = c.Net, DiskBps = c.DiskBps,
                RamUsed = c.RamUsed, RamTotal = c.RamTotal, VramUsed = c.VramUsed, VramTotal = c.VramTotal, Ghz = c.Ghz,
                CpuName = c.CpuName, GpuName = c.GpuName, Rows = rows, Apps = rows.Count(r => r.App), Processes = procs.Count,
                History = History.ToDictionary(h => h.Key, h => h.Value.ToArray()), Note = _note, NoteId = _noteId
            };
        }

        private static void Keep(string key, double v)
        {
            Queue<double> q;
            if (!History.TryGetValue(key, out q)) History[key] = q = new Queue<double>();
            q.Enqueue(Math.Round(v, 1));
            while (q.Count > HistoryLength) q.Dequeue();
        }
    }

    internal static class Log
    {
        private static string _path;

        public static void Init(string path)
        {
            _path = path;
            try { if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path); } catch (IOException) { }
        }

        public static void Write(string text)
        {
            try { File.AppendAllText(_path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine); } catch (IOException) { }
        }
    }
}
