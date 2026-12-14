using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;


namespace LibraryManager.Pads
{
    [DataContract] internal sealed class PadState
    {
        [DataMember(Name = "beat")] public long Beat;
        [DataMember(Name = "pads")] public List<Pad> Pads;
        [DataMember(Name = "note")] public string Note;
        [DataMember(Name = "noteId")] public long NoteId;
    }

    /// <summary>
    /// Works for the Controllers tab while it is on screen, like the other tabs' helpers: the widget touches "ping" and
    /// drops req-*.json in LocalState\Controllers, this program writes state.json there and exits soon after.
    /// </summary>
    internal static class Program
    {
        internal static int Start(string[] args)
        {
            var work = Work.Folder(args, "Controllers");
            if (work == null) return 2;
            Directory.CreateDirectory(work);

            using (var only = Work.Only("Pads", work))
            {
                if (only == null) return 0;
                Log.Init(Path.Combine(work, "controllers.log"));
                Work.Forget(work);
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
                    foreach (var r in Work.Requests<Request>(work))
                    {
                        if (r.Cmd == "exit") return;
                        var pad = pads.FirstOrDefault(p => p.Key == r.Key);
                        if (pad == null || !pad.Xbox) { Log.Write(r.Cmd + ": no such controller " + r.Key); continue; }
                        int player;
                        if (r.Cmd == "buzz") ThreadPool.QueueUserWorkItem(_ => { try { Log.Write("vibrate " + pad.Name + ": " + (PadList.Buzz(pad) ? "ok" : "refused") + ", widget: " + r.Value); } catch (Exception ex) { Log.Write("vibrate: " + ex.Message); } });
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
