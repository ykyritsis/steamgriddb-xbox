using System;
using System.IO;
using System.Threading.Tasks;

using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Storage;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>The widget's side of the Controllers tab: the file protocol with the helper (see Helper\Pads\Program.cs).</summary>
    public static class PadsLink
    {
        private static readonly string folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, "Controllers");
        private static DateTime lastStart = DateTime.MinValue;

        /// <summary>The helper's state as text, or null when there is none or it is being replaced.</summary>
        public static string ReadState()
        {
            try
            {
                string path = Path.Combine(folder, "state.json");

                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Tells the helper someone is looking. It exits soon after this stops.</summary>
        public static void Ping()
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "ping"), string.Empty);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>Starts the helper. It keeps itself to one copy, so an extra call does nothing.</summary>
        public static async Task StartAsync()
        {
            if (DateTime.UtcNow - lastStart < TimeSpan.FromSeconds(4))
            {
                return;
            }

            lastStart = DateTime.UtcNow;

            try
            {
                await FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync("Pads");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());   // tried again in a few seconds
            }
        }

        public static void Send(string command, string key, string value = "")
        {
            var request = new JsonObject
            {
                ["cmd"] = JsonValue.CreateStringValue(command),
                ["key"] = JsonValue.CreateStringValue(key),
                ["value"] = JsonValue.CreateStringValue(value)
            };
            string path = Path.Combine(folder, "req-" + DateTime.UtcNow.Ticks.ToString("D20") + ".json");

            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(path + ".tmp", request.Stringify());
                File.Move(path + ".tmp", path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());   // the next press works
            }
        }
    }
}
