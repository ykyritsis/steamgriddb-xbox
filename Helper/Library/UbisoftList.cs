using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace LibraryManager
{
    /// <summary>
    /// The list the Xbox app reads Ubisoft's games from: cache\configuration\configurations. Ubisoft Connect has moved to a
    /// file of another kind (configurations.vdat) that the Xbox app does not know, so the games installed with Ubisoft
    /// Connect are missing from it. This writes the small list the Xbox app looks for, from Windows' own records of what is
    /// installed. Where Ubisoft's old list was left behind, what is in it stays, and only the games it misses are added.
    /// </summary>
    internal static class UbisoftList
    {
        private const string Installs = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher", Uninstall = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Uplay Install ";
        private const string Mark = "# made by Xbox Library Manager";

        private static string Cache { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Ubisoft Game Launcher\cache\configuration"); } }

        /// <summary>Never throws; the answer is for the log.</summary>
        public static string Ensure(string folder = null)
        {
            try
            {
                if (folder == null && LibraryManager.Undo.IsOff) return "current";
                folder = folder ?? Cache;
                if (!File.Exists(Path.Combine(folder, "configurations.vdat"))) return "current";
                var target = Path.Combine(folder, "configurations");
                var old = File.Exists(target) ? Patiently(() => File.ReadAllBytes(target)) : null;
                // What Ubisoft wrote itself before it moved to the other file. One that cannot be read stays as it is
                var theirs = old == null ? new List<byte[]>() : Entries(old);
                if (theirs == null) return "current";
                theirs.RemoveAll(e => Encoding.UTF8.GetString(e).Contains(Mark));
                var known = new HashSet<uint>(theirs.Select(Id));

                var listed = old == null ? "" : Encoding.UTF8.GetString(old);
                var games = 0;
                byte[] made;
                using (var all = new MemoryStream())
                {
                    foreach (var game in theirs) Field(all, 1, game);
                    foreach (var game in Games(listed).Where(g => !known.Contains(Id(g)))) { Field(all, 1, game); games++; }
                    made = all.ToArray();
                }
                if (games == 0 && old == null || old != null && made.SequenceEqual(old)) return "current";
                Patiently(() => Write(target, made));
                return "Ubisoft list made, " + games + " games";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is ArgumentException)
            {
                return "error: Ubisoft: " + ex.Message;
            }
        }

        /// <summary>Takes the games added here out again. What Ubisoft wrote itself stays. False when there was nothing of ours.</summary>
        public static bool Undo(string folder = null)
        {
            var target = Path.Combine(folder ?? Cache, "configurations");
            if (!File.Exists(target)) return false;
            var all = Entries(Patiently(() => File.ReadAllBytes(target)));
            if (all == null || all.RemoveAll(e => Encoding.UTF8.GetString(e).Contains(Mark)) == 0) return false;
            if (all.Count == 0) { File.Delete(target); return true; }
            using (var theirs = new MemoryStream())
            {
                foreach (var game in all) Field(theirs, 1, game);
                return Patiently(() => Write(target, theirs.ToArray()));
            }
        }

        /// <summary>
        /// Into the same file: the running Xbox app then shows a new game within seconds, and it does not notice a file that
        /// takes the other's place.
        /// </summary>
        private static bool Write(string target, byte[] made)
        {
            using (var file = new FileStream(target, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
            {
                file.Write(made, 0, made.Length);
                file.SetLength(made.Length);
            }
            return true;
        }

        /// <summary>The Xbox app may have the file open at that moment.</summary>
        private static T Patiently<T>(Func<T> act)
        {
            for (var left = 12; ; left--)
            {
                try { return act(); }
                catch (IOException) when (left > 0) { Thread.Sleep(400); }
            }
        }

        public static bool IsHere { get { try { return File.Exists(Path.Combine(Cache, "configurations.vdat")); } catch (System.Security.SecurityException) { return false; } } }

        // A game is still being downloaded, so it has to be looked at again soon. One that was cancelled looks the same
        private static bool _pending;

        /// <summary>Keeps the list right for as long as the helper runs: at once when Ubisoft Connect installs or removes a game.</summary>
        public static void Watch()
        {
            using (var changed = new AutoResetEvent(false))
            {
                var last = "";
                while (!LibraryManager.Undo.IsOff)
                {
                    changed.Reset();   // closing the key below says "changed" too
                    // Asked for before the look, so nothing falls in between. Without it there is still the look every five minutes
                    using (var key = Open())
                    {
                        var told = key != null && RegNotifyChangeKeyValue(key.Handle, true, 1 | 4, changed.SafeWaitHandle, true) == 0;
                        var result = Ensure();
                        if (result != "current" && result != last) Log.Write(result);
                        last = result.StartsWith("error", StringComparison.Ordinal) ? result : "";
                        var wait = TimeSpan.FromSeconds(last.Length > 0 ? 10 : _pending ? 20 : 300);
                        if (told) changed.WaitOne(wait); else Thread.Sleep(wait);
                    }
                    Thread.Sleep(1000);   // Ubisoft Connect writes several values
                }
            }
        }

        private static RegistryKey Open()
        {
            try { return Registry.LocalMachine.OpenSubKey(Installs); }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException) { return null; }
        }

        [DllImport("advapi32.dll")]
        private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool below, int what, SafeWaitHandle told, bool later);

        /// <summary>Ubisoft Connect downloads into a folder of its own and moves the files when all are there.</summary>
        private static bool IsDownloading(string folder)
        {
            var staged = Path.Combine(folder, "uplay_download");
            return Directory.Exists(staged) && Directory.EnumerateFileSystemEntries(staged).Any();
        }

        private static IEnumerable<byte[]> Games(string listed)
        {
            _pending = false;
            using (var launcher = Registry.LocalMachine.OpenSubKey(Installs))
            using (var installs = launcher?.OpenSubKey("Installs"))
            {
                if (installs == null) yield break;
                foreach (var name in installs.GetSubKeyNames().OrderBy(n => n, StringComparer.Ordinal))
                {
                    uint id;
                    string folder, title, icon;
                    if (!uint.TryParse(name, out id)) continue;
                    using (var key = installs.OpenSubKey(name)) folder = ((key?.GetValue("InstallDir") as string) ?? "").Replace('/', '\\').TrimEnd('\\');
                    // Bought on Steam: the Xbox app has those from Steam already
                    if (folder.Length == 0 || !Directory.Exists(folder) || folder.IndexOf(@"\steamapps\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    using (var key = Registry.LocalMachine.OpenSubKey(Uninstall + name))
                    {
                        title = (key?.GetValue("DisplayName") as string) ?? Path.GetFileName(folder);
                        icon = Path.GetFileName(((key?.GetValue("DisplayIcon") as string) ?? "").Replace('/', '\\'));
                    }
                    var program = SteamInstalls.LargestProgram(folder, 4);
                    // One that is listed already is only being updated, and stays
                    if (IsDownloading(folder))
                    {
                        _pending = true;
                        if (program == null || listed.IndexOf("relative: " + program + "\n", StringComparison.Ordinal) < 0) continue;
                    }
                    if (program == null) continue;

                    // The Xbox app looks for "relative:" up to ".exe" and "icon_image:" up to ".ico", and for no more
                    var text = new StringBuilder("version: 2.0\n" + Mark + "\nroot:\n  name: ").Append(title.Replace("\n", " ")).Append('\n');
                    if (icon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) text.Append("  icon_image: ").Append(icon).Append('\n');
                    text.Append("  start_game:\n    online:\n      executables:\n        - path:\n            relative: ").Append(program).Append('\n');
                    using (var game = new MemoryStream())
                    {
                        Number(game, 1 << 3); Number(game, id);
                        Number(game, 2 << 3); Number(game, id);
                        Field(game, 3, Encoding.UTF8.GetBytes(text.ToString()));
                        yield return game.ToArray();
                    }
                }
            }
        }

        /// <summary>The games in a list: each is field 1. Null when it is something else.</summary>
        private static List<byte[]> Entries(byte[] list)
        {
            var found = new List<byte[]>();
            for (var at = 0; at < list.Length;)
            {
                ulong tag, length;
                if (!Read(list, ref at, out tag) || tag != (1 << 3 | 2) || !Read(list, ref at, out length) || length > (ulong)(list.Length - at)) return null;
                found.Add(list.Skip(at).Take((int)length).ToArray());
                at += (int)length;
            }
            return found;
        }

        /// <summary>A game's number for installing, which is also its name in Windows' records. It comes first.</summary>
        private static uint Id(byte[] game)
        {
            var at = 0;
            ulong tag, id;
            return Read(game, ref at, out tag) && tag == 1 << 3 && Read(game, ref at, out id) ? (uint)id : 0;
        }

        private static bool Read(byte[] from, ref int at, out ulong value)
        {
            value = 0;
            for (var shift = 0; at < from.Length && shift < 64; shift += 7)
            {
                var b = from[at++];
                value |= (ulong)(b & 127) << shift;
                if (b < 128) return true;
            }
            return false;
        }

        private static void Field(System.IO.Stream to, uint field, byte[] value)
        {
            Number(to, field << 3 | 2);
            Number(to, (uint)value.Length);
            to.Write(value, 0, value.Length);
        }

        private static void Number(System.IO.Stream to, uint value)
        {
            while (value > 127) { to.WriteByte((byte)(value | 128)); value >>= 7; }
            to.WriteByte((byte)value);
        }
    }
}
