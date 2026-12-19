using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Windows.ApplicationModel;
using Windows.Storage;

using SteamGridDB.Xbox.Services.LibraryManager;

namespace SteamGridDB.Xbox.Services.Xbox
{
    /// <summary>
    /// The launchers whose games the Xbox app finds by itself. The helper keeps what it reads about them in order (see
    /// Helper\Library\SteamDetails.cs, UbisoftList.cs and EaAddOn.cs), so their games need no entry of the player's own.
    /// </summary>
    public static class Launchers
    {
        private static readonly string[] prefixes = { "steam:", "ubi:", "ea:", "bnet:" };
        private static readonly Regex ubisoftLink = new Regex(@"uplay://launch/(\d+)", RegexOptions.IgnoreCase);

        private static bool started;

        /// <summary>It starts with Windows, but not before the first sign-in after installing. An extra one ends by itself.</summary>
        public static async Task StartHelperAsync(bool again = false)
        {
            if (started && !again)
            {
                return;
            }

            started = true;

            try
            {
                await FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync("Steam");
            }
            catch (Exception ex)
            {
                started = false;
                System.Diagnostics.Debug.WriteLine($"Could not start the launcher helper: {ex.Message}");
            }
        }

        private static string OffFile => Path.Combine(ApplicationData.Current.LocalFolder.Path, "Steam", "off");

        /// <summary>After "Undo everything" the helper leaves the launchers' files alone (see Helper\Library\Undo.cs).</summary>
        public static bool RepairsOff => NativeFiles.FileExists(OffFile);

        public static async Task TurnRepairsOnAsync()
        {
            try
            {
                await (await StorageFile.GetFileFromPathAsync(OffFile)).DeleteAsync();
            }
            catch (FileNotFoundException)
            {
                // On already
            }

            await StartHelperAsync(true);
        }

        public static bool IsFoundByXboxApp(string storeId) => prefixes.Any(p => (storeId ?? string.Empty).StartsWith(p, StringComparison.OrdinalIgnoreCase));

        /// <summary>The game of a launcher that a link starts, as the Xbox app names it. Null for anything else.</summary>
        public static string StoreIdOfLink(string arguments)
        {
            string link = (arguments ?? string.Empty).Trim().Trim('"').TrimEnd('/');

            if (link.StartsWith(CustomLibraryWriter.SteamLaunchPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return "steam:" + link.Substring(CustomLibraryWriter.SteamLaunchPrefix.Length);
            }

            Match ubisoft = ubisoftLink.Match(link);

            return ubisoft.Success ? "ubi:" + ubisoft.Groups[1].Value : null;
        }

        /// <summary>
        /// EA games the Xbox app leaves out, because it looks for their program in the wrong folder. The helper has the
        /// same rule (see Helper\Library\EaPlaces.cs) and puts it right.
        /// </summary>
        public static Task<List<string>> GetHiddenEaGamesAsync() => Task.Run(() =>
        {
            const string root = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
            var hidden = new List<string>();

            foreach (string key in NativeRegistry.GetSubKeys(root).Select(name => root + "\\" + name))
            {
                if (NativeRegistry.GetText(key, "UninstallString").IndexOf("EAInstaller", StringComparison.OrdinalIgnoreCase) < 0 ||
                    !NativeRegistry.GetText(key, "Publisher").StartsWith("Electronic Arts", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string folder = NativeRegistry.GetText(key, "InstallLocation").Replace('/', '\\').TrimEnd('\\');
                string program = NativeRegistry.GetText(key, "DisplayIcon").Trim('"').Replace('/', '\\');

                // Bought on Steam: the Xbox app has those from Steam already
                if (folder.Length > 3 && folder.IndexOf(@"\steamapps\", StringComparison.OrdinalIgnoreCase) < 0 &&
                    program.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase) && program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && NativeFiles.FileExists(program))
                {
                    string place = folder + program.Substring(program.LastIndexOf('\\'));

                    if (!NativeFiles.FileExists(place) && !NativeFiles.FolderExists(place))
                    {
                        string name = NativeRegistry.GetText(key, "DisplayName");
                        hidden.Add(name.Length > 0 ? name : folder.Substring(folder.LastIndexOf('\\') + 1));
                    }
                }
            }

            return hidden;
        });

        /// <summary>EA is connected to the Xbox app, but only once something asks for it: its games come and go.</summary>
        public static Task<bool> IsEaLateAsync() => Task.Run(() =>
            (NativeFiles.ReadText(Path.Combine(ApplicationData.Current.LocalFolder.Path, "Steam", "ea.txt")) ?? string.Empty).StartsWith("late", StringComparison.Ordinal));
    }
}
