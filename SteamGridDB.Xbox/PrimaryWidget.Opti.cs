using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Windows.Data.Json;
using Windows.UI.Xaml;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Stores;

namespace SteamGridDB.Xbox
{
    // What the OptiHelper tab knows, shown on the Library tab: which games have OptiScaler in them.
    public sealed partial class PrimaryWidget : IHubPage
    {
        // A controller is on an Edit button
        private bool onEdit;

        public (string Button, string Text)[] Hints => new[] { ("A", onEdit ? "Edit" : "Select"), ("Y", "Fix"), ("View", "Search") }
            .Concat(AppsTab.Visibility == Visibility.Visible ? new[] { ("LT RT", "Games, Apps") } : new (string, string)[0])
            .Concat(new[] { ("X", "Restart Xbox app") }).ToArray();

        public void SetActive(bool active)
        {
            if (active)
            {
                ShowOptiScalerGames();
                LibraryShown();
            }
            else
            {
                LibraryHidden();
            }
        }

        private void ShowOptiScalerGames()
        {
            var installed = new HashSet<string>();

            try
            {
                string path = Path.Combine(CompanionLink.Folder, "library.json");

                if (File.Exists(path) && JsonArray.TryParse(File.ReadAllText(path), out JsonArray games))
                {
                    foreach (JsonObject game in games.Where(g => g.ValueType == JsonValueType.Object).Select(g => g.GetObject()))
                    {
                        if (Json.Bool(game, "installed"))
                        {
                            installed.Add(StoreArtworkClient.NormaliseTitle(Json.Str(game, "name")));
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Being rewritten right now: the rows say it the next time the tab opens
                return;
            }

            foreach (GameEntry game in GameEntries)
            {
                game.OptiLabel = game.Platform != GamePlatform.App && installed.Contains(StoreArtworkClient.NormaliseTitle(game.Name)) ? "  •  OptiScaler" : string.Empty;
            }
        }
    }
}
