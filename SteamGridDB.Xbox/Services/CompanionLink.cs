using System;
using System.IO;
using System.Threading.Tasks;

using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Storage;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>
    /// The widget's side of the companion protocol. Game Bar widgets run in a sandbox that may not touch other programs'
    /// windows or game folders, so the full-trust companion does that work. They talk through files in this package's
    /// LocalState\Companion folder: the widget drops req-*.json requests, the companion rewrites state.json every second
    /// or two (its "beat" is the alive test).
    /// </summary>
    public static class CompanionLink
    {
        public static string Folder => Path.Combine(ApplicationData.Current.LocalFolder.Path, "Companion");

        /// <summary>True once the OptiHelper tab has been opened on this PC.</summary>
        public static bool WasUsed => Directory.Exists(Folder);

        private static readonly object gate = new object();
        private static string lastText;
        private static JsonObject last;
        private static DateTime lastLaunch = DateTime.MinValue, lastWatch = DateTime.MinValue, waitingSince = DateTime.MinValue;

        /// <summary>
        /// Tells the companion someone is looking. Without this it sleeps until a game needs something, and writes no state.
        /// </summary>
        public static void Watch()
        {
            if (DateTime.UtcNow - lastWatch < TimeSpan.FromSeconds(1)) return;
            lastWatch = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, "watch"), string.Empty);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>The companion's last state, or null when there is none yet.</summary>
        public static JsonObject ReadState()
        {
            try
            {
                var path = Path.Combine(Folder, "state.json");
                if (!File.Exists(path)) return null;
                var text = File.ReadAllText(path);
                lock (gate)
                {
                    if (text == lastText) return last;   // the same object: whoever draws it can see that nothing changed
                    if (!JsonObject.TryParse(text, out JsonObject json)) return null;
                    lastText = text;
                    return last = json;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>True when the companion wrote its state in the last few seconds.</summary>
        public static bool IsAlive(JsonObject state)
        {
            if (state == null) return false;
            var beat = (long)state.GetNamedNumber("beat", 0);
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - beat < 6000;
        }

        /// <summary>Starts the companion unless it is already running (it keeps itself to one copy).</summary>
        public static async Task EnsureRunningAsync(JsonObject state)
        {
            Watch();
            var now = DateTime.UtcNow;
            if (IsAlive(state)) { waitingSince = DateTime.MinValue; return; }
            // One that sleeps answers at once, so it gets a moment before another is started
            if (now - waitingSince > TimeSpan.FromSeconds(10)) waitingSince = now;
            if (state != null && now - waitingSince < TimeSpan.FromMilliseconds(700) || now - lastLaunch < TimeSpan.FromSeconds(8)) return;
            lastLaunch = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(Folder);
                await FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync("Opti");
            }
            catch (Exception) { }
        }

        public static void Send(string cmd, Action<JsonObject> fill = null)
        {
            var req = new JsonObject
            {
                ["id"] = JsonValue.CreateNumberValue(DateTime.UtcNow.Ticks),
                ["cmd"] = JsonValue.CreateStringValue(cmd)
            };
            fill?.Invoke(req);
            Directory.CreateDirectory(Folder);
            var name = "req-" + DateTime.UtcNow.Ticks.ToString("D20") + ".json";
            var tmp = Path.Combine(Folder, name + ".tmp");
            File.WriteAllText(tmp, req.Stringify());
            File.Move(tmp, Path.Combine(Folder, name));
        }

        public static string Str(JsonObject o, string key)
        {
            if (o == null || !o.ContainsKey(key)) return null;
            var v = o.GetNamedValue(key);
            return v.ValueType == JsonValueType.String ? v.GetString() : null;
        }

        public static bool Bool(JsonObject o, string key)
        {
            if (o == null || !o.ContainsKey(key)) return false;
            var v = o.GetNamedValue(key);
            return v.ValueType == JsonValueType.Boolean && v.GetBoolean();
        }

        public static double Num(JsonObject o, string key)
        {
            if (o == null || !o.ContainsKey(key)) return 0;
            var v = o.GetNamedValue(key);
            return v.ValueType == JsonValueType.Number ? v.GetNumber() : 0;
        }

        public static JsonObject Obj(JsonObject o, string key)
        {
            if (o == null || !o.ContainsKey(key)) return null;
            var v = o.GetNamedValue(key);
            return v.ValueType == JsonValueType.Object ? v.GetObject() : null;
        }

        public static JsonArray Arr(JsonObject o, string key)
        {
            if (o == null || !o.ContainsKey(key)) return null;
            var v = o.GetNamedValue(key);
            return v.ValueType == JsonValueType.Array ? v.GetArray() : null;
        }
    }
}
