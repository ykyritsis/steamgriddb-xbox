using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Windows.Networking.Connectivity;
using Windows.Storage;

using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.Stores;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    public class TitleResult
    {
        public string Title { get; set; }

        /// <summary>False when the user should confirm the title.</summary>
        public bool IsSure { get; set; }

        /// <summary>Whether a store confirmed the title, so it can be remembered.</summary>
        public bool WasFound { get; set; }

        /// <summary>Other titles it could be, best first.</summary>
        public List<string> Suggestions { get; set; } = new List<string>();
    }

    /// <summary>
    /// Finds a game's real title from its folder name and the product name inside its program, checked against
    /// SteamGridDB, or against the console stores when there is no SteamGridDB key.
    /// </summary>
    public static class GameTitleResolver
    {
        private const int maxSearches = 5;
        private const int maxSuggestions = 6;

        /// <param name="client">SteamGridDB client, or null without an API key.</param>
        public static async Task<TitleResult> ResolveAsync(ScannedGame game, string exePath, SteamGridDbClient client)
        {
            if (game.TitleIsKnown)
            {
                return new TitleResult { Title = game.RawName, IsSure = true, WasFound = true };
            }

            List<string> names = TitleMatcher.GetSearchNames(game.RawName);

            foreach (string programName in await GetProgramNamesAsync(exePath))
            {
                names.AddRange(TitleMatcher.GetSearchNames(programName).Where(n => !names.Contains(n, StringComparer.OrdinalIgnoreCase)));
            }

            string fallback = names.FirstOrDefault() ?? game.RawName;

            // Expanded abbreviations come out in lower case; the folder's own spelling reads better
            if (names.Count > 1 && fallback == fallback.ToLowerInvariant())
            {
                fallback = names[1];
            }

            if (NetworkInformation.GetInternetConnectionProfile() == null)
            {
                // Nothing to check against, so use the cleaned-up name and look it up next time
                return new TitleResult { Title = fallback, IsSure = names.Count > 0 };
            }

            var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            foreach (string name in names.Take(maxSearches))
            {
                foreach (string candidate in await SearchAsync(name, client))
                {
                    double score = TitleMatcher.Score(name, candidate);

                    if (!scores.TryGetValue(candidate, out double known) || score > known)
                    {
                        scores[candidate] = score;
                    }
                }

                // Names are tried best first, so a sure match ends the search
                if (scores.Values.Any(s => s >= TitleMatcher.SureScore))
                {
                    break;
                }
            }

            List<KeyValuePair<string, double>> ranked = scores.Where(s => s.Value > 0.2).OrderByDescending(s => s.Value).ThenBy(s => s.Key.Length).ToList();
            bool sure = ranked.Count > 0 && ranked[0].Value >= TitleMatcher.SureScore;

            return new TitleResult
            {
                Title = sure ? ranked[0].Key : fallback,
                IsSure = sure,
                WasFound = sure,
                Suggestions = ranked.Select(r => r.Key).Take(maxSuggestions).ToList()
            };
        }

        private static async Task<List<string>> SearchAsync(string name, SteamGridDbClient client)
        {
            var titles = new List<string>();

            try
            {
                if (client != null)
                {
                    titles.AddRange((await client.SearchGameByNameAsync(name)).Select(g => g.Name));
                }

                if (titles.Count == 0 && AppSettings.UseStoreSources)
                {
                    titles.AddRange((await StoreArtworkClient.SearchAllAsync(name)).Select(a => a.Title));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Title search failed for {name}: {ex.Message}");
            }

            return titles.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Replace("™", string.Empty).Replace("®", string.Empty).Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// The names a program carries in its version details, then its file name.
        /// </summary>
        private static async Task<List<string>> GetProgramNamesAsync(string exePath)
        {
            var names = new List<string>();

            if (string.IsNullOrEmpty(exePath))
            {
                return names;
            }

            try
            {
                StorageFile file = await StorageFile.GetFileFromPathAsync(exePath);
                string[] keys = { "System.Software.ProductName", "System.FileDescription" };
                IDictionary<string, object> details = await file.Properties.RetrievePropertiesAsync(keys);

                names.AddRange(keys.Select(k => details.TryGetValue(k, out object value) ? value as string : null));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not read the details of {exePath}: {ex.Message}");
            }

            names.Add(Path.GetFileNameWithoutExtension(exePath));

            return names.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        }
    }
}
