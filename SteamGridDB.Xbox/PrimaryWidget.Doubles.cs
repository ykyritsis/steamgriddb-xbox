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
        /// Finds them. The Xbox app hides Steam games it did find, some or at times all of them, and then the added one is the
        /// only one there is to see: the other is left out here as well. Only when it shows both is there a second one to
        /// remove. What it shows is in a list it keeps; without that list everything stays as it is.
        /// </summary>
        private async Task SortOutDoublesAsync(List<GameEntry> games)
        {
            var found = new List<DoubleGame>();

            try
            {
                string path = CustomLibraryWriter.LocalStatePath + @"\catalog\third-party.json";
                HashSet<string> shown = await Task.Run(() => ReadShownGames(NativeFiles.ReadText(path)));

                if (shown.Count > 0)
                {
                    foreach (CustomGameEntry entry in await CustomLibraryWriter.GetEntriesAsync())
                    {
                        // Only an added game that does nothing but start this very Steam game
                        if (!(SteamIdOf(entry) is string id) || !shown.Contains(entry.Id))
                        {
                            continue;
                        }

                        GameEntry added = games.FirstOrDefault(g => g.Platform == GamePlatform.Custom && string.Equals(g.XboxPlatformId, entry.Id, StringComparison.OrdinalIgnoreCase));
                        GameEntry steam = games.FirstOrDefault(g => g.Platform == GamePlatform.Steam && g.ExternalPlatformId == id);

                        if (added == null || steam == null)
                        {
                            continue;
                        }

                        if (shown.Contains("steam:" + id))
                        {
                            found.Add(new DoubleGame { Added = added, Steam = steam });
                        }
                        else
                        {
                            games.Remove(steam);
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

        /// <summary>The Steam game an added entry starts; null when it starts something else.</summary>
        private static string SteamIdOf(CustomGameEntry entry)
        {
            string link = (entry.ExecutableCommandArgs ?? string.Empty).Trim().Trim('"').TrimEnd('/');

            return link.StartsWith(CustomLibraryWriter.SteamLaunchPrefix, StringComparison.OrdinalIgnoreCase) ? link.Substring(CustomLibraryWriter.SteamLaunchPrefix.Length) : null;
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
