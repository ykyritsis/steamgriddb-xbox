using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.LibraryManager;

namespace SteamGridDB.Xbox
{
    // Names for EA app games. There is no public ID-to-name source for EA, but every game the EA app (or Origin)
    // installs has __Installer\installerdata.xml listing its content IDs and title, so they are read from disk.
    public sealed partial class PrimaryWidget
    {
        private Task<Dictionary<string, string>> eaGameNamesTask;

        private async Task<string> GetEaGameNameAsync(string eaId)
        {
            if (string.IsNullOrEmpty(eaId))
            {
                return null;
            }

            try
            {
                if (eaGameNamesTask == null)
                {
                    eaGameNamesTask = LoadEaGameNamesAsync();
                }

                Dictionary<string, string> names = await eaGameNamesTask;

                // Xbox IDs may carry a prefix (Origin.OFR.50.0001234); match the full ID, then the part after the last dot
                if (names.TryGetValue(eaId, out string name) ||
                    names.TryGetValue(eaId.Substring(eaId.LastIndexOf('.') + 1), out name))
                {
                    return name;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error reading EA game names: {ex.Message}");
            }

            return null;
        }

        private static async Task<Dictionary<string, string>> LoadEaGameNamesAsync()
        {
            Dictionary<string, string> cached = await EaNameCache.TryLoadAsync();

            if (cached != null)
            {
                return cached;
            }

            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (EaInstall install in await Task.Run(() => LauncherLibraries.FindEaInstalls()))
            {
                foreach (string id in install.ContentIds)
                {
                    names[id] = install.Title;
                }
            }

            await EaNameCache.SaveAsync(names);

            return names;
        }
    }
}
