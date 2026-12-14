using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.Storage.Search;
using Windows.Storage.Streams;
using Windows.UI.ViewManagement.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Web.Http;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.SteamGridDB.Models;
using SteamGridDB.Xbox.Services.Steam;
using SteamGridDB.Xbox.Services.Stores;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // The settings dialog.
    public sealed partial class PrimaryWidget
    {
        /// <summary>
        /// Shows the settings dialog (SteamGridDB API key, artwork protection and extra artwork sources).
        /// </summary>
        internal async Task ShowSettingsAsync()
        {
            string currentApiKey = AppSettings.SteamGridDbApiKey ?? string.Empty;
            bool currentLock = AppSettings.LockArtwork;

            TextBox apiKeyBox = new TextBox
            {
                Header = "SteamGridDB API key",
                PlaceholderText = "From steamgriddb.com/profile/preferences/api",
                Text = currentApiKey
            };
            apiKeyBox.GotFocus += GameSearchBox_GotFocus;
            apiKeyBox.LostFocus += GameSearchBox_LostFocus;

            ToggleSwitch lockToggle = new ToggleSwitch
            {
                Header = "Protect customised artwork from being reset by the Xbox app",
                IsOn = currentLock
            };

            ToggleSwitch storeToggle = new ToggleSwitch
            {
                Header = "Also offer artwork from Xbox Store, PlayStation Store and IGN",
                IsOn = AppSettings.UseStoreSources
            };

            ToggleSwitch lookAfterToggle = new ToggleSwitch
            {
                Header = "Put my covers back when the Xbox app resets them, and find covers for games without one",
                IsOn = AppSettings.LookAfterCovers
            };

            TextBox steamPathBox = new TextBox
            {
                Header = "Steam folder (only if Steam is not in Program Files)",
                PlaceholderText = SteamLibraryScanner.DefaultSteamPaths[0],
                Text = AppSettings.SteamPath ?? string.Empty
            };
            steamPathBox.GotFocus += GameSearchBox_GotFocus;
            steamPathBox.LostFocus += GameSearchBox_LostFocus;

            ToggleSwitch launchersToggle = new ToggleSwitch
            {
                Header = "Look for missing games in Steam, Epic, EA, Ubisoft, Battle.net and RecompLauncher",
                IsOn = AddGames.IncludeLaunchers
            };

            CheckBox forgetBox = new CheckBox { Content = "Forget the names, programs and ticks I chose on the Add games tab" };

            StackPanel panel = new StackPanel { Spacing = 16 };
            panel.Children.Add(apiKeyBox);
            panel.Children.Add(steamPathBox);
            panel.Children.Add(lockToggle);
            panel.Children.Add(lookAfterToggle);
            panel.Children.Add(storeToggle);
            panel.Children.Add(launchersToggle);
            panel.Children.Add(forgetBox);

            panel.Children.Add(new TextBlock
            {
                Text = "Protected artwork is made read-only. Restoring a backup removes the protection for that game.\n\nVersion " + UpdateService.CurrentVersion.ToString(3) + ". New versions show up at the top of the widget.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.7
            });

            ContentDialog dialog = CreateDialog("Covers and library", new ScrollViewer { Content = panel }, "Save");

            if (!await ConfirmAsync(dialog))
            {
                return;
            }

            AppSettings.SteamGridDbApiKey = apiKeyBox.Text;
            AppSettings.LockArtwork = lockToggle.IsOn;
            AppSettings.UseStoreSources = storeToggle.IsOn;
            AppSettings.LookAfterCovers = lookAfterToggle.IsOn;
            AppSettings.SteamPath = steamPathBox.Text;
            await AddGames.ApplySettingsAsync(launchersToggle.IsOn, forgetBox.IsChecked == true);

            if (currentLock != lockToggle.IsOn)
            {
                await ApplyArtworkLockAsync(lockToggle.IsOn);
            }

            if ((apiKeyBox.Text ?? string.Empty).Trim() != currentApiKey)
            {
                // Matches made with a different key (or none) may be incomplete
                for (int i = 0; i < 300 && IsBusy; i++)
                {
                    await Task.Delay(200);   // a load with the old key is still running, and a second one would be refused
                }

                await GameInfoCache.ClearAsync();
                await LoadGameEntriesAsync();
            }
            else
            {
                StatusText.Text = "Settings saved";
            }
        }

        /// <summary>
        /// Goes on where the setup guide stopped: reads the library again when a key was added, then finds covers.
        /// </summary>
        internal async Task FinishSetupAsync(bool keyChanged, bool fix)
        {
            // The library loads when this page opens; a big one takes a while
            for (int i = 0; i < 300 && (IsBusy || GameEntries.Count == 0) && (IsBusy || i < 15); i++)
            {
                await Task.Delay(200);
            }

            if (keyChanged && !IsBusy)
            {
                await GameInfoCache.ClearAsync();
                await LoadGameEntriesAsync();
            }

            if (fix && !IsBusy && GameEntries.Count > 0)
            {
                SelectTab(LibraryTab.Games);
                await FixLibraryAsync();
            }
        }

        /// <summary>
        /// Locks or unlocks every customised image (the ones with a saved .new copy).
        /// </summary>
        private async Task ApplyArtworkLockAsync(bool locked)
        {
            int count = 0;

            foreach (GameEntry game in GameEntries.Where(g => g.ImageFolder != null && !string.IsNullOrEmpty(g.ImageFilePath)).ToList())
            {
                string imageFileName = Path.GetFileName(game.ImageFilePath);

                if (await game.ImageFolder.TryGetItemAsync(GetSiblingFileName(imageFileName, newImageExtension)) == null)
                {
                    continue;
                }

                string imagePath = Path.Combine(game.ImageFolder.Path, imageFileName);

                if (locked ? ArtworkFileLock.Lock(imagePath) : ArtworkFileLock.Unlock(imagePath))
                {
                    count++;
                }
            }

            StatusText.Text = $"Settings saved, artwork protection {(locked ? "enabled" : "removed")} for {count} game{(count == 1 ? string.Empty : "s")}";
        }
    }
}
