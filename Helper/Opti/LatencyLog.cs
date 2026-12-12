using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace OptiHelper.Companion
{
    /// <summary>
    /// Which latency method is really running: fakenvapi writes it to fakenvapi.log next to the game every time it picks
    /// one. Only what was added since the last look is read.
    /// </summary>
    internal static class LatencyLog
    {
        private sealed class Seen { public long At; public string Method = ""; public DateTime Looked; }

        private static readonly Dictionary<string, Seen> Logs = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
        private const string Mark = "LowLatency algo: ";

        /// <summary>"antilag2", "xell" or "latencyflex"; "" when the game has not asked for low latency; null when unknown.</summary>
        public static string Method(string folder, DateTime started)
        {
            try
            {
                var path = Path.Combine(folder, "fakenvapi.log");
                var info = new FileInfo(path);
                if (!info.Exists || info.LastWriteTimeUtc < started.AddSeconds(-5)) return null;   // from an earlier run
                Seen s;
                if (!Logs.TryGetValue(path, out s)) Logs[path] = s = new Seen();
                if (DateTime.UtcNow - s.Looked < TimeSpan.FromMilliseconds(700)) return s.Method;
                s.Looked = DateTime.UtcNow;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (f.Length < s.At) { s.At = 0; s.Method = ""; }   // a new run starts the log over
                    f.Seek(s.At, SeekOrigin.Begin);
                    var bytes = new byte[Math.Min(f.Length - s.At, 1 << 20)];
                    var n = f.Read(bytes, 0, bytes.Length);
                    var text = Encoding.UTF8.GetString(bytes, 0, n);
                    var whole = text.LastIndexOf('\n') + 1;             // leave a half-written line for the next look
                    s.At += Encoding.UTF8.GetByteCount(text.Substring(0, whole));
                    var at = text.LastIndexOf(Mark, Math.Max(0, whole - 1), StringComparison.Ordinal);
                    if (at >= 0)
                    {
                        var what = text.Substring(at + Mark.Length);
                        s.Method = what.StartsWith("AntiLag") ? "antilag2" : what.StartsWith("XeLL") ? "xell" : "latencyflex";
                    }
                }
                return s.Method;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
