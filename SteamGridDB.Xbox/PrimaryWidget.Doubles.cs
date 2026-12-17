using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // Games that are in the Xbox app twice: once added by the player, once found by the Xbox app itself in Steam.
    public sealed partial class PrimaryWidget
    {
        private sealed class DoubleGame
        {
            public GameEntry Added, Steam;
        }

        private List<DoubleGame> doubles = new List<DoubleGame>();

        /// <summary>
        /// Finds them. The Xbox app hides some Steam games it did find, and then the added one is the only one there is to
        /// see. So both have to be in the list the Xbox app keeps of what it shows; without that list nothing is offered.
        /// </summary>
        private async Task FindDoublesAsync()
        {
            var found = new List<DoubleGame>();

            try
            {
                string path = CustomLibraryWriter.LocalStatePath + @"\catalog\third-party.json";
                HashSet<string> shown = await Task.Run(() => ReadShownGames(NativeFiles.ReadText(path)));

                if (shown.Count > 0)
                {
                    var steam = new Dictionary<string, GameEntry>();

                    foreach (GameEntry game in GameEntries.Where(g => g.Platform == GamePlatform.Steam && !g.IsPendingInXboxApp && shown.Contains("steam:" + g.ExternalPlatformId)))
                    {
                        steam[game.ExternalPlatformId] = game;
                    }

                    foreach (CustomGameEntry entry in await CustomLibraryWriter.GetEntriesAsync())
                    {
                        string link = (entry.ExecutableCommandArgs ?? string.Empty).Trim().Trim('"').TrimEnd('/');

                        // Only an added game that does nothing but start this very Steam game
                        if (link.StartsWith(CustomLibraryWriter.SteamLaunchPrefix, StringComparison.OrdinalIgnoreCase) && shown.Contains(entry.Id) &&
                            steam.TryGetValue(link.Substring(CustomLibraryWriter.SteamLaunchPrefix.Length), out GameEntry twin) && FindCustomGame(entry.Id) is GameEntry added)
                        {
                            found.Add(new DoubleGame { Added = added, Steam = twin });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not look for double games: {ex.Message}");
            }

            doubles = found;
            DoublesNote.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            DoublesText.Text = found.Count == 1 ? $"{found[0].Added.Name} is in the Xbox app twice" : $"{found.Count} games are in the Xbox app twice";
        }

        private static HashSet<string> ReadShownGames(string json)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (JsonObject.TryParse(json ?? string.Empty, out JsonObject root) && root.TryGetValue("items", out IJsonValue items) && items.ValueType == JsonValueType.Array)
            {
                foreach (JsonObject item in items.GetArray().Where(i => i.ValueType == JsonValueType.Object).Select(i => i.GetObject()))
                {
                    if (GetJsonString(item, "storeId") is string id)
                    {
                        ids.Add(id);
                    }
                }
            }

            return ids;
        }

        private async void Doubles_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            List<DoubleGame> games = doubles.OrderBy(d => d.Added.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            List<RemovalRow> rows = games.Select(d => new RemovalRow { Id = d.Added.XboxPlatformId, Title = d.Added.Name, Detail = "Keeps the one from Steam" }).ToList();

            if (rows.Count == 0)
            {
                return;
            }

            ContentDialog dialog = CreateDialog("Show each game once", null, "Remove");
            dialog.Content = BuildRemovalList(rows, dialog,
                "The copy you added goes, the one from Steam stays and gets your cover. Nothing gets uninstalled. Untick a game to keep both.", true);

            if (!await ConfirmAsync(dialog))
            {
                return;
            }

            List<DoubleGame> chosen = games.Where((d, i) => rows[i].Box.IsChecked == true).ToList();

            if (chosen.Count == 0)
            {
                return;
            }

            await RunRemovalAsync(chosen.Count == 1 ? "the second " + chosen[0].Added.Name : $"{chosen.Count} double games", async () =>
            {
                foreach (DoubleGame pair in chosen)
                {
                    await KeepCoverOfAddedAsync(pair);
                }

                return await CustomLibraryWriter.RemoveEntriesAsync(chosen.Select(d => d.Added.XboxPlatformId).ToList());
            });
        }

        /// <summary>The cover of the copy that goes moves to the one that stays, unless that has one the player chose.</summary>
        private async Task KeepCoverOfAddedAsync(DoubleGame pair)
        {
            if (!pair.Added.HasImage || pair.Added.ImageFolder == null || pair.Steam.IsCustomised || pair.Steam.HasBackup || pair.Steam.HasImage && !pair.Added.IsCustomised)
            {
                return;
            }

            try
            {
                if (await pair.Added.ImageFolder.TryGetItemAsync(Path.GetFileName(pair.Added.ImageFilePath ?? string.Empty)) is StorageFile cover)
                {
                    await ReplaceImageCoreAsync(pair.Steam, await FileIO.ReadBufferAsync(cover), false);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not keep the cover of {pair.Added.Name}: {ex.Message}");
            }
        }
    }
}
