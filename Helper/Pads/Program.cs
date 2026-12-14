using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;

using TaskWidget.Agent;

namespace LibraryManager.Pads
{
    [DataContract] internal sealed class PadState
    {
        [DataMember(Name = "beat")] public long Beat;
        [DataMember(Name = "pads")] public List<Pad> Pads;
        [DataMember(Name = "note")] public string Note;
        [DataMember(Name = "noteId")] public long NoteId;
    }

    [DataContract] internal sealed class PadRequest
    {
        [DataMember(Name = "cmd")] public string Cmd;
        [DataMember(Name = "key")] public string Key;
        [DataMember(Name = "value")] public string Value;
    }

    /// <summary>
    /// Works for the Controllers tab while it is on screen, like the other tabs' helpers: the widget touches "ping" and
    /// drops req-*.json in LocalState\Controllers, this program writes state.json there and exits soon after.
    /// </summary>
    internal static class Program
    {
        internal static int Start(string[] args)
        {
            var at = Array.IndexOf(args, "--dir");   // for tests
            var work = at >= 0 && at + 1 < args.Length ? args[at + 1] : Stream.Program.PackageFolder("Controllers");
            if (work == null) return 2;
            Directory.CreateDirectory(work);

            bool created;
            using (new Mutex(true, "Local\\LibraryManagerPads" + (work.IndexOf("LibraryManager.Test", StringComparison.OrdinalIgnoreCase) >= 0 ? "Test" : ""), out created))
            {
                if (!created) return 0;
                Log.Init(Path.Combine(work, "controllers.log"));
                foreach (var old in Directory.GetFiles(work, "req-*")) File.Delete(old);
                Run(work);
            }
            return 0;
        }

        private static void Run(string work)
        {
            var list = new PadList();
            var pads = new List<Pad>();
            var ping = Path.Combine(work, "ping");
            DateTime started = DateTime.UtcNow, due = DateTime.MinValue;
            string note = null, seen = null;
            long noteId = 0;
            var errors = 0;
            while (true)
            {
                var last = File.GetLastWriteTimeUtc(ping);
                var quiet = DateTime.UtcNow - (last < started ? started : last);
                if (quiet > TimeSpan.FromSeconds(12)) return;
                var watched = quiet < TimeSpan.FromSeconds(4);
                try
                {
                    foreach (var f in Directory.GetFiles(work, "req-*.json").OrderBy(x => x, StringComparer.Ordinal))
                    {
                        // Gone before it is read: a damaged one must not come back every time
                        var text = File.ReadAllText(f);
                        File.Delete(f);
                        var r = Json.Read<PadRequest>(text);
                        if (r != null && r.Cmd == "exit") return;
                        var pad = r == null ? null : pads.FirstOrDefault(p => p.Key == r.Key);
                        if (pad == null || !pad.Xbox) continue;
                        int player;
                        if (r.Cmd == "buzz") ThreadPool.QueueUserWorkItem(_ => { try { PadList.Buzz(pad); } catch (Exception ex) { Log.Write("buzz: " + ex.Message); } });
                        else if (r.Cmd == "player" && int.TryParse(r.Value, out player) && player >= 1 && player <= 4)
                        {
                            var ok = PadList.SetPlayer(pad, player, pads);
                            Log.Write(pad.Name + " to player " + player + ": " + (ok ? "ok" : "refused"));
                            note = ok ? "Games you start from now on use this order" : "Windows did not change the number of " + pad.Name;
                            noteId = Json.Now();
                        }
                        due = DateTime.MinValue;
                    }
                    if (watched && DateTime.UtcNow >= due)
                    {
                        due = DateTime.UtcNow.AddSeconds(1);
                        pads = list.Look();
                        var now = string.Join("; ", pads.Select(p => p.Player + " " + p.Name + " (" + p.Link + " " + p.Vendor.ToString("x4") + ":" + p.Product.ToString("x4") + ", battery " + p.Battery + "/" + p.Level + ")"));
                        if (now != seen) Log.Write("connected: " + (seen = now));
                        Json.Save(Path.Combine(work, "state.json"), new PadState { Beat = Json.Now(), Pads = pads, Note = note, NoteId = noteId });
                    }
                }
                catch (Exception ex) { if (errors++ < 20) Log.Write("loop: " + ex); }
                Thread.Sleep(watched ? 100 : 400);
            }
        }
    }
}
