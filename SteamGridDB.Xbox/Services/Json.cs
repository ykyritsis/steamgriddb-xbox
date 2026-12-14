using Windows.Data.Json;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>Reads a value that may not be there, or may be of another kind, without throwing.</summary>
    public static class Json
    {
        public static string Str(JsonObject o, string key) => Get(o, key, JsonValueType.String)?.GetString();

        public static bool Bool(JsonObject o, string key) => Get(o, key, JsonValueType.Boolean)?.GetBoolean() ?? false;

        public static double Num(JsonObject o, string key) => Get(o, key, JsonValueType.Number)?.GetNumber() ?? 0;

        public static JsonObject Obj(JsonObject o, string key) => Get(o, key, JsonValueType.Object)?.GetObject();

        public static JsonArray Arr(JsonObject o, string key) => Get(o, key, JsonValueType.Array)?.GetArray();

        private static IJsonValue Get(JsonObject o, string key, JsonValueType type) => o != null && o.TryGetValue(key, out IJsonValue value) && value.ValueType == type ? value : null;
    }
}
