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
    /// those, with the program of games that Steam starts through a link (see SteamInstalls). It writes nothing but that
    /// one file, and nothing at all where Steam still keeps it itself.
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
            Directory.CreateDirectory(work);
            using (var only = Work.Only("Steam", work))
            {
                if (only == null) return 0;
                Closing.Listen();
                Log.Init(Path.Combine(work, "steam.log"));
                Others(work);
                var steam = Folder();
                // The others need a look at sign-in and when the widget opens. Steam takes its file away while one plays
                if (steam != null && IsSplit(steam)) Watch(steam, work);
            }
            return 0;
        }

        /// <summary>The other launchers the Xbox app needs help with.</summary>
        private static void Others(string work)
        {
            var ubisoft = UbisoftList.Ensure();
            if (ubisoft != "current") Log.Write(ubisoft);
            EaAddOn.Report(work);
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
                watcher.EnableRaisingEvents = true;
                var last = new Queue<DateTime>();
                var looked = DateTime.MinValue;
                while (true)
                {
                    // Once every half hour also for games that are new to Steam
                    gone.WaitOne(TimeSpan.FromMinutes(5));
                    if (!IsSplit(steam)) return;   // Steam went back to the one file
                    if (looked != DateTime.MinValue) Others(work);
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
                var parts = Parts(steam);
                if (parts.Length == 0) return "current";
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
                return "made, " + apps + " apps, " + named + " EA games named" + (failed > 0 ? ", " + failed + " files could not be read" : "");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                return "error: " + ex.Message;
            }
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
                if (games.TryGetValue(BitConverter.ToUInt32(b, record), out folder) && Bytes.GetString(body).Contains(EaLink))
                {
                    var program = SteamInstalls.EaProgram(folder);
                    if (program != null) { body = Name(body, names, program); named++; }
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

        /// <summary>The same data with the program where EA's link was. Only texts that begin with the link change.</summary>
        private static byte[] Name(byte[] b, Names names, string program)
        {
            var executable = names.Id("executable");
            using (var made = new MemoryStream(b.Length + 256))
            {
                int p = 0, copied = 0, depth = 0;
                while (true)
                {
                    var type = b[p++];
                    if (type == 8 || type == 11) { if (--depth < 0) break; continue; }
                    var key = BitConverter.ToInt32(b, p);
                    p += 4;
                    if (type == 0) depth++;
                    else if (type == 1)
                    {
                        var from = p;
                        while (b[p++] != 0) { }
                        if (key != executable || !Bytes.GetString(b, from, p - from - 1).Contains(EaLink)) continue;
                        made.Write(b, copied, from - copied);
                        var text = Encoding.UTF8.GetBytes(program);
                        made.Write(text, 0, text.Length);
                        copied = p - 1;   // the end of the text stays
                    }
                    else p += type == 7 || type == 10 ? 8 : 4;
                }
                made.Write(b, copied, b.Length - copied);
                return made.ToArray();
            }
        }

        private sealed class Names
        {
            public readonly List<string> List = new List<string>();
            private readonly Dictionary<string, int> _ids = new Dictionary<string, int>(StringComparer.Ordinal);

            public int Id(string name)
            {
                int id;
                if (!_ids.TryGetValue(name, out id)) { id = _ids[name] = List.Count; List.Add(name); }
                return id;
            }
        }
    }
}
