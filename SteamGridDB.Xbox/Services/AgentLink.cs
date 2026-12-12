using System;
using System.IO;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Storage;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>The widget's side of the file protocol with TaskAgent (see Helper\Tasks\Program.cs).</summary>
    public static class AgentLink
    {
        private static readonly string Folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, "Agent");
        private static DateTime lastStart = DateTime.MinValue;

        public static JsonObject ReadState()
        {
            try
            {
                JsonObject json;
                var path = Path.Combine(Folder, "state.json");
                return File.Exists(path) && JsonObject.TryParse(File.ReadAllText(path), out json) ? json : null;
            }
            catch (IOException) { return null; }                    // being replaced right now: the next tick reads it
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>Tells the agent someone is looking.</summary>
        public static void Ping()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, "ping"), "");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Starts the agent. It keeps itself to one copy, so an extra call does nothing.</summary>
        public static async Task StartAsync()
        {
            if (DateTime.UtcNow - lastStart < TimeSpan.FromSeconds(6)) return;
            lastStart = DateTime.UtcNow;
            try { await FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync("Tasks"); }
            catch (Exception) { }   // tried again in a few seconds
        }

        public static void Send(string cmd, string key, string value = null)
        {
            var id = DateTime.UtcNow.Ticks / 10000;
            var req = new JsonObject
            {
                ["id"] = JsonValue.CreateNumberValue(id),
                ["cmd"] = JsonValue.CreateStringValue(cmd),
                ["key"] = JsonValue.CreateStringValue(key),
                ["value"] = JsonValue.CreateStringValue(value ?? "")
            };
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, "req-" + id.ToString("D20") + ".json");
            File.WriteAllText(path + ".tmp", req.Stringify());
            File.Move(path + ".tmp", path);
        }

        private static IJsonValue Get(JsonObject o, string key, JsonValueType type)
        {
            if (o == null || !o.ContainsKey(key)) return null;
            var v = o.GetNamedValue(key);
            return v.ValueType == type ? v : null;
        }

        public static string Str(JsonObject o, string key) { return Get(o, key, JsonValueType.String)?.GetString(); }
        public static bool Bool(JsonObject o, string key) { return Get(o, key, JsonValueType.Boolean)?.GetBoolean() ?? false; }
        public static double Num(JsonObject o, string key) { return Get(o, key, JsonValueType.Number)?.GetNumber() ?? 0; }
        public static JsonObject Obj(JsonObject o, string key) { return Get(o, key, JsonValueType.Object)?.GetObject(); }
        public static JsonArray Arr(JsonObject o, string key) { return Get(o, key, JsonValueType.Array)?.GetArray(); }
    }
}
