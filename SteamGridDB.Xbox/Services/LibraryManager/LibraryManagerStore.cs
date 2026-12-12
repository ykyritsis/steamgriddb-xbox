using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Windows.Data.Json;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// What the user decided for one game, plus the title found for it, so nothing is asked or looked up twice.
    /// </summary>
    public class GameChoice
    {
        /// <summary>Title the user confirmed or typed.</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>Program the user picked.</summary>
        public string ExePath { get; set; } = string.Empty;

        /// <summary>Title found automatically with certainty.</summary>
        public string FoundTitle { get; set; } = string.Empty;

        /// <summary>Whether the user ticked or unticked the game; null when they did neither.</summary>
        public bool? Ticked { get; set; }
    }

    /// <summary>
    /// Settings and remembered choices of the Xbox Library Manager widget.
    /// </summary>
    public class LibraryManagerStore
    {
        private const string fileName = "library-manager.json";

        public List<string> Folders { get; } = new List<string>();
        public Dictionary<string, GameChoice> Games { get; } = new Dictionary<string, GameChoice>();
        public bool RetrieveArtwork { get; set; } = true;
        public bool DetectNewGames { get; set; } = true;
        public bool IncludeRecompLauncher { get; set; } = true;

        public static async Task<LibraryManagerStore> LoadAsync()
        {
            var store = new LibraryManagerStore();
            JsonObject root;

            await LocalJson.Gate.WaitAsync();

            try
            {
                root = await LocalJson.ReadObjectAsync(fileName);
            }
            finally
            {
                LocalJson.Gate.Release();
            }

            store.RetrieveArtwork = Flag(root, "retrieveArtwork") ?? true;
            store.DetectNewGames = Flag(root, "detectNewGames") ?? true;
            store.IncludeRecompLauncher = Flag(root, "includeRecompLauncher") ?? true;

            if (root.TryGetValue("folders", out IJsonValue folders) && folders.ValueType == JsonValueType.Array)
            {
                store.Folders.AddRange(folders.GetArray().Where(f => f.ValueType == JsonValueType.String).Select(f => f.GetString()));
            }

            if (root.TryGetValue("games", out IJsonValue games) && games.ValueType == JsonValueType.Object)
            {
                foreach (KeyValuePair<string, IJsonValue> entry in games.GetObject().Where(g => g.Value.ValueType == JsonValueType.Object))
                {
                    JsonObject game = entry.Value.GetObject();

                    store.Games[entry.Key] = new GameChoice
                    {
                        Title = GameFolderScanner.Text(game, "title"),
                        ExePath = GameFolderScanner.Text(game, "exe"),
                        FoundTitle = GameFolderScanner.Text(game, "found"),
                        Ticked = Flag(game, "ticked")
                    };
                }
            }

            return store;
        }

        public GameChoice GetChoice(string key)
        {
            if (!Games.TryGetValue(key, out GameChoice choice))
            {
                choice = new GameChoice();
                Games[key] = choice;
            }

            return choice;
        }

        public async Task SaveAsync()
        {
            var folders = new JsonArray();

            foreach (string folder in Folders)
            {
                folders.Add(JsonValue.CreateStringValue(folder));
            }

            var games = new JsonObject();

            foreach (KeyValuePair<string, GameChoice> entry in Games)
            {
                var game = new JsonObject
                {
                    ["title"] = JsonValue.CreateStringValue(entry.Value.Title),
                    ["exe"] = JsonValue.CreateStringValue(entry.Value.ExePath),
                    ["found"] = JsonValue.CreateStringValue(entry.Value.FoundTitle)
                };

                if (entry.Value.Ticked.HasValue)
                {
                    game["ticked"] = JsonValue.CreateBooleanValue(entry.Value.Ticked.Value);
                }

                games[entry.Key] = game;
            }

            string json = new JsonObject
            {
                ["folders"] = folders,
                ["retrieveArtwork"] = JsonValue.CreateBooleanValue(RetrieveArtwork),
                ["detectNewGames"] = JsonValue.CreateBooleanValue(DetectNewGames),
                ["includeRecompLauncher"] = JsonValue.CreateBooleanValue(IncludeRecompLauncher),
                ["games"] = games
            }.Stringify();

            await LocalJson.Gate.WaitAsync();

            try
            {
                await LocalJson.WriteAsync(fileName, json);
            }
            finally
            {
                LocalJson.Gate.Release();
            }
        }

        private static bool? Flag(JsonObject obj, string key) => obj.TryGetValue(key, out IJsonValue value) && value.ValueType == JsonValueType.Boolean ? value.GetBoolean() : (bool?)null;
    }
}
