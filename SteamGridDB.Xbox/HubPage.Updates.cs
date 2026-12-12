using System;
using System.Threading.Tasks;

using Windows.UI.Xaml;

using SteamGridDB.Xbox.Services;

namespace SteamGridDB.Xbox
{
    // Checking for and installing new releases of the widget. It sits in the frame so every tab shows it.
    public sealed partial class HubPage
    {
        private static readonly TimeSpan updateInterval = TimeSpan.FromHours(6);

        private readonly DispatcherTimer updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        private UpdateInfo availableUpdate;
        private DateTime updateChecked = DateTime.MinValue;
        private bool updating;

        /// <summary>
        /// Looks for a newer release now, and again every few hours: Game Bar can keep a widget open for days.
        /// </summary>
        private void StartUpdateChecks()
        {
            updateTimer.Tick += async (s, e) => await CheckForUpdateAsync();
            updateTimer.Start();

            if (widget != null)
            {
                // The timer stands still while Game Bar has the widget suspended
                widget.VisibleChanged += async (s, e) =>
                    await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, async () => await CheckForUpdateAsync());
            }

            var _ = CheckForUpdateAsync();
        }

        private async Task CheckForUpdateAsync()
        {
            if (updating || DateTime.UtcNow - updateChecked < updateInterval)
            {
                return;
            }

            updateChecked = DateTime.UtcNow;
            UpdateInfo found = await UpdateService.CheckAsync();

            if (found != null && !updating)
            {
                availableUpdate = found;
                UpdateText.Text = $"Version {found.DisplayVersion} is ready. You have {UpdateService.CurrentVersion.ToString(3)}";
                UpdateBar.Visibility = Visibility.Visible;
            }
        }

        private async void UpdateButton_Click(object sender, RoutedEventArgs e)
        {
            if (availableUpdate == null || updating)
            {
                return;
            }

            if ((LibraryFrame.Content as PrimaryWidget)?.IsWorking == true)
            {
                UpdateText.Text = "The Library tab is still working. Try again when it is done";

                return;
            }

            updating = true;
            UpdateButton.IsEnabled = false;
            UpdateText.Text = $"Downloading {availableUpdate.DisplayVersion}. The widget closes to finish: open it again from Game Bar";

            // The helpers of the other tabs are part of the package too. They stop first, and the open tab stops
            // asking for them so they stay stopped.
            (current?.Frame.Content as IHubPage)?.SetActive(false);
            CompanionLink.Send("quit");
            AgentLink.Send("quit", string.Empty);

            // Windows closes the widget when the update installs, so execution only continues here if it failed
            string error = await UpdateService.InstallAsync(availableUpdate);

            UpdateText.Text = error == null
                ? "Updated. Close the widget and open it again"
                : $"Update failed: {error}. You can also run the installer from the Releases page";
            UpdateButton.Content = "Try again";
            UpdateButton.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
            UpdateButton.IsEnabled = true;
            (current?.Frame.Content as IHubPage)?.SetActive(true);
            updating = false;
        }
    }
}
