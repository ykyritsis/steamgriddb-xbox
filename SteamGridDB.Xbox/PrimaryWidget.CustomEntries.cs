using System;
using System.Threading.Tasks;

using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // Removing custom games and apps from the Xbox app's library.
    public sealed partial class PrimaryWidget
    {
        private async void RemoveCustomEntry_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is GameEntry entry && GamePlatformHelper.IsCustomLibrary(entry.Platform))
            {
                await RemoveCustomEntryAsync(entry);
            }
        }

        internal async Task RemoveCustomEntryAsync(GameEntry entry)
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            ContentDialog confirm = CreateDialog(
                "Remove from the Xbox app",
                $"Remove {entry.Name} from the Xbox app's library? This does not uninstall anything; you can add it again in the Xbox app.",
                "Remove");

            if (await confirm.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            await RunRemovalAsync(entry.Name, () => CustomLibraryWriter.RemoveEntriesAsync(new[] { entry.XboxPlatformId }, entry.Platform == GamePlatform.App));
        }

        private async void Rename_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentSelectedGame is GameEntry entry && await RenameAsync(entry) && CurrentSelectedGame == entry)
            {
                await LoadGridSelectionPanelAsync(entry);   // the covers for this name
            }
        }

        /// <summary>Another name for an added game or app. A launcher's game has the name its launcher gives it.</summary>
        internal async Task<bool> RenameAsync(GameEntry entry)
        {
            if (IsBusy)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return false;
            }

            var box = new TextBox { Text = entry.Name, IsSpellCheckEnabled = false, CornerRadius = new CornerRadius(8) };
            box.GotFocus += GameSearchBox_GotFocus;
            box.LostFocus += GameSearchBox_LostFocus;

            if (!await ConfirmAsync(CreateDialog("Name", box, "Save")))
            {
                return false;
            }

            string name = box.Text.Trim();

            if (name.Length == 0 || name == entry.Name)
            {
                return false;
            }

            IsBusy = true;

            try
            {
                if (!await CustomLibraryWriter.RenameAsync(entry.XboxPlatformId, name, entry.Platform == GamePlatform.App))
                {
                    StatusText.Text = $"{entry.Name} is no longer in the Xbox app";

                    return false;
                }

                entry.Name = name;
                entry.SteamGridDbGameId = null;   // belongs to the old name
                entry.HasSteamGridDBMatch = false;
                StatusText.Text = CustomLibraryWriter.LastChangeWaits ? $"Now called {name} - {restartHint}" : $"Now called {name}";

                // What is on screen is right already
                loadedManifestSignature = null;

                return true;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not change the name: {ex.Message}";

                return false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task RunRemovalAsync(string what, Func<Task<int>> remove)
        {
            IsBusy = true;

            try
            {
                StatusText.Text = $"Removing {what} from the Xbox app...";

                int removed = await remove();

                if (removed == 0)
                {
                    StatusText.Text = "Nothing to remove - it may already be gone from the Xbox app";
                }
                else if (CustomLibraryWriter.LastRemovalWaits)
                {
                    StatusText.Text = $"Removed {what}. The Xbox app shows it until you press Show in Xbox app";

                    // Its files are the same as before, so the list would not be read again by itself
                    loadedManifestSignature = null;
                }
                else if (!CustomLibraryWriter.LastCommitUsedHelper && CustomLibraryWriter.IsHelperAvailable)
                {
                    StatusText.Text = $"Removed {what}, but the widget's helper did not respond, so the Xbox app may put it back. Restart the PC and try again if it reappears.";
                }
                else
                {
                    StatusText.Text = $"Removed {what} from the Xbox app";
                }

                manifestReloadPending = true;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not remove {what}: {ex.Message}";
            }
            finally
            {
                IsBusy = false;

                RefreshDisplayedEntries();

                // Reload so the list matches the Xbox app's library again
                ReloadIfPending();
            }
        }
    }
}
