using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // Add apps: everything installed on this device with its icon. Tick some, and they go on the Xbox app's Apps tab.
    public sealed partial class AddGamesPanel
    {
        private ContentDialog appsDialog;
        private List<InstalledApp> installedApps;

        private async void AppsButton_Click(object sender, RoutedEventArgs e)
        {
            if (busy || dialogOpen || store == null)
            {
                return;
            }

            installedApps = null;

            await RunAsync(async () =>
            {
                ShowStatus("Looking for your apps...");
                installedApps = await ReadAppsAsync();
                ShowStatus(installedApps == null ? "Your apps could not be read. Try again in a moment" : string.Empty);
            });

            if (installedApps == null)
            {
                return;
            }

            if (await PickAppsAsync())
            {
                await ChangeLibraryAsync(() => AddAppsAsync(installedApps.Where(a => a.IsTicked).ToList()));
            }

            installedApps = null;   // and with it the pictures
        }

        private static async Task<List<InstalledApp>> ReadAppsAsync()
        {
            StorageFolder folder = await CustomLibraryWriter.ListInstalledAppsAsync();

            if (folder == null || !Windows.Data.Json.JsonArray.TryParse(await FileIO.ReadTextAsync(await folder.GetFileAsync("apps.json")), out Windows.Data.Json.JsonArray found))
            {
                return null;
            }

            List<CustomGameEntry> added = await CustomLibraryWriter.GetEntriesAsync(true);

            return found.Select(v => v.GetObject()).Select(a => new InstalledApp
            {
                Name = a.GetNamedString("name"),
                Id = a.GetNamedString("id"),
                Program = a.GetNamedString("program"),
                Arguments = a.GetNamedString("arguments"),
                IconPath = Path.Combine(folder.Path, a.GetNamedString("icon")),
                Icon = new BitmapImage { DecodePixelWidth = 32, DecodePixelType = DecodePixelType.Logical, UriSource = new Uri("ms-appdata:///local/" + CustomLibraryWriter.AppsFolder + "/" + a.GetNamedString("icon")), CreateOptions = BitmapCreateOptions.IgnoreImageCache }
            }).Where(a => !added.Any(e => string.Equals(e.Title, a.Name, StringComparison.CurrentCultureIgnoreCase))).ToList();
        }

        private async Task<bool> PickAppsAsync()
        {
            var shown = new ObservableCollection<InstalledApp>(installedApps);
            var search = new TextBox { PlaceholderText = "Search", Height = 34, Padding = new Thickness(11, 6, 6, 0), CornerRadius = new CornerRadius(8), IsSpellCheckEnabled = false };
            search.GotFocus += host.GameSearchBox_GotFocus;
            search.LostFocus += host.GameSearchBox_LostFocus;

            search.TextChanged += (s, e) =>
            {
                shown.Clear();

                foreach (InstalledApp app in installedApps.Where(a => a.Name.IndexOf(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0))
                {
                    shown.Add(app);
                }
            };

            var list = new ListView { ItemsSource = shown, ItemTemplate = (DataTemplate)Resources["AppRow"], ItemContainerStyle = (Style)Resources["PlainItem"], SelectionMode = ListViewSelectionMode.None, Height = 320 };
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(search);
            content.Children.Add(list);

            appsDialog = host.CreateDialog("Add apps", content, "Add");
            appsDialog.IsPrimaryButtonEnabled = false;
            appsDialog.Opened += (s, e) => list.Focus(FocusState.Programmatic);   // not the search box: it would bring up the keyboard

            try
            {
                return await ShowDialogAsync(appsDialog) == ContentDialogResult.Primary;
            }
            finally
            {
                appsDialog = null;
            }
        }

        private void AppRow_Click(object sender, RoutedEventArgs e)
        {
            var app = (InstalledApp)((FrameworkElement)sender).Tag;
            app.IsTicked = !app.IsTicked;

            if (appsDialog != null)
            {
                int ticked = installedApps.Count(a => a.IsTicked);
                appsDialog.IsPrimaryButtonEnabled = ticked > 0;
                appsDialog.PrimaryButtonText = ticked > 0 ? $"Add {ticked}" : "Add";
            }
        }

        private async Task AddAppsAsync(List<InstalledApp> apps)
        {
            var entries = new List<CustomGameEntry>();
            StorageFolder images = await CustomLibraryWriter.GetImagesFolderAsync();

            foreach (InstalledApp app in apps)
            {
                ShowStatus($"Preparing {app.Name}...");

                var entry = new CustomGameEntry { Title = app.Name, ImagePath = string.Empty };

                // Windows itself starts a Store app
                LaunchTarget.Apply(entry, app.Program.Length > 0 ? app.Program : LaunchTarget.LinkOpener, app.Program.Length > 0 ? app.Arguments : LaunchTarget.StoreApps + app.Id);

                string id = Guid.NewGuid().ToString("N");

                if (await LibraryCoverProvider.MakeTileAsync(id, app.IconPath) is IBuffer tile)
                {
                    // Covers with this prefix are deleted together with their entry
                    StorageFile file = await images.CreateFileAsync($"sgdbx-app-{id}.png", CreationCollisionOption.ReplaceExisting);
                    await FileIO.WriteBufferAsync(file, tile);
                    entry.ImagePath = file.Path;
                }

                entries.Add(entry);
            }

            if (!CustomLibraryWriter.IsHelperAvailable && !await host.EnsureXboxAppClosedAsync())
            {
                ShowStatus("No apps were added");

                return;
            }

            ShowStatus("Updating the Xbox app...");

            List<string> ids = await CustomLibraryWriter.AddEntriesAsync(entries, true);

            if (!CustomLibraryWriter.LastCommitUsedHelper)
            {
                await host.ReopenXboxAppAsync();
            }

            // An overwrite shows up within seconds of the Xbox app starting
            await Task.Delay(4000);

            string what = apps.Count == 1 ? apps[0].Name : $"{apps.Count} apps";

            ShowStatus(await CustomLibraryWriter.CountEntriesAsync(ids, true) == ids.Count
                ? $"Added {what}. You find {(apps.Count == 1 ? "it" : "them")} under My apps in the Xbox app"
                : $"The Xbox app undid the change. Close it completely, then try again");
        }
    }
}
