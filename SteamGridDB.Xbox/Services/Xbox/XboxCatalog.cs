using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SteamGridDB.Xbox.Services.LibraryManager;
using Windows.Data.Json;

namespace SteamGridDB.Xbox.Services.Xbox
{
    /// <summary>
    /// What the Xbox app really shows. Its lists (the .manifest files) say what it was told about; the catalog it writes
    /// for its own screens says what made it in. A game can be in a list and still not be shown, for example a Steam
    /// game when the Xbox app cannot read Steam's details.
    /// </summary>
    public sealed class XboxCatalog
    {
        private readonly HashSet<string> shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private DateTime written;

        /// <summary>False when there is no catalog to go by: then nothing is judged.</summary>
        public bool IsKnown { get; private set; }

        public static string CatalogPath => CustomLibraryWriter.LocalStatePath + @"\catalog\third-party.json";

        private static string LogPath => CustomLibraryWriter.LocalStatePath + @"\Logs\stronghold.log";

        public static string GamesManifestPath => CustomLibraryWriter.LocalStatePath + @"\ThirdPartyLibraries\CustomLibraryManagement\CustomLibraryManagement.manifest";

        public static string SteamManifestPath => CustomLibraryWriter.LocalStatePath + @"\ThirdPartyLibraries\steam\steam.manifest";

        public static Task<XboxCatalog> ReadAsync() => Task.Run(() =>
        {
            var catalog = new XboxCatalog();

            try
            {
                FileItem file = NativeFiles.Find(CatalogPath);

                if (file != null && JsonObject.TryParse(NativeFiles.ReadText(CatalogPath) ?? string.Empty, out JsonObject root) &&
                    root.TryGetValue("items", out IJsonValue items) && items.ValueType == JsonValueType.Array)
                {
                    foreach (JsonObject item in items.GetArray().Where(i => i.ValueType == JsonValueType.Object).Select(i => i.GetObject()))
                    {
                        if (item.TryGetValue("storeId", out IJsonValue id) && id.ValueType == JsonValueType.String)
                        {
                            catalog.shown.Add(Plain(id.GetString()));

                            if (item.TryGetValue("title", out IJsonValue title) && title.ValueType == JsonValueType.String)
                            {
                                catalog.titles[Plain(id.GetString())] = title.GetString().Replace("™", string.Empty).Replace("®", string.Empty).Trim();
                            }
                        }
                    }

                    // The catalog is only written when something in it changed. Its log goes on while the Xbox app runs, so
                    // a list that is older than that was read; the seconds are for the Xbox app to get through its start
                    DateTime running = (NativeFiles.Find(LogPath)?.Modified ?? DateTime.MinValue.AddMinutes(1)).AddSeconds(-20);
                    catalog.written = file.Modified > running ? file.Modified : running;
                    catalog.IsKnown = true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not read the Xbox app's catalog: {ex.Message}");
            }

            return catalog;
        });

        /// <summary>
        /// Whether the Xbox app has been through this list since it last changed. Only then does a game missing from it mean the
        /// Xbox app does not show it, rather than that it has not caught up yet.
        /// </summary>
        public bool IsUpToDateWith(string manifestPath)
        {
            if (!IsKnown)
            {
                return false;
            }

            FileItem manifest = NativeFiles.Find(manifestPath);

            return manifest == null || written >= manifest.Modified;
        }

        /// <summary>A game the player added, by its key in the list (with or without braces).</summary>
        public bool ShowsAdded(string id) => shown.Contains(Plain(id));

        /// <summary>False when the Xbox app could not read Steam at all; a single game it leaves out is its own choice.</summary>
        public bool ShowsAnySteam => shown.Any(id => id.StartsWith("steam:", StringComparison.OrdinalIgnoreCase));

        /// <summary>A game of a launcher, as "ubi:5870".</summary>
        public bool Shows(string storeId) => shown.Contains(storeId);

        /// <summary>The name the Xbox app shows for a game of a launcher, as "ea:71061"; null when it has none.</summary>
        public string TitleOf(string storeId) => titles.TryGetValue(storeId, out string title) && title.Length > 0 ? title : null;

        public bool ShowsSteam(string appId) => shown.Contains("steam:" + appId);

        private static string Plain(string id) => (id ?? string.Empty).Trim().Trim('{', '}');
    }
}
