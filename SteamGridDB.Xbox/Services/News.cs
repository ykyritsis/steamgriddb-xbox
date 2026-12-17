namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.5.3";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE71A", "End stream always ends it", "Also while it starts, when it hangs, or when the PC does not answer at first."),
            ("\uE7BA", "When a stream cannot start", "Your PC gets its screen back, and the widget says what to check."),
            ("\uE83F", "Less battery used", "No hidden Moonlight stays behind any more.")
        };
    }
}
