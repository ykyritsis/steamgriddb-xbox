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
    // Closing and reopening the Xbox app around changes to its library.
    public sealed partial class PrimaryWidget
    {
        /// <summary>
        /// Closes the Xbox app completely before its custom library is written, asking the user to close it when that
        /// cannot be done automatically.
        /// </summary>
        /// <returns>False if the user cancelled.</returns>
        internal async Task<bool> EnsureXboxAppClosedAsync()
        {
            StatusText.Text = "Updating the Xbox app's library...";

            // Remember whether to bring the Xbox app back afterwards
            reopenXboxAppAfterWrite = await CustomLibraryWriter.GetRunningProcessCountAsync() > 0;

            bool closedAutomatically = await CustomLibraryWriter.TryCloseXboxAppAsync();

            // Any Xbox app process left running saves its own copy of the library over the file (seen in testing:
            // entries written while XboxPcTray was still running were wiped), so do not write until it has exited
            int stillRunning = closedAutomatically ? 0 : await CustomLibraryWriter.GetRunningProcessCountAsync();

            while (stillRunning != 0)
            {
                ContentDialog closeDialog = CreateDialog(
                    "Close the Xbox app",
                    (stillRunning > 0 ? $"The Xbox app is still running ({stillRunning} process{(stillRunning == 1 ? string.Empty : "es")}). " : "The Xbox app could not be closed automatically. ") +
                    "It saves over its library while running, so please close it completely - including its icon in the system tray " +
                    "(right-click > Exit) - then press Continue.",
                    "Continue");

                if (await closeDialog.ShowAsync() != ContentDialogResult.Primary)
                {
                    return false;
                }

                // -1 means it cannot be checked without diagnostic access - trust the user
                stillRunning = await CustomLibraryWriter.GetRunningProcessCountAsync();

                if (stillRunning < 0)
                {
                    break;
                }
            }

            await Task.Delay(1000);

            return true;
        }

        // Set by EnsureXboxAppClosedAsync: the Xbox app was open, so it is reopened once the library has been written
        private bool reopenXboxAppAfterWrite;

        /// <summary>
        /// Brings the Xbox app back after its library was written, if it was open before. Returns true when it is running.
        /// </summary>
        internal async Task<bool> ReopenXboxAppAsync()
        {
            await Task.Delay(1500);

            if (await CustomLibraryWriter.GetRunningProcessCountAsync() > 0)
            {
                // In Xbox full screen experience Windows restarts the Xbox app within a second of closing it, so it may
                // already have loaded the old library - close it once more so the next start reads the new one
                await CustomLibraryWriter.TryCloseXboxAppAsync();
                await Task.Delay(1500);

                if (await CustomLibraryWriter.GetRunningProcessCountAsync() > 0)
                {
                    return true;
                }

                reopenXboxAppAfterWrite = true;
            }

            return reopenXboxAppAfterWrite && await CustomLibraryWriter.TryLaunchXboxAppAsync();
        }

        private static string GetSteamLaunchUrl(string appId) => $"steam://rungameid/{appId}";

        private static bool LaunchesSteamApp(string launchArguments, string appId)
        {
            return !string.IsNullOrEmpty(launchArguments) &&
                   launchArguments.Split(new[] { ' ', '"' }, StringSplitOptions.RemoveEmptyEntries)
                                  .Any(a => string.Equals(a.TrimEnd('/'), GetSteamLaunchUrl(appId), StringComparison.OrdinalIgnoreCase));
        }
    }
}
