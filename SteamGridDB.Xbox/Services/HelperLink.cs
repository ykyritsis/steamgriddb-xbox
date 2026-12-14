using System;
using System.IO;
using System.Threading.Tasks;

using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Storage;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>
    /// The widget's side of a tab's helper. The widget runs in a sandbox, so a program of its own does what that does not
    /// allow (see Helper\Entry.cs). They talk through files in a folder of LocalState: the widget touches one while
    /// somebody looks and drops req-*.json, the helper rewrites state.json. Its "beat" tells that it is there.
    /// </summary>
    public sealed class HelperLink
    {
        public static readonly HelperLink Tasks = new HelperLink("Agent", "Tasks");
        public static readonly HelperLink Streaming = new HelperLink("Streaming", "Stream");
        public static readonly HelperLink Controllers = new HelperLink("Controllers", "Pads");
        internal static readonly HelperLink Opti = new HelperLink("Companion", "Opti", "watch");   // through CompanionLink

        private readonly string job, look;
        private readonly object gate = new object();
        private JsonObject state;
        private long lastSent;
        private DateTime readAt = DateTime.MinValue, looked = DateTime.MinValue, started = DateTime.MinValue;

        private HelperLink(string folder, string job, string look = "ping")
        {
            Folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, folder);
            this.job = job;
            this.look = look;
        }

        public string Folder { get; }

        /// <summary>Whether this session has started the helper, or tried to.</summary>
        public bool WasStarted => started != DateTime.MinValue;

        /// <summary>
        /// The helper's last state, or null when there is none yet. The same object until the helper writes again, so whoever
        /// draws it can see that nothing changed, and it is unpacked only once.
        /// </summary>
        public JsonObject ReadState()
        {
            lock (gate)
            {
                try
                {
                    string path = Path.Combine(Folder, "state.json");
                    DateTime written = File.GetLastWriteTimeUtc(path);

                    if ((state == null || written != readAt) && File.Exists(path) && JsonObject.TryParse(File.ReadAllText(path), out JsonObject read))
                    {
                        state = read;
                        readAt = written;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Being replaced right now: the next look reads it
                }

                return state;
            }
        }

        /// <summary>How long ago the helper wrote that state. Very long when there is none.</summary>
        public static TimeSpan Age(JsonObject state) => TimeSpan.FromMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Json.Num(state, "beat"));

        /// <summary>Tells the helper someone is looking. It goes quiet soon after this stops. Once a second is enough, more often does nothing.</summary>
        public void Look()
        {
            if (DateTime.UtcNow - looked < TimeSpan.FromSeconds(1))
            {
                return;
            }

            looked = DateTime.UtcNow;
            Write(look, string.Empty);
        }

        /// <summary>Starts the helper. It keeps itself to one copy, so an extra call does no harm.</summary>
        public async Task StartAsync(double secondsBetween = 4)
        {
            if (DateTime.UtcNow - started < TimeSpan.FromSeconds(secondsBetween))
            {
                return;
            }

            started = DateTime.UtcNow;

            try
            {
                await FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync(job);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());   // tried again in a few seconds
            }
        }

        public void Send(string command, string key = "", string value = "")
        {
            Send(new JsonObject
            {
                ["cmd"] = JsonValue.CreateStringValue(command),
                ["key"] = JsonValue.CreateStringValue(key ?? string.Empty),
                ["value"] = JsonValue.CreateStringValue(value ?? string.Empty)
            });
        }

        internal void Send(JsonObject request)
        {
            // Two in the same moment would have the same name, and the second would be lost
            long now = lastSent = Math.Max(DateTime.UtcNow.Ticks, lastSent + 1);

            request["id"] = JsonValue.CreateNumberValue(now / TimeSpan.TicksPerMillisecond);

            // The helper takes files that end in .json: this one gets its name when it is whole
            string name = "req-" + now.ToString("D20") + ".json";

            if (Write(name + ".tmp", request.Stringify()))
            {
                try
                {
                    File.Move(Path.Combine(Folder, name + ".tmp"), Path.Combine(Folder, name));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    System.Diagnostics.Debug.WriteLine(ex.ToString());   // the next press works
                }
            }
        }

        private bool Write(string name, string text)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, name), text);

                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
