using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.Artwork;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // Says what Fix changes before its first time, and takes everything back when the player wants that.
    public sealed partial class PrimaryWidget
    {
        private static TextBlock Words(string text) => new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };

        /// <summary>Before the first Fix, and the first one after everything was taken back. False when the player would rather not.</summary>
        private async Task<bool> ExplainFixAsync()
        {
            if (AppSettings.FixExplained && !Launchers.RepairsOff)
            {
                return true;
            }

            ContentDialog ask = CreateDialog("What Fix changes", new ScrollViewer
            {
                Content = Words(
                    "\u2022  Keeps the lists the Xbox app reads about your Steam and Ubisoft games right, in the background\n\n" +
                    "\u2022  Puts an empty folder in an EA game the Xbox app can't find. Windows may ask for permission\n\n" +
                    "\u2022  Removes copies of games you have twice, and finds covers for games without one\n\n" +
                    "\u2022  Restarts the Xbox app\n\n" +
                    "Your games' own files stay as they are. Undo everything in Settings takes it back.")
            }, "Fix");

            if (!await ConfirmAsync(ask))
            {
                return false;
            }

            AppSettings.FixExplained = true;

            if (Launchers.RepairsOff)
            {
                await Launchers.TurnRepairsOnAsync();
                AppSettings.LookAfterCovers = true;
            }

            return true;
        }

        internal async Task UndoEverythingAsync()
        {
            for (int i = 0; i < 300 && IsBusy; i++)
            {
                await Task.Delay(200);   // the library may still be loading
            }

            if (IsBusy || fixing)
            {
                StatusText.Text = "Please wait for the current operation to finish";

                return;
            }

            // Off first, or a cover would be put back the moment it is gone
            bool lookedAfter = AppSettings.LookAfterCovers;
            AppSettings.LookAfterCovers = false;
            IsBusy = true;
            StatusText.Text = "Putting everything back. Windows may ask for permission...";
            string result = null;

            try
            {
                result = await CustomLibraryWriter.UndoEverythingAsync();

                if (result != null)
                {
                    await CoverVault.ClearAsync();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Undo failed: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }

            if (result == null)
            {
                AppSettings.LookAfterCovers = lookedAfter;
                StatusText.Text = "Could not put everything back. Try again in a moment";

                return;
            }

            await ReadAgainAsync();

            Dictionary<string, string> done = result.Split(';').Select(p => p.Split(new[] { '=' }, 2)).Where(p => p.Length == 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]);
            int Number(string key) => done.TryGetValue(key, out string text) && int.TryParse(text, out int value) ? value : 0;

            var lines = new List<string>();

            if (Number("covers") > 0)
            {
                lines.Add($"{Count(Number("covers"), "original cover")} back");
            }

            if (Number("steam") + Number("ubisoft") + Number("ea") > 0)
            {
                lines.Add("The launchers' files are as they were");
            }

            if (Number("optiscaler") > 0)
            {
                lines.Add($"OptiScaler removed from {Count(Number("optiscaler"), "game")}");
            }

            if (done.TryGetValue("notes", out string notes))
            {
                lines.AddRange(notes.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            }

            if (lines.Count == 0)
            {
                lines.Add("There was nothing to put back");
            }

            StatusText.Text = "Everything is put back";

            ContentDialog dialog = CreateDialog("Put back", new ScrollViewer
            {
                Content = Words(string.Join("\n\n", lines.Select(l => "\u2022  " + l)) + "\n\nGames you added to the Xbox app are still there. Repairs stay off until you press Fix.")
            }, string.Empty);
            dialog.CloseButtonText = "Close";
            await ConfirmAsync(dialog);
        }
    }
}
