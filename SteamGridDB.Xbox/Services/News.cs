namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.6.1";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE8C8", "Show each game once", "When a game is in the Xbox app twice, the Library tab removes the second one for you."),
            ("\uE768", "Streaming games at once", "They are there the moment the tab opens, and update quietly."),
            ("\uE71A", "End stream always ends it", "Also while it starts, when it hangs, or when the PC does not answer at first."),
            ("\uE7BA", "When a stream cannot start", "Your PC gets its screen back, and the widget says what to check.")
        };
    }
}
