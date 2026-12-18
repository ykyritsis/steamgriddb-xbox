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
        private DateTime written;

        /// <summary>False when there is no catalog to go by: then nothing is judged.</summary>
        public bool IsKnown { get; private set; }

        public static string CatalogPath => CustomLibraryWriter.LocalStatePath + @"\catalog\third-party.json";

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
                        }
                    }

                    catalog.written = file.Modified;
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
        /// Whether the catalog was written after this list last changed. Only then does a game missing from it mean the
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

        public bool ShowsSteam(string appId) => shown.Contains("steam:" + appId);

        private static string Plain(string id) => (id ?? string.Empty).Trim().Trim('{', '}');
    }
}
