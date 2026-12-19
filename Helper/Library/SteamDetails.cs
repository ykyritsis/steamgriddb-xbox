using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

using Microsoft.Win32;

namespace LibraryManager
{
    /// <summary>
    /// Keeps Steam's game details where the Xbox app reads them. The Xbox app knows one file, appcache\appinfo.vdf, and
    /// shows no Steam games when it is not there at its start. Newer Steam versions keep the same details in 256 files,
    /// appcache\appinfo\appinfo_00.vdf to _ff.vdf, and remove the one file each time Steam starts. This puts it back from
    /// those, with the program of games that Steam starts through a link (see SteamInstalls), and with the start option of
    /// games that only have options for Steam's branches (see ForEveryone). It writes nothing but that one file. Where
    /// Steam still keeps it itself, only these two things are changed, and only for such games that are installed.
    /// </summary>
    internal static class SteamDetails
    {
        private const uint NewMagic = 0x0756442A, OldMagic = 0x07564429;   // the second is the only one the Xbox app knows
        private const int HeaderBytes = 44;
        private static readonly Encoding Bytes = Encoding.GetEncoding(28591);   // one character per byte, so names stay as they are

        public static int Start(string[] args)
        {
            // "steam once <Steam folder>" is for tests: one go on that folder
            if (args.Length > 2 && args[1] == "once")
            {
                Console.WriteLine(Ensure(args[2]));
                return IsMissing(args[2]) ? 1 : 0;
            }

            var work = Work.Folder(args, "Steam");
            if (work == null) return 2;
            if (LibraryManager.Undo.IsOff) return 0;
            Directory.CreateDirectory(work);
            using (var only = Work.Only("Steam", work))
            {
                if (only == null) return 0;
                Closing.Listen();
                Log.Init(Path.Combine(work, "steam.log"));
                EaAddOn.Report(work);
                // Ubisoft's list is kept next to Steam's details, and also where there is no Steam
                var ubisoft = UbisoftList.IsHere ? new Thread(UbisoftList.Watch) { IsBackground = true } : null;
                ubisoft?.Start();
                var steam = Folder();
                if (steam != null)
                {
                    Log.Write("Xbox app " + XboxAppVersion() + ", Steam keeps its details in " + (IsSplit(steam) ? "many files" : "one file") + ", games installed: " + Installed(steam));
                    Watch(steam, work);
                }
                ubisoft?.Join();
            }
            return 0;
        }

        private static string XboxAppVersion()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                return key?.GetSubKeyNames().FirstOrDefault(n => n.StartsWith("Microsoft.GamingApp_"))?.Split('_')[1] ?? "unknown";
        }

        /// <summary>Where the Xbox app looks for Steam.</summary>
        public static string Folder()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
            {
                var path = (key?.GetValue("SteamPath") as string)?.Replace('/', '\\');
                return !string.IsNullOrEmpty(path) && Directory.Exists(Path.Combine(path, "appcache")) ? path : null;
            }
        }

        private static void Watch(string steam, string work)
        {
            using (var gone = new AutoResetEvent(true))
            using (var watcher = new FileSystemWatcher(Path.Combine(steam, "appcache"), "appinfo.vdf"))
            {
                watcher.Deleted += (s, e) => gone.Set();
                watcher.Renamed += (s, e) => gone.Set();
                watcher.Error += (s, e) => gone.Set();
                if (!IsSplit(steam)) { watcher.Changed += (s, e) => gone.Set(); watcher.Created += (s, e) => gone.Set(); }
                watcher.EnableRaisingEvents = true;
                var last = new Queue<DateTime>();
                var looked = DateTime.MinValue;
                while (true)
                {
                    // Once every half hour also for games that are new to Steam
                    gone.WaitOne(TimeSpan.FromMinutes(5));
                    if (LibraryManager.Undo.IsOff) return;
                    if (looked != DateTime.MinValue) EaAddOn.Report(work);
                    if (!IsSplit(steam))
                    {
                        // Steam has the one file itself, and writes it again with what it knows
                        looked = DateTime.UtcNow;
                        var added = Ensure(steam);
                        if (added == "wait") { Thread.Sleep(4000); gone.Set(); continue; }
                        // No game here needs it
                        if (added == "current" && !_needed) return;
                        if (added == "current") continue;
                        Log.Write(added);
                        GC.Collect();
                        last.Enqueue(looked);
                        while (looked - last.Peek() > TimeSpan.FromMinutes(30)) last.Dequeue();
                        if (last.Count > 6) { Log.Write("paused"); last.Clear(); Thread.Sleep(TimeSpan.FromMinutes(30)); }
                        continue;
                    }
                    if (!IsMissing(steam) && DateTime.UtcNow - looked < TimeSpan.FromMinutes(30) && Installed(steam) == _madeFor) continue;
                    looked = DateTime.UtcNow;
                    var result = Ensure(steam);
                    if (result == "current") continue;
                    Log.Write(result);
                    GC.Collect();
                    last.Enqueue(looked);
                    while (looked - last.Peek() > TimeSpan.FromMinutes(5)) last.Dequeue();
                    // Something keeps taking it away, or it cannot be made: not a fight to have
                    if (last.Count > 10) { Log.Write("paused"); last.Clear(); Thread.Sleep(TimeSpan.FromMinutes(20)); }
                    else if (IsMissing(steam)) { Thread.Sleep(3000); gone.Set(); }
                }
            }
        }

        // The games the file was made for: one installed since may be started through a link
        private static string _madeFor;

        // Whether an installed game is one to change something for, in the file Steam keeps itself; and what that was last looked at for
        private static bool _needed;
        private static string _lookedAt;

        private static string Installed(string steam) { return string.Join(",", SteamInstalls.Read(steam).Keys.OrderBy(id => id)); }

        private static string Target(string steam) { return Path.Combine(steam, "appcache", "appinfo.vdf"); }

        private static bool IsMissing(string steam) { return !File.Exists(Target(steam)); }

        private static FileInfo[] Parts(string steam)
        {
            var folder = new DirectoryInfo(Path.Combine(steam, "appcache", "appinfo"));
            return folder.Exists ? folder.GetFiles("appinfo_??.vdf").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToArray() : new FileInfo[0];
        }

        private static bool IsSplit(string steam) { try { return Parts(steam).Length > 0; } catch (IOException) { return true; } }

        /// <summary>Makes the one file when it is missing or older than the many. Never throws; the answer is for the log.</summary>
        public static string Ensure(string steam)
        {
            try
            {
                if (steam == null) return "no Steam";
                if (LibraryManager.Undo.IsOff) return "current";
                var parts = Parts(steam);
                if (parts.Length == 0) return EnsureInSteams(steam);
                var newest = parts.Max(p => p.LastWriteTimeUtc);
                var target = Target(steam);
                var missing = IsMissing(steam);
                var games = SteamInstalls.Read(steam);
                var installed = string.Join(",", games.Keys.OrderBy(id => id));
                // Not known after a start: then it is made once more, and nothing is written when it comes out the same
                if (!missing && installed == _madeFor && File.GetLastWriteTimeUtc(target) >= newest.AddSeconds(-2)) return "current";
                // Steam's own, newer file stays as it is
                if (!missing && File.GetLastWriteTimeUtc(target) > newest.AddSeconds(2)) return "current";

                int apps, failed, named;
                var made = Build(parts, games, out apps, out failed, out named);
                // Better the older one than one with holes
                if (apps == 0 || failed > 0 && !missing) return "error: " + failed + " of " + parts.Length + " files could not be read";

                _madeFor = installed;
                if (!missing && made.Length == new FileInfo(target).Length && made.SequenceEqual(File.ReadAllBytes(target))) return "current";

                var temp = target + ".xlm";
                File.WriteAllBytes(temp, made);
                // The age of what it was made from: when Steam writes the file itself again, its own is newer and stays
                File.SetLastWriteTimeUtc(temp, newest);
                if (File.Exists(target)) File.Delete(target);
                File.Move(temp, target);
                return "made, " + apps + " apps, " + named + " games given their program" + (failed > 0 ? ", " + failed + " files could not be read" : "");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is OverflowException)
            {
                return "error: " + ex.Message;
            }
        }

        /// <summary>
        /// Takes the file away again. Newer Steam versions do that themselves at every start and do not use it. Where Steam
        /// keeps its details in it, it is only removed when something was added here, and only while Steam is closed: Steam
        /// then makes a fresh one at its next start. False when there was nothing to take back.
        /// </summary>
        public static bool Undo(string steam, List<string> notes)
        {
            if (steam == null || IsMissing(steam)) return false;
            var target = Target(steam);
            var parts = Parts(steam);
            if (parts.Length > 0)
            {
                if (File.GetLastWriteTimeUtc(target) > parts.Max(p => p.LastWriteTimeUtc).AddSeconds(2)) return false;   // Steam's own
            }
            else
            {
                var text = Bytes.GetString(File.ReadAllBytes(target));
                if (!text.Contains(Branch) && !text.Contains("\0" + Plain + "\0")) return false;
                if (System.Diagnostics.Process.GetProcessesByName("steam").Length > 0)
                {
                    notes.Add("Steam is open, so its details file was left as it is. Close Steam and do this again");
                    return false;
                }
            }
            File.Delete(target);
            return true;
        }

        private static byte[] Build(FileInfo[] parts, Dictionary<uint, string> games, out int apps, out int failed, out int named)
        {
            var names = new Names();
            names.Id("appinfo");
            apps = failed = named = 0;
            using (var sha = SHA1.Create())
            using (var all = new MemoryStream(16 * 1024 * 1024))
            using (var w = new BinaryWriter(all))
            {
                w.Write(OldMagic);
                w.Write(1);
                w.Write(0L);   // where the names are, filled in below
                foreach (var part in parts)
                {
                    for (var attempt = 0; ; attempt++)
                    {
                        var start = all.Position;
                        var found = 0;
                        try
                        {
                            apps += Add(File.ReadAllBytes(part.FullName), w, names, sha, games, ref found);
                            named += found;
                            break;
                        }
                        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is UnauthorizedAccessException)
                        {
                            all.SetLength(start);
                            all.Position = start;
                            // Steam may have been in the middle of writing it
                            if (attempt < 2) { Thread.Sleep(200); continue; }
                            failed++;
                            break;
                        }
                    }
                }
                w.Write(0);   // no more apps
                var at = all.Position;
                w.Write(names.List.Count);
                foreach (var name in names.List) { w.Write(Bytes.GetBytes(name)); w.Write((byte)0); }
                all.Position = 8;
                w.Write(at);
                w.Flush();
                return all.ToArray();
            }
        }

        /// <summary>One of the 256: a header, a record per app, the names its data uses, and the data.</summary>
        private static int Add(byte[] b, BinaryWriter w, Names names, SHA1 sha, Dictionary<uint, string> games, ref int named)
        {
            if (b.Length < HeaderBytes || BitConverter.ToUInt32(b, 0) != NewMagic || BitConverter.ToInt32(b, 4) != 1) throw new InvalidDataException();
            int count = BitConverter.ToInt32(b, 16), recordBytes = BitConverter.ToInt32(b, 20), nameCount = BitConverter.ToInt32(b, 24), nameBytes = BitConverter.ToInt32(b, 28);
            int data = checked(HeaderBytes + recordBytes + nameBytes);
            if (count < 0 || recordBytes < 0 || nameBytes < 0 || data > b.Length) throw new InvalidDataException();

            var own = Bytes.GetString(b, HeaderBytes + recordBytes, nameBytes).Split('\0');
            if (own.Length < nameCount) throw new InvalidDataException();
            var ids = new int[nameCount];
            for (var i = 0; i < nameCount; i++) ids[i] = -1;

            int record = HeaderBytes, end = HeaderBytes + recordBytes;
            for (var i = 0; i < count; i++)
            {
                if (record + 53 > end) throw new InvalidDataException();
                int offset = BitConverter.ToInt32(b, record + 4), size = BitConverter.ToInt32(b, record + 8), rest = BitConverter.ToInt32(b, record + 12);
                int from = checked(data + offset), to = checked(from + size);
                if (offset < 0 || size < 21 || to > b.Length || rest < 37) throw new InvalidDataException();

                // The data begins with its own checksum
                var sum = sha.ComputeHash(b, from + 20, size - 20);
                for (var k = 0; k < 20; k++) if (sum[k] != b[from + k]) throw new InvalidDataException();

                var body = new byte[size - 20];
                Buffer.BlockCopy(b, from + 20, body, 0, body.Length);
                Rename(body, own, ids, names);

                string folder;
                if (games.TryGetValue(BitConverter.ToUInt32(b, record), out folder))
                {
                    if (Bytes.GetString(body).Contains(EaLink))
                    {
                        var program = SteamInstalls.EaProgram(folder);
                        if (program != null) { body = WithProgram(body, names, program) ?? body; named++; }
                    }
                    else if (ForEveryone(body, names, out body)) named++;
                }

                w.Write(b, record, 4);                  // app
                w.Write(60 + body.Length);              // bytes that follow
                w.Write(2);                             // state: complete
                w.Write(b, record + 20, 4);             // last updated
                w.Write(b, record + 24, 8);             // access token
                w.Write(b, record + 33, 20);            // checksum of the text form
                w.Write(b, record + 16, 4);             // change number
                w.Write(sha.ComputeHash(body));
                w.Write(body);
                record = checked(record + 16 + rest);
            }
            return count;
        }

        /// <summary>Each of the 256 numbers its names for itself; the one file has one list for all.</summary>
        private static void Rename(byte[] b, string[] own, int[] ids, Names names)
        {
            int p = 0, depth = 0;
            while (true)
            {
                var type = b[p++];
                if (type == 8 || type == 11) { if (--depth < 0) break; continue; }
                var key = BitConverter.ToInt32(b, p);
                if (ids[key] < 0) ids[key] = names.Id(own[key]);
                var id = ids[key];
                b[p++] = (byte)id; b[p++] = (byte)(id >> 8); b[p++] = (byte)(id >> 16); b[p++] = (byte)(id >> 24);
                switch (type)
                {
                    case 0: depth++; break;
                    case 1: while (b[p++] != 0) { } break;
                    case 2: case 3: case 4: case 6: p += 4; break;
                    case 7: case 10: p += 8; break;
                    default: throw new InvalidDataException();
                }
            }
            if (p != b.Length) throw new InvalidDataException();
        }

        // "steam2ea://launchgame/..." now, "link2ea://launchgame/..." in older ones
        private const string EaLink = "2ea://launchgame/";

        // A Steam beta branch nobody has. Steam passes over a start option that is only for another branch
        private const string Branch = "xbox-library-manager";

        // The key of a branch as the Xbox app does not know it. Steam writes "BetaKey" and reads both
        private const string Plain = "betakey";

        /// <summary>
        /// Steam lets a game have start options for beta branches only, and then calls its normal one "default", as STAR WARS
        /// Zero Company does. The Xbox app knows nothing of branches. Of the options for 64-bit Windows it takes one without a
        /// "config" at once, and else the first by kind (the normal ones before "option1" to "option3"), then by "BetaKey", then
        /// by program. When that one is for testers its program is not there, and the game is left out. So the branch key of
        /// the normal option gets the spelling the Xbox app passes over, which makes it the first. False when it takes the
        /// right one already, or there is none.
        /// </summary>
        private static bool ForEveryone(byte[] b, Names names, out byte[] made)
        {
            made = b;
            var options = new List<StartOption>();
            StartOption option = null;
            int p = 0, depth = 0;
            bool inLaunch = false;
            while (true)
            {
                var type = b[p++];
                if (type == 8 || type == 11)
                {
                    if (--depth < 0) break;
                    if (depth < 3) inLaunch = false;
                    continue;
                }
                var at = p;
                var key = names.List[BitConverter.ToInt32(b, p)];
                p += 4;
                if (type == 0)
                {
                    depth++;
                    if (depth == 3) inLaunch = key == "launch";
                    else if (inLaunch && depth == 4) options.Add(option = new StartOption());
                    else if (inLaunch && depth == 5 && key == "config") option.HasConfig = true;
                }
                else if (type == 1)
                {
                    var from = p;
                    while (b[p++] != 0) { }
                    if (!inLaunch || depth < 4) continue;
                    var text = Bytes.GetString(b, from, p - from - 1);
                    if (depth == 4 && key == "executable") option.Program = text;
                    else if (depth == 4 && key == "type") option.Kind = text;
                    else if (depth == 5 && key == "oslist") option.Windows = text.Length == 0 || text.Contains("windows");
                    else if (depth == 5 && key == "osarch") option.Is64 = text.Length == 0 || text.Contains("64");
                    else if (depth == 5 && key.Equals(Plain, StringComparison.OrdinalIgnoreCase))
                    {
                        if (key == Plain) option.Changed = true; else option.Branch = text;
                        option.KeyAt = at;
                        option.ForAll = text.Split(',').Any(t => t.Trim() == "default" || t.Trim() == "public");
                    }
                }
                else p += type == 7 || type == 10 ? 8 : 4;
            }

            var taken = options.Where(o => o.Windows && o.Is64 && (o.IsNormal || o.IsExtra)).ToList();
            if (taken.Count == 0 || taken.Any(o => o.IsNormal && !o.HasConfig)) return false;
            var first = taken.OrderBy(o => o.IsNormal ? 0 : 1).ThenBy(o => o.Branch, StringComparer.Ordinal).ThenBy(o => o.Program, StringComparer.Ordinal).First();
            if (first.Branch.Length == 0 || first.ForAll) return first.Changed && first.ForAll;
            var normal = taken.Where(o => o.IsNormal && o.ForAll).ToList();
            if (normal.Count == 0) return false;
            made = (byte[])b.Clone();
            foreach (var one in normal) BitConverter.GetBytes(names.Id(Plain)).CopyTo(made, one.KeyAt);
            return true;
        }

        private sealed class StartOption
        {
            public string Program = "", Kind = "", Branch = "";
            public bool HasConfig, Windows = true, Is64 = true, ForAll, Changed;
            public int KeyAt;
            public bool IsNormal { get { return Kind == "" || Kind == "default" || Kind == "none"; } }
            public bool IsExtra { get { return Kind == "option1" || Kind == "option2" || Kind == "option3"; } }
        }

        /// <summary>The data the Xbox app can use for an EA game; null when it is not started by a link or is right already.</summary>
        private static byte[] WithProgram(byte[] body, Names names, string program)
        {
            var text = Bytes.GetString(body);
            if (!text.Contains(EaLink)) return null;
            return text.Contains(Branch) ? Respell(body, names) : AddProgram(body, names, program);
        }

        /// <summary>
        /// Steam takes the added option over into its own files, and there writes its key as "BetaKey". That the Xbox app
        /// does read, so the option would not count for it any more. Null when the spelling is right.
        /// </summary>
        private static byte[] Respell(byte[] b, Names names)
        {
            int right = names.Id("betakey"), p = 0, depth = 0;
            byte[] made = null;
            while (true)
            {
                var type = b[p++];
                if (type == 8 || type == 11) { if (--depth < 0) return made; continue; }
                var at = p;
                p += 4;
                if (type == 0) depth++;
                else if (type == 1)
                {
                    var from = p;
                    while (b[p++] != 0) { }
                    if (p - from - 1 != Branch.Length || Bytes.GetString(b, from, Branch.Length) != Branch || BitConverter.ToInt32(b, at) == right) continue;
                    if (made == null) made = (byte[])b.Clone();
                    BitConverter.GetBytes(right).CopyTo(made, at);
                }
                else p += type == 7 || type == 10 ? 8 : 4;
            }
        }

        /// <summary>
        /// The same data with one more start option that names the program, for a branch of its own: the Xbox app finds the
        /// program through it, and Steam goes on starting the game through EA's link.
        /// The Xbox app takes the first option without a "config" at once, and of the others the first by name. So EA's link
        /// gets one that says what is true anyway: it is for Windows. It looks for "BetaKey" in exactly that spelling and so
        /// passes over "betakey", which to Steam is the same.
        /// </summary>
        private static byte[] AddProgram(byte[] b, Names names, string program)
        {
            int launch = names.Id("launch"), config = names.Id("config"), executable = names.Id("executable");
            // By name it has to come before "steam2ea://" and "link2ea://"
            if (string.CompareOrdinal(program, "link") >= 0) program = ".\\" + program;
            int p = 0, depth = 0, copied = 0;
            bool inLaunch = false, link = false, configured = false;
            using (var made = new MemoryStream(b.Length + 256))
            using (var w = new BinaryWriter(made))
            {
                while (true)
                {
                    var type = b[p++];
                    if (type == 8 || type == 11)
                    {
                        depth--;
                        if (depth < 0) break;
                        if (inLaunch && depth == 3 && link && !configured)
                        {
                            w.Write(b, copied, p - 1 - copied);
                            copied = p - 1;
                            Open(w, config); Text(w, names.Id("oslist"), "windows"); w.Write((byte)8);
                        }
                        if (depth < 3) inLaunch = false;
                        continue;
                    }
                    var key = BitConverter.ToInt32(b, p);
                    p += 4;
                    if (type == 0)
                    {
                        depth++;
                        if (depth == 3 && key == launch)
                        {
                            inLaunch = true;
                            w.Write(b, copied, p - copied);
                            copied = p;
                            Open(w, names.Id("99"));
                            Text(w, executable, program);
                            Open(w, config); Text(w, names.Id("betakey"), Branch); w.Write((byte)8);
                            w.Write((byte)8);
                        }
                        else if (inLaunch && depth == 4) link = configured = false;
                        else if (inLaunch && depth == 5 && key == config) configured = true;
                    }
                    else if (type == 1)
                    {
                        var from = p;
                        while (b[p++] != 0) { }
                        if (inLaunch && depth == 4 && key == executable) link = Bytes.GetString(b, from, p - from - 1).Contains(EaLink);
                    }
                    else p += type == 7 || type == 10 ? 8 : 4;
                }
                w.Write(b, copied, b.Length - copied);
                w.Flush();
                return made.ToArray();
            }
        }

        private static void Open(BinaryWriter w, int name) { w.Write((byte)0); w.Write(name); }

        private static void Text(BinaryWriter w, int name, string text) { w.Write((byte)1); w.Write(name); w.Write(Encoding.UTF8.GetBytes(text)); w.Write((byte)0); }

        /// <summary>
        /// Where Steam keeps the one file itself: adds the program of EA's games to it, makes the normal start option of some
        /// others plain, and leaves every other byte of their and the other games' data as Steam wrote it.
        /// </summary>
        private static string EnsureInSteams(string steam)
        {
            var games = SteamInstalls.Read(steam);
            var programs = EaPrograms(games);
            var target = new FileInfo(Target(steam));
            // Steam makes it again when it starts
            if (games.Count > 0 && !target.Exists) { _needed = true; return "current"; }
            if (games.Count == 0) { _needed = false; return "current"; }
            // Steam may still be writing it
            var written = target.LastWriteTimeUtc;
            if (DateTime.UtcNow - written < TimeSpan.FromSeconds(3) && DateTime.UtcNow >= written) return "wait";

            var looked = written.Ticks + " " + target.Length + " " + string.Join(",", games.Keys.OrderBy(id => id));
            if (looked == _lookedAt) return "current";

            var b = File.ReadAllBytes(target.FullName);
            _needed = programs.Count > 0;
            if (b.Length < 20 || BitConverter.ToUInt32(b, 0) != OldMagic) return "current";
            var table = checked((int)BitConverter.ToInt64(b, 8));
            var names = new Names(Bytes.GetString(b, table + 4, b.Length - table - 4).Split('\0').Take(BitConverter.ToInt32(b, table)));
            var named = 0;
            byte[] result;
            using (var sha = SHA1.Create())
            using (var made = new MemoryStream(b.Length + 4096))
            using (var w = new BinaryWriter(made))
            {
                int p = 16, copied = 0;
                for (uint app; (app = BitConverter.ToUInt32(b, p)) != 0;)
                {
                    int size = BitConverter.ToInt32(b, p + 4), next = checked(p + 8 + size);
                    string program;
                    if (size < 60 || next > table) throw new InvalidDataException();
                    if (games.ContainsKey(app))
                    {
                        var body = new byte[size - 60];
                        Buffer.BlockCopy(b, p + 68, body, 0, body.Length);
                        byte[] more = null;
                        if (programs.TryGetValue(app, out program)) more = WithProgram(body, names, program);
                        else if (ForEveryone(body, names, out more)) _needed = true;
                        if (more != null && !more.SequenceEqual(body))
                        {
                            w.Write(b, copied, p + 4 - copied);
                            w.Write(60 + more.Length);
                            w.Write(b, p + 8, 40);          // state, dates, token, and the checksum Steam compares with its server
                            w.Write(sha.ComputeHash(more));
                            w.Write(more);
                            copied = next;
                            named++;
                        }
                    }
                    p = next;
                }
                if (named == 0) { _lookedAt = looked; return "current"; }
                w.Write(b, copied, table - copied);
                var at = made.Position;
                w.Write(names.List.Count);
                foreach (var name in names.List) { w.Write(Bytes.GetBytes(name)); w.Write((byte)0); }
                made.Position = 8;
                w.Write(at);
                w.Flush();
                result = made.ToArray();
                Check(result, sha);
            }

            target.Refresh();
            if (target.LastWriteTimeUtc != written || target.Length != b.Length) return "wait";
            var temp = target.FullName + ".xlm";
            File.WriteAllBytes(temp, result);
            File.SetLastWriteTimeUtc(temp, written);
            File.Replace(temp, target.FullName, null);
            return "added to Steam's file, " + named + " games given their program";
        }

        /// <summary>Goes through the whole file once more. Throws when anything is not as Steam would have written it.</summary>
        private static void Check(byte[] b, SHA1 sha)
        {
            var table = checked((int)BitConverter.ToInt64(b, 8));
            var p = 16;
            while (BitConverter.ToUInt32(b, p) != 0)
            {
                var size = BitConverter.ToInt32(b, p + 4);
                if (size < 60 || p + 8 + size > table) throw new InvalidDataException();
                var sum = sha.ComputeHash(b, p + 68, size - 60);
                for (var k = 0; k < 20; k++) if (sum[k] != b[p + 48 + k]) throw new InvalidDataException();
                p += 8 + size;
            }
            if (p + 4 != table) throw new InvalidDataException();
        }

        private static Dictionary<uint, string> EaPrograms(Dictionary<uint, string> games)
        {
            return games.Select(g => new { g.Key, Program = SteamInstalls.EaProgram(g.Value) }).Where(g => g.Program != null).ToDictionary(g => g.Key, g => g.Program);
        }

        private sealed class Names
        {
            public readonly List<string> List = new List<string>();
            private readonly Dictionary<string, int> _ids = new Dictionary<string, int>(StringComparer.Ordinal);

            public Names() { }

            public Names(IEnumerable<string> all) { foreach (var name in all) { if (!_ids.ContainsKey(name)) _ids[name] = List.Count; List.Add(name); } }

            public int Id(string name)
            {
                int id;
                if (!_ids.TryGetValue(name, out id)) { id = _ids[name] = List.Count; List.Add(name); }
                return id;
            }
        }
    }
}
