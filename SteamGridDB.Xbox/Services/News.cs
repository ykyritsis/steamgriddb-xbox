namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.6.10";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE7FC", "Steam games are back", "When a Steam update hides your games from the Xbox app, the widget brings them back by itself."),
            ("\uE90F", "One Fix for everything", "Fix my library finds what is wrong and repairs what you tick."),
            ("\uE8C8", "Show each game once", "Copies you added before are found, and Fix removes them and keeps your covers."),
            ("\uE7B3", "What the Xbox app shows", "A game that is missing from the Xbox app says so in your list.")
        };
    }
}
