using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace LibraryManager.Tasks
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
            _work = Work.Folder(args, "Agent");
            if (_work == null) return 2;
            Directory.CreateDirectory(_work);
            Log.Init(Path.Combine(_work, "agent.log"));
            using (var only = Work.Only("Tasks", _work))
            {
                if (only == null) return 0;   // already running: the widget just reads its state
                Log.Write("agent " + typeof(Program).Assembly.GetName().Version.ToString(3) + " started");
                Run();
                Log.Write("agent stopped");
            }
            return 0;
        }

        private static void Run()
        {
            var counters = new Counters();
            var procs = new Processes(Path.Combine(_work, "icons"));
            Work.Forget(_work);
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
                    foreach (var r in Work.Requests<Request>(_work))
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
}
