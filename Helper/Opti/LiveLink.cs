using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OptiHelper.Companion
{
    /// <summary>
    /// Talks to optihelper_live.asi, a small plugin OptiScaler itself loads from the game's plugins folder when the game
    /// starts (ported from decky-optiscaler, BSD-3-Clause, see Live/LICENSE.decky-optiscaler). It makes the same live
    /// changes OptiScaler's own in-game menu makes, so the upscaler, frame generation and the stats overlay change
    /// without restarting the game. OptiHelper never injects anything into a running game: the plugin goes in with
    /// OptiScaler and only ever into games without anti-cheat.
    ///
    /// The link is two files next to OptiScaler.ini: optihelper_live.cmd (commands, first line "seq &lt;n&gt;") and
    /// optihelper_live.status ("key value" lines, rewritten about every 3 s while the game runs).
    /// </summary>
    internal static class LiveLink
    {
        public const string AsiName = "optihelper_live.asi";

        /// <summary>The plugin as shipped with the companion, or null.</summary>
        public static string Source
        {
            get
            {
                var p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, AsiName);
                return File.Exists(p) ? p : null;
            }
        }

        /// <summary>The plugin's last report, or null when it is not there or older than 20 s (game closed).</summary>
        public static Dictionary<string, string> Status(string folder)
        {
            // Asked several times in a row for one look at the game, and the plugin writes only every few seconds.
            lock (LastGate)
            {
                if (_lastFolder == folder && unchecked(Environment.TickCount - _lastAt) < 300) return _last;
                _last = ReadStatus(folder);
                _lastFolder = folder;
                _lastAt = Environment.TickCount;
                return _last;
            }
        }

        private static readonly object LastGate = new object();
        private static Dictionary<string, string> _last;
        private static string _lastFolder;
        private static int _lastAt;

        private static Dictionary<string, string> ReadStatus(string folder)
        {
            try
            {
                var path = Path.Combine(folder, "optihelper_live.status");
                if (!File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromSeconds(20)) return null;
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string text;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f)) text = r.ReadToEnd();
                foreach (var line in text.Split('\n'))
                {
                    var l = line.TrimEnd('\r');
                    var sp = l.IndexOf(' ');
                    if (sp > 0) d[l.Substring(0, sp)] = l.Substring(sp + 1).Trim();
                    else if (l.Length > 0) d[l] = "";
                }
                return d;
            }
            catch { return null; }
        }

        public static bool Ready(Dictionary<string, string> s) { return s != null && Get(s, "status") == "ready"; }

        /// <summary>False until the game has created an upscaler (older plugins do not say).</summary>
        public static bool CanSwitchUpscaler(Dictionary<string, string> s) { return Get(s, "backends").Trim('0').Length > 0 || Get(s, "backends").Length == 0; }

        public static string Get(Dictionary<string, string> s, string key)
        {
            string v;
            return s != null && s.TryGetValue(key, out v) ? v : "";
        }

        public static long Applied(Dictionary<string, string> s)
        {
            long v;
            return long.TryParse(Get(s, "seq"), out v) ? v : 0;
        }

        /// <summary>"dx11", "vulkan" or "dx12": which upscaler setting the game is using.</summary>
        public static string Api(Dictionary<string, string> s)
        {
            // State::api as the plugin reads it: 1 DX11, 2 DX12, 3 Vulkan (the *_upscaler lines are only settings).
            switch (Get(s, "api"))
            {
                case "1": return "dx11";
                case "3": return "vulkan";
                default: return "dx12";
            }
        }

        /// <summary>The position of FSR major version "4" or "3" in OptiScaler's list of FFX upscalers, or -1.</summary>
        public static int FfxIndex(Dictionary<string, string> s, string major)
        {
            var names = Get(s, "ffx_upscaler_versions").Split('|');
            for (var i = 0; i < names.Length; i++)
            {
                var n = names[i].Trim();
                var digits = new string(n.Where(c => char.IsDigit(c) || c == '.').ToArray()).TrimStart('.');
                if (digits.StartsWith(major + ".") || digits == major) return i;
            }
            return -1;
        }

        /// <summary>Sends commands. Returns the sequence number the plugin echoes back once it has applied them.</summary>
        public static long Send(string folder, IEnumerable<string> lines)
        {
            var seq = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var path = Path.Combine(folder, "optihelper_live.cmd");
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, "seq " + seq + "\n" + string.Join("\n", lines) + "\n");
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            Log.Write("live: sent " + string.Join(" | ", lines) + " to " + folder);
            return seq;
        }
    }
}
