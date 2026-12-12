using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace OptiHelper.Companion
{
    /// <summary>What a game ships, read from the files in its folder (never from the running game).</summary>
    internal static class Scanner
    {
        private static readonly KeyValuePair<string, string>[] Tech =
        {
            P("nvngx_dlss.dll", "DLSS"), P("nvngx_dlssg.dll", "DLSS frame gen"), P("sl.dlss_g.dll", "DLSS frame gen"),
            P("amd_fidelityfx_dx12.dll", "FSR 3.1"), P("amd_fidelityfx_vk.dll", "FSR 3.1"), P("amd_fidelityfx_upscaler_dx12.dll", "FSR 4"),
            P("ffx_fsr2_api_x64.dll", "FSR 2"), P("ffx_fsr2_api_dx12_x64.dll", "FSR 2"), P("ffx_fsr2_api_vk_x64.dll", "FSR 2"),
            P("ffx_fsr3_x64.dll", "FSR 3"), P("ffx_fsr3upscaler_x64.dll", "FSR 3"), P("ffx_frameinterpolation_x64.dll", "FSR 3 frame gen"),
            P("libxess.dll", "XeSS"), P("libxess_dx11.dll", "XeSS"), P("libxess_fg.dll", "XeSS frame gen")
        };

        private static KeyValuePair<string, string> P(string a, string b) { return new KeyValuePair<string, string>(a, b); }

        // Files OptiScaler itself brings: never count them as the game's own once it is installed.
        private static readonly HashSet<string> Ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static void IgnorePlaced(IEnumerable<string> fullPaths) { foreach (var f in fullPaths) Ours.Add(f); }

        private static readonly ConcurrentDictionary<string, Tuple<List<string>, DateTime>> Cache = new ConcurrentDictionary<string, Tuple<List<string>, DateTime>>(StringComparer.OrdinalIgnoreCase);

        public static List<string> Upscalers(string root)
        {
            Tuple<List<string>, DateTime> hit;
            if (Cache.TryGetValue(root, out hit) && DateTime.UtcNow - hit.Item2 < TimeSpan.FromMinutes(5)) return hit.Item1;
            var found = new List<string>();
            foreach (var f in Files(root, "*.dll", 8))
            {
                if (Ours.Contains(f)) continue;
                var name = Path.GetFileName(f);
                foreach (var t in Tech)
                    if (name.Equals(t.Key, StringComparison.OrdinalIgnoreCase) && !found.Contains(t.Value)) found.Add(t.Value);
            }
            Cache[root] = Tuple.Create(found, DateTime.UtcNow);
            return found;
        }

        public static void Forget(string root) { Tuple<List<string>, DateTime> _; Cache.TryRemove(root, out _); }

        /// <summary>A file tree walk that skips folders it may not read and never goes deeper than asked.</summary>
        public static IEnumerable<string> Files(string root, string pattern, int depth)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) yield break;
            var stack = new Stack<KeyValuePair<string, int>>();
            stack.Push(new KeyValuePair<string, int>(root, 0));
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                string[] files = null, dirs = null;
                try { files = Directory.GetFiles(cur.Key, pattern); } catch { }
                if (files != null) foreach (var f in files) yield return f;
                if (cur.Value >= depth) continue;
                try { dirs = Directory.GetDirectories(cur.Key); } catch { }
                if (dirs != null) foreach (var d in dirs) stack.Push(new KeyValuePair<string, int>(d, cur.Value + 1));
            }
        }

        public static IEnumerable<string> Entries(string root, int depth)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) yield break;
            var stack = new Stack<KeyValuePair<string, int>>();
            stack.Push(new KeyValuePair<string, int>(root, 0));
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                string[] files = null, dirs = null;
                try { files = Directory.GetFiles(cur.Key); } catch { }
                try { dirs = Directory.GetDirectories(cur.Key); } catch { }
                if (files != null) foreach (var f in files) yield return f;
                if (dirs != null)
                    foreach (var d in dirs)
                    {
                        yield return d;
                        if (cur.Value < depth) stack.Push(new KeyValuePair<string, int>(d, cur.Value + 1));
                    }
            }
        }

        /// <summary>The display name of the graphics card (for example "NVIDIA GeForce RTX 4070"), or "".</summary>
        public static string GpuName()
        {
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return "";
                    foreach (var sub in cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
                        using (var k = cls.OpenSubKey(sub))
                        {
                            var desc = (k == null ? null : k.GetValue("DriverDesc") as string) ?? "";
                            var d = desc.ToLowerInvariant();
                            if (desc.Length > 0 && !d.Contains("basic") && !d.Contains("remote") && !d.Contains("virtual")) return System.Text.RegularExpressions.Regex.Replace(desc, "\\s+", " ").Trim();
                        }
                }
            }
            catch { }
            return "";
        }

        public static string Gpu()
        {
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return "";
                    var vendors = new List<string>();
                    foreach (var sub in cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
                        using (var k = cls.OpenSubKey(sub))
                        {
                            var desc = ((k == null ? null : k.GetValue("DriverDesc") as string) ?? "").ToLowerInvariant();
                            if (desc.Contains("nvidia") || desc.Contains("geforce")) vendors.Add("nvidia");
                            else if (desc.Contains("amd") || desc.Contains("radeon")) vendors.Add("amd");
                            else if (desc.Contains("intel") || desc.Contains("arc")) vendors.Add("intel");
                        }
                    // A discrete card wins over integrated graphics.
                    return vendors.Contains("nvidia") ? "nvidia" : vendors.Contains("amd") ? "amd" : vendors.Contains("intel") ? "intel" : "";
                }
            }
            catch { return ""; }
        }
    }

    /// <summary>
    /// "Does this game have anti-cheat?" Errs on the safe side: any hint in the game folder or a running anti-cheat
    /// process counts, and OptiScaler is then never placed. (Ported from Win+'s AntiCheatGuard.)
    /// </summary>
    internal static class AntiCheat
    {
        private static readonly KeyValuePair<string, string>[] Patterns =
        {
            P("EasyAntiCheat", "Easy Anti-Cheat"), P("EAC", "Easy Anti-Cheat"), P("EOSAntiCheat", "Easy Anti-Cheat"), P("BattlEye", "BattlEye"),
            P("BEService", "BattlEye"), P("BEClient", "BattlEye"), P("vgk", "Riot Vanguard"), P("vgc", "Riot Vanguard"), P("EAAntiCheat", "EA Javelin"),
            P("nProtect", "nProtect GameGuard"), P("GameGuard", "nProtect GameGuard"), P("xigncode", "XIGNCODE3"), P("x3.xem", "XIGNCODE3"),
            P("mhyprot", "miHoYo protect"), P("ACE-", "Tencent ACE"), P("AntiCheatExpert", "Tencent ACE"), P("FACEIT", "FACEIT"),
            P("PnkBstr", "PunkBuster"), P("pbsvc", "PunkBuster"), P("xhunter", "Wellbia XIGNCODE"), P("Wellbia", "Wellbia"), P("ucldr", "Wellbia"),
            P("anti_cheat", "Anti-cheat"), P("anticheat", "Anti-cheat"), P("Ricochet", "Ricochet"), P("randgrid", "Ricochet"),
            P("hyperion", "Hyperion"), P("TPSvc", "Tencent protect"), P("NGS", "Nexon GameSecurity"), P("steam_anticheat", "Valve Anti-Cheat")
        };

        private static readonly string[] Processes =
        {
            "easyanticheat", "easyanticheat_eos", "battleye", "beservice", "bedaisy", "vgc", "vgtray", "faceit", "faceitclient", "esea",
            "gameguard", "nprotect", "xigncode", "wellbia", "ucldr", "steam_anticheat", "eaanticheat.gameservice", "ace-base", "ace-tray",
            "sguard64", "anticheatexpert", "xhunter1", "pnkbstra", "pnkbstrb", "mhyprot2", "mhyprot3"
        };

        private static KeyValuePair<string, string> P(string a, string b) { return new KeyValuePair<string, string>(a, b); }

        private static readonly ConcurrentDictionary<string, Tuple<List<string>, DateTime>> Cache = new ConcurrentDictionary<string, Tuple<List<string>, DateTime>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The anti-cheats in a game's folder. Always ask for a fresh look before placing files: an update may
        /// have brought one since the last answer.</summary>
        public static List<string> InFolder(string root, bool fresh = false)
        {
            Tuple<List<string>, DateTime> hit;
            if (!fresh && Cache.TryGetValue(root, out hit) && DateTime.UtcNow - hit.Item2 < TimeSpan.FromMinutes(10)) return hit.Item1;
            var found = new List<string>();
            foreach (var e in Scanner.Entries(root, 4))
            {
                var name = Match(Path.GetFileName(e));
                if (name != null && !found.Contains(name)) found.Add(name);
            }
            // A game added by hand can point at a folder inside the real one, with the anti-cheat next to it.
            foreach (var e in Beside(root))
            {
                var name = Match(Path.GetFileName(e));
                if (name != null && !found.Contains(name)) found.Add(name);
            }
            Cache[root] = Tuple.Create(found, DateTime.UtcNow);
            return found;
        }

        private static IEnumerable<string> Beside(string root)
        {
            var parent = Path.GetDirectoryName(root.TrimEnd('\\'));
            // Program Files and AppData\Local hold Windows-wide anti-cheat folders that say nothing about this game
            if (parent == null || Path.GetPathRoot(parent) == parent || Path.GetFileName(parent).StartsWith("Program Files", StringComparison.OrdinalIgnoreCase) ||
                parent.Equals(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), StringComparison.OrdinalIgnoreCase)) return new string[0];
            return Scanner.Entries(parent, 0);   // only what sits right next to the game
        }

        private static string Match(string name)
        {
            foreach (var p in Patterns)
            {
                // Short patterns must match the whole name, or "EAC" would match "Each" and "NGS" "NGSettings".
                if (p.Key.Length <= 4)
                {
                    var stem = Path.GetFileNameWithoutExtension(name);
                    if (stem.Equals(p.Key, StringComparison.OrdinalIgnoreCase) || stem.StartsWith(p.Key + "_", StringComparison.OrdinalIgnoreCase)) return p.Value;
                }
                else if (name.StartsWith(p.Key, StringComparison.OrdinalIgnoreCase)) return p.Value;
            }
            return null;
        }

        public static string Running()
        {
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    var name = p.ProcessName.ToLowerInvariant();
                    if (Processes.Any(a => name == a || name.StartsWith(a + "_"))) return p.ProcessName;
                }
            return null;
        }
    }
}
