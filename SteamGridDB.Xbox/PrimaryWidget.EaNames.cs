using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Windows.Storage;
using SteamGridDB.Xbox.Services;


namespace SteamGridDB.Xbox
{
    // Names for EA app games. There is no public ID-to-name source for EA, but every game the EA app (or Origin)
    // installs has __Installer\installerdata.xml listing its content IDs and title, so they are read from disk.
    public sealed partial class PrimaryWidget
    {
        private Task<Dictionary<string, string>> eaGameNamesTask;

        private static readonly string[] eaLibraryFolders =
        {
            @"Program Files\EA Games",
            @"Program Files (x86)\EA Games",
            @"Program Files\Origin Games",
            @"Program Files (x86)\Origin Games",
            @"EA Games",
            @"Origin Games",
            @"Games\EA Games",
            @"Games\Origin Games"
        };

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
            List<string> roots = new List<string>();

            // The EA app's chosen install folder
            foreach (string iniPath in new[] { @"C:\ProgramData\EA Desktop\machine.ini" })
            {
                try
                {
                    StorageFile ini = await StorageFile.GetFileFromPathAsync(iniPath);

                    foreach (string line in await FileIO.ReadLinesAsync(ini))
                    {
                        int equals = line.IndexOf('=');

                        if (equals > 0 && line.Substring(0, equals).Trim().EndsWith("downloadinplacedir", StringComparison.OrdinalIgnoreCase))
                        {
                            roots.Add(line.Substring(equals + 1).Trim());
                        }
                    }
                }
                catch (Exception)
                {
                    // EA app not installed
                }
            }

            // Default and common library folders on every drive
            for (char drive = 'C'; drive <= 'Z'; drive++)
            {
                try
                {
                    await StorageFolder.GetFolderFromPathAsync($@"{drive}:\");
                }
                catch (Exception)
                {
                    continue;
                }

                roots.AddRange(eaLibraryFolders.Select(folder => $@"{drive}:\{folder}"));
            }

            foreach (string root in roots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                IReadOnlyList<StorageFolder> gameFolders;

                try
                {
                    gameFolders = await (await StorageFolder.GetFolderFromPathAsync(root)).GetFoldersAsync();
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (StorageFolder gameFolder in gameFolders)
                {
                    try
                    {
                        StorageFile installerData = await StorageFile.GetFileFromPathAsync(System.IO.Path.Combine(gameFolder.Path, "__Installer", "installerdata.xml"));
                        string xml = await FileIO.ReadTextAsync(installerData);
                        string title = GetEaTitle(xml) ?? gameFolder.Name;

                        foreach (Match id in Regex.Matches(xml, @"<contentID>\s*([^<\s]+)\s*</contentID>", RegexOptions.IgnoreCase))
                        {
                            names[id.Groups[1].Value] = title;
                        }
                    }
                    catch (Exception)
                    {
                        // Not an EA game folder, or unreadable
                    }
                }
            }

            await EaNameCache.SaveAsync(names);

            return names;
        }

        private static string GetEaTitle(string xml)
        {
            string[] patterns =
            {
                @"<gameTitle\s+locale=""en_US""\s*>([^<]+)</gameTitle>",
                @"<localeInfo\s+locale=""en_US""\s*>.*?<title>([^<]+)</title>",
                @"<gameTitle[^>]*>([^<]+)</gameTitle>",
                @"<title>([^<]+)</title>"
            };

            foreach (string pattern in patterns)
            {
                Match match = Regex.Match(xml, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline);

                if (match.Success && !string.IsNullOrWhiteSpace(match.Groups[1].Value))
                {
                    return WebUtility.HtmlDecode(match.Groups[1].Value.Trim());
                }
            }

            return null;
        }
    }
}
