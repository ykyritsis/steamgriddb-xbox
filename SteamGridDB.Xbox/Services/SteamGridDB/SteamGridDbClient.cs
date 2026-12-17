using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Windows.Web.Http;
using Windows.Web.Http.Headers;

using SteamGridDB.Xbox.Services.SteamGridDB.Models;

namespace SteamGridDB.Xbox.Services.SteamGridDB
{
    /// <summary>
    /// Client for interacting with the SteamGridDB API.
    /// Documentation: https://www.steamgriddb.com/api/v2
    /// </summary>
    public class SteamGridDbClient : IDisposable
    {
        private readonly HttpClient httpClient;
        private readonly string baseUrl = "https://www.steamgriddb.com/api/v2";
        private readonly TimeSpan timeout;
        private const int maxRateLimitRetries = 3;
        private bool disposed = false;

        /// <summary>
        /// Initialises a new SteamGridDB client with API key.
        /// </summary>
        /// <param name="apiKey">SteamGridDB API key.</param>
        /// <param name="timeoutSeconds">Request timeout in seconds (default is 30).</param>
        public SteamGridDbClient(string apiKey, int timeoutSeconds = 30)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new ArgumentException("API key is required", nameof(apiKey));
            }

            if (timeoutSeconds <= 0)
            {
                throw new ArgumentException("Timeout must be greater than 0", nameof(timeoutSeconds));
            }

            timeout = TimeSpan.FromSeconds(timeoutSeconds);

            httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");
            httpClient.DefaultRequestHeaders.Accept.Add(new HttpMediaTypeWithQualityHeaderValue("application/json"));
        }

        /// <summary>
        /// Whether SteamGridDB accepts the key. Searching would not tell: it also works with a wrong key or none.
        /// </summary>
        public async Task<bool> IsKeyAcceptedAsync(CancellationToken cancellationToken = default)
        {
            var response = await GetAsync<SteamGridDbResponse<SteamGridDbGame>>($"{baseUrl}/games/id/3800", cancellationToken);

            return response != null && response.Success;
        }

        /// <summary>
        /// Searches for a game by name.
        /// </summary>
        /// <param name="term">Search term.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of matching games.</returns>
        public async Task<List<SteamGridDbGame>> SearchGameByNameAsync(string term, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(term))
            {
                throw new ArgumentException("Search term cannot be empty", nameof(term));
            }

            var url = $"{baseUrl}/search/autocomplete/{Uri.EscapeDataString(term)}";
            var response = await GetAsync<SteamGridDbResponse<List<SteamGridDbGame>>>(url, cancellationToken);

            if (response != null && response.Success && response.Data != null)
            {
                return response.Data;
            }

            return new List<SteamGridDbGame>();
        }

        /// <summary>
        /// Searches by name and returns the first result whose name matches exactly, ignoring case, punctuation and trademark symbols.
        /// </summary>
        /// <param name="name">Game name.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Matching game or null.</returns>
        public async Task<SteamGridDbGame> FindGameByExactNameAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            List<SteamGridDbGame> results = await SearchGameByNameAsync(name, cancellationToken);
            string normalisedName = Stores.StoreArtworkClient.NormaliseTitle(name);

            return results.FirstOrDefault(g => Stores.StoreArtworkClient.NormaliseTitle(g.Name) == normalisedName);
        }

        /// <summary>
        /// Gets game by platform-specific ID (e.g., Steam ID, GOG ID).
        /// </summary>
        /// <param name="platform">Platform type (steam, gog, epic, etc).</param>
        /// <param name="platformId">Platform-specific game ID.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Game information or null.</returns>
        public async Task<SteamGridDbGame> GetGameByPlatformIdAsync(string platform, string platformId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(platform))
            {
                throw new ArgumentException("Platform cannot be empty", nameof(platform));
            }

            if (string.IsNullOrWhiteSpace(platformId))
            {
                throw new ArgumentException("Platform ID cannot be empty", nameof(platformId));
            }

            var url = $"{baseUrl}/games/{platform}/{Uri.EscapeDataString(platformId)}";
            var response = await GetAsync<SteamGridDbResponse<SteamGridDbGame>>(url, cancellationToken);

            if (response != null && response.Success)
            {
                return response.Data;
            }

            return null;
        }

        /// <summary>
        /// Gets grids (box art) for a game by platform ID.
        /// </summary>
        /// <param name="platform">Platform type (steam, gog, epic, etc).</param>
        /// <param name="platformId">Platform-specific game ID.</param>
        /// <param name="dimensions">Preferred dimensions (e.g., new[] { "600x900", "920x430" }). Use null for all sizes.</param>
        /// <param name="styles">Styles to filter by (e.g., new[] { "alternate", "white_logo" }). Use null for all styles.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of available grids.</returns>
        public async Task<List<SteamGridDbGrid>> GetGridsByPlatformIdAsync(string platform, string platformId, string[] dimensions = null, string[] styles = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(platform))
            {
                throw new ArgumentException("Platform cannot be empty", nameof(platform));
            }

            if (string.IsNullOrWhiteSpace(platformId))
            {
                throw new ArgumentException("Platform ID cannot be empty", nameof(platformId));
            }

            var urlBuilder = new StringBuilder($"{baseUrl}/grids/{platform}/{Uri.EscapeDataString(platformId)}");

            // The Xbox app cannot show animated artwork
            var queryParams = new List<string> { "types=static" };

            if (dimensions != null && dimensions.Length > 0)
            {
                // API expects comma-separated: ?dimensions=600x900,920x430
                queryParams.Add($"dimensions={string.Join(",", dimensions.Select(d => Uri.EscapeDataString(d)))}");
            }

            if (styles != null && styles.Length > 0)
            {
                // API expects comma-separated: ?styles=alternate,white_logo
                queryParams.Add($"styles={string.Join(",", styles.Select(s => Uri.EscapeDataString(s)))}");
            }

            if (queryParams.Count > 0)
            {
                urlBuilder.Append("?");
                urlBuilder.Append(string.Join("&", queryParams));
            }

            var response = await GetAsync<SteamGridDbResponse<List<SteamGridDbGrid>>>(urlBuilder.ToString(), cancellationToken);

            if (response != null && response.Success && response.Data != null)
            {
                return response.Data;
            }

            return new List<SteamGridDbGrid>();
        }

        /// <summary>
        /// Gets square grids (box art) for a game by platform ID - convenience method.
        /// </summary>
        /// <param name="platform">Platform type (steam, gog, epic, etc).</param>
        /// <param name="platformId">Platform-specific game ID.</param>
        /// <param name="styles">Styles to filter by. Use null for all styles.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of square grids only.</returns>
        public async Task<List<SteamGridDbGrid>> GetSquareGridsByPlatformIdAsync(string platform, string platformId, string[] styles = null, CancellationToken cancellationToken = default)
        {
            return await GetGridsByPlatformIdAsync(platform, platformId, new[] { "512x512", "1024x1024" }, styles, cancellationToken);
        }

        /// <summary>
        /// Gets grids (box art) for a game by SteamGridDB game ID.
        /// </summary>
        /// <param name="gameId">SteamGridDB game ID.</param>
        /// <param name="dimensions">Preferred dimensions (e.g., new[] { "600x900", "920x430" }). Use null for all sizes.</param>
        /// <param name="styles">Styles to filter by (e.g., new[] { "alternate", "white_logo" }). Use null for all styles.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of available grids.</returns>
        public async Task<List<SteamGridDbGrid>> GetGridsByGameIdAsync(int gameId, string[] dimensions = null, string[] styles = null, CancellationToken cancellationToken = default)
        {
            if (gameId <= 0)
            {
                throw new ArgumentException("Game ID must be greater than 0", nameof(gameId));
            }

            var urlBuilder = new StringBuilder($"{baseUrl}/grids/game/{gameId}");

            // The Xbox app cannot show animated artwork
            var queryParams = new List<string> { "types=static" };

            if (dimensions != null && dimensions.Length > 0)
            {
                queryParams.Add($"dimensions={string.Join(",", dimensions.Select(d => Uri.EscapeDataString(d)))}");
            }

            if (styles != null && styles.Length > 0)
            {
                queryParams.Add($"styles={string.Join(",", styles.Select(s => Uri.EscapeDataString(s)))}");
            }

            if (queryParams.Count > 0)
            {
                urlBuilder.Append("?");
                urlBuilder.Append(string.Join("&", queryParams));
            }

            var response = await GetAsync<SteamGridDbResponse<List<SteamGridDbGrid>>>(urlBuilder.ToString(), cancellationToken);

            if (response != null && response.Success && response.Data != null)
            {
                return response.Data;
            }

            return new List<SteamGridDbGrid>();
        }

        /// <summary>
        /// Gets square grids (box art) for a game by SteamGridDB game ID - convenience method.
        /// </summary>
        /// <param name="gameId">SteamGridDB game ID.</param>
        /// <param name="styles">Styles to filter by. Use null for all styles.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of square grids only.</returns>
        public async Task<List<SteamGridDbGrid>> GetSquareGridsByGameIdAsync(int gameId, string[] styles = null, CancellationToken cancellationToken = default)
        {
            return await GetGridsByGameIdAsync(gameId, new[] { "512x512", "1024x1024" }, styles, cancellationToken);
        }

        /// <summary>
        /// Gets icons for a game by platform ID.
        /// </summary>
        /// <param name="platform">Platform type (steam, gog, epic, etc).</param>
        /// <param name="platformId">Platform-specific game ID.</param>
        /// <param name="dimensions">Preferred dimensions (e.g., new[] { "32", "64", "128" }). Use null for all sizes.</param>
        /// <param name="styles">Styles to filter by (e.g., new[] { "official", "custom" }). Use null for all styles.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of available icons.</returns>
        public async Task<List<SteamGridDbGrid>> GetIconsByPlatformIdAsync(string platform, string platformId, string[] dimensions = null, string[] styles = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(platform))
            {
                throw new ArgumentException("Platform cannot be empty", nameof(platform));
            }

            if (string.IsNullOrWhiteSpace(platformId))
            {
                throw new ArgumentException("Platform ID cannot be empty", nameof(platformId));
            }

            var urlBuilder = new StringBuilder($"{baseUrl}/icons/{platform}/{Uri.EscapeDataString(platformId)}");

            // The Xbox app cannot show animated artwork
            var queryParams = new List<string> { "types=static" };

            if (dimensions != null && dimensions.Length > 0)
            {
                queryParams.Add($"dimensions={string.Join(",", dimensions.Select(d => Uri.EscapeDataString(d)))}");
            }

            if (styles != null && styles.Length > 0)
            {
                queryParams.Add($"styles={string.Join(",", styles.Select(s => Uri.EscapeDataString(s)))}");
            }

            if (queryParams.Count > 0)
            {
                urlBuilder.Append("?");
                urlBuilder.Append(string.Join("&", queryParams));
            }

            var response = await GetAsync<SteamGridDbResponse<List<SteamGridDbGrid>>>(urlBuilder.ToString(), cancellationToken);

            if (response != null && response.Success && response.Data != null)
            {
                return response.Data;
            }

            return new List<SteamGridDbGrid>();
        }

        /// <summary>
        /// Gets square icons for a game by platform ID - convenience method.
        /// Icons are typically square, but this ensures only 1:1 ratio icons are returned.
        /// </summary>
        /// <param name="platform">Platform type (steam, gog, epic, etc).</param>
        /// <param name="platformId">Platform-specific game ID.</param>
        /// <param name="dimensions">Preferred dimensions (e.g., new[] { "32", "64", "128" }). Use null for all sizes.</param>
        /// <param name="styles">Styles to filter by. Use null for all styles.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of square icons only.</returns>
        public async Task<List<SteamGridDbGrid>> GetSquareIconsByPlatformIdAsync(string platform, string platformId, string[] dimensions = null, string[] styles = null, CancellationToken cancellationToken = default)
        {
            return await GetIconsByPlatformIdAsync(platform, platformId, new[] { "128", "256", "512", "1024" }, styles, cancellationToken);
        }

        /// <summary>
        /// Gets icons for a game by SteamGridDB game ID.
        /// </summary>
        /// <param name="gameId">SteamGridDB game ID.</param>
        /// <param name="dimensions">Preferred dimensions (e.g., new[] { "32", "64", "128" }). Use null for all sizes.</param>
        /// <param name="styles">Styles to filter by (e.g., new[] { "official", "custom" }). Use null for all styles.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of available icons.</returns>
        public async Task<List<SteamGridDbGrid>> GetIconsByGameIdAsync(int gameId, string[] dimensions = null, string[] styles = null, CancellationToken cancellationToken = default)
        {
            if (gameId <= 0)
            {
                throw new ArgumentException("Game ID must be greater than 0", nameof(gameId));
            }

            var urlBuilder = new StringBuilder($"{baseUrl}/icons/game/{gameId}");

            // The Xbox app cannot show animated artwork
            var queryParams = new List<string> { "types=static" };

            if (dimensions != null && dimensions.Length > 0)
            {
                queryParams.Add($"dimensions={string.Join(",", dimensions.Select(d => Uri.EscapeDataString(d)))}");
            }

            if (styles != null && styles.Length > 0)
            {
                queryParams.Add($"styles={string.Join(",", styles.Select(s => Uri.EscapeDataString(s)))}");
            }

            if (queryParams.Count > 0)
            {
                urlBuilder.Append("?");
                urlBuilder.Append(string.Join("&", queryParams));
            }

            var response = await GetAsync<SteamGridDbResponse<List<SteamGridDbGrid>>>(urlBuilder.ToString(), cancellationToken);

            if (response != null && response.Success && response.Data != null)
            {
                return response.Data;
            }

            return new List<SteamGridDbGrid>();
        }

        /// <summary>
        /// Gets square icons for a game by SteamGridDB game ID - convenience method.
        /// Icons are typically square, but this ensures only 1:1 ratio icons are returned.
        /// </summary>
        /// <param name="gameId">SteamGridDB game ID.</param>
        /// <param name="styles">Styles to filter by. Use null for all styles.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of square icons only.</returns>
        public async Task<List<SteamGridDbGrid>> GetSquareIconsByGameIdAsync(int gameId, string[] styles = null, CancellationToken cancellationToken = default)
        {
            return await GetIconsByGameIdAsync(gameId, new[] { "128", "256", "512", "1024" }, styles, cancellationToken);
        }

        /// <summary>
        /// Why SteamGridDB did not answer the last request, in words for the user, or null when it did. A game it does not
        /// know is an answer. Without this, a refused key looks the same as a game without covers.
        /// </summary>
        public static string Problem { get; private set; }

        private static readonly SemaphoreSlim logGate = new SemaphoreSlim(1);
        private static string loggedProblem;

        /// <param name="detail">For the log: the status or the kind of error. Never the key.</param>
        private static async void Report(string problem, string detail)
        {
            Problem = problem;

            if (loggedProblem == detail)
            {
                return;
            }

            loggedProblem = detail;
            await logGate.WaitAsync();

            try
            {
                var file = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFileAsync("steamgriddb-log.txt", Windows.Storage.CreationCollisionOption.OpenIfExists);

                // Only changes are written, so this stays small
                if ((await file.GetBasicPropertiesAsync()).Size > 20000)
                {
                    await Windows.Storage.FileIO.WriteTextAsync(file, string.Empty);
                }

                await Windows.Storage.FileIO.AppendTextAsync(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {detail}\r\n");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not write the SteamGridDB log: {ex.Message}");
            }
            finally
            {
                logGate.Release();
            }
        }

        private static void ReportStatus(int status)
        {
            string problem = status == 401 || status == 403 ? "SteamGridDB does not accept your key - paste a new one in Settings"
                : status == 429 ? "SteamGridDB is getting too many requests - try again in a few minutes"
                : status >= 500 ? "SteamGridDB has a problem right now - try again later"
                : null;

            Report(problem, problem == null ? "ok" : $"refused: {status}");
        }

        /// <summary>
        /// Generic GET request helper.
        /// </summary>
        private async Task<T> GetAsync<T>(string url, CancellationToken cancellationToken) where T : class
        {
            try
            {
                var uri = new Uri(url);

                // Create a linked cancellation token source for timeout
                using (var timeoutCts = new System.Threading.CancellationTokenSource(timeout))
                using (var linkedCts = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token))
                {
                    var response = await httpClient.GetAsync(uri).AsTask(linkedCts.Token);

                    // Loading a large library fires many requests in a short time - back off when rate limited
                    for (int attempt = 1; attempt <= maxRateLimitRetries && (int)response.StatusCode == 429; attempt++)
                    {
                        response.Dispose();
                        await Task.Delay(TimeSpan.FromSeconds(attempt * 2), linkedCts.Token);
                        response = await httpClient.GetAsync(uri).AsTask(linkedCts.Token);
                    }

                    ReportStatus((int)response.StatusCode);

                    if (response.IsSuccessStatusCode)
                    {
                        var content = await response.Content.ReadAsStringAsync().AsTask(linkedCts.Token);
                        return DeserializeJson<T>(content);
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"SteamGridDB API error: {response.StatusCode}");
                    }
                }
            }
            catch (TaskCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    System.Diagnostics.Debug.WriteLine("SteamGridDB API request cancelled by user");
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"SteamGridDB API request timed out after {timeout.TotalSeconds} seconds");
                    Report("SteamGridDB does not answer - try again later", "no answer in time");
                }
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SteamGridDB API exception: {ex.Message}");
                Report("SteamGridDB cannot be reached - check your connection", $"failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
            }

            return null;
        }

        /// <summary>
        /// Deserialises JSON to object using DataContractJsonSerializer.
        /// </summary>
        private T DeserializeJson<T>(string json) where T : class
        {
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(T));
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    return serializer.ReadObject(stream) as T;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"JSON deserialization error: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Releases the resources used by the current instance of the class.
        /// </summary>
        public void Dispose()
        {
            if (!disposed)
            {
                httpClient?.Dispose();
                disposed = true;
            }
        }
    }
}
