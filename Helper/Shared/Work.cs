using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;

namespace LibraryManager
{
    /// <summary>What the widget asks of a helper.</summary>
    [DataContract]
    public sealed class Request
    {
        [DataMember(Name = "id")] public long Id;
        [DataMember(Name = "cmd")] public string Cmd;
        [DataMember(Name = "key")] public string Key;
        [DataMember(Name = "value")] public string Value;
    }

    /// <summary>
    /// The folder a helper shares with the widget: the widget drops req-*.json there and touches a file while it looks,
    /// the helper writes state.json.
    /// </summary>
    internal static class Work
    {
        /// <summary>The folder after "--dir" (for tests), or LocalState\job of the package this runs in. Null outside a package.</summary>
        public static string Folder(string[] args, string job)
        {
            var at = Array.FindIndex(args, a => a.Equals("--dir", StringComparison.OrdinalIgnoreCase));
            if (at >= 0 && at + 1 < args.Length) return args[at + 1];
            var n = 0;
            GetCurrentPackageFamilyName(ref n, null);
            if (n == 0) return null;
            var name = new StringBuilder(n);
            return GetCurrentPackageFamilyName(ref n, name) != 0 ? null
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", name.ToString(), "LocalState", job);
        }

        /// <summary>Holds the place of the one helper of its kind, or returns null when another has it. A test never takes the real one's.</summary>
        public static Mutex Only(string kind, string folder)
        {
            bool created;
            var m = new Mutex(true, "Local\\LibraryManager" + kind + (folder.IndexOf(@"\Packages\SteamGridDB", StringComparison.OrdinalIgnoreCase) >= 0 ? "" : "Test"), out created);
            if (created) return m;
            m.Dispose();
            return null;
        }

        /// <summary>
        /// Throws away what was asked in an earlier session: nobody expects that press to do something now. A press of the
        /// last seconds was made while the helper was starting, and counts.
        /// </summary>
        public static void Forget(string folder)
        {
            foreach (var f in Directory.GetFiles(folder, "req-*")) if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromSeconds(20)) Remove(f);
        }

        /// <summary>What was asked since the last time, oldest first. A damaged request is dropped.</summary>
        public static List<T> Requests<T>(string folder) where T : class
        {
            var list = new List<T>();
            foreach (var f in Directory.GetFiles(folder, "req-*.json").OrderBy(x => x, StringComparer.Ordinal))
            {
                string text;
                try { text = File.ReadAllText(f); } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
                // Only done once it is gone, or it would be done again and again
                if (!Remove(f)) continue;
                var r = Json.Read<T>(text);
                if (r != null) list.Add(r);
            }
            return list;
        }

        private static bool Remove(string file)
        {
            try { File.Delete(file); return true; } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetCurrentPackageFamilyName(ref int length, StringBuilder name);
    }
}
