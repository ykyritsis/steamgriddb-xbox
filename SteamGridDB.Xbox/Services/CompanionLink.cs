using System;
using System.IO;
using System.Threading.Tasks;

using Windows.Data.Json;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>
    /// OptiHelper's helper. Unlike the others it stays when the tab is left, as long as a game needs something, and sleeps
    /// until then. Asleep it writes no state, so it is woken before another is started.
    /// </summary>
    public static class CompanionLink
    {
        private static readonly HelperLink link = HelperLink.Opti;
        private static DateTime waitingSince = DateTime.MinValue;

        public static string Folder => link.Folder;

        /// <summary>True once the OptiHelper tab has been opened on this PC.</summary>
        public static bool WasUsed => Directory.Exists(Folder);

        public static JsonObject ReadState() => link.ReadState();

        /// <summary>True when the helper wrote its state in the last few seconds.</summary>
        public static bool IsAlive(JsonObject state) => HelperLink.Age(state) < TimeSpan.FromSeconds(6);

        /// <summary>Wakes the helper, or starts it when nothing answers.</summary>
        public static async Task EnsureRunningAsync(JsonObject state)
        {
            link.Look();

            if (IsAlive(state))
            {
                waitingSince = DateTime.MinValue;

                return;
            }

            DateTime now = DateTime.UtcNow;

            // One that sleeps answers at once, so it gets a moment before another is started
            if (now - waitingSince > TimeSpan.FromSeconds(10))
            {
                waitingSince = now;
            }

            if (state == null || now - waitingSince >= TimeSpan.FromMilliseconds(700))
            {
                await link.StartAsync(8);
            }
        }

        public static void Send(string command, Action<JsonObject> fill = null)
        {
            JsonObject request = new JsonObject { ["cmd"] = JsonValue.CreateStringValue(command) };
            fill?.Invoke(request);
            link.Send(request);
        }
    }
}
