namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.5.2";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE71A", "End stream ends it", "The game closes and your PC gets its own screen back."),
            ("\uE769", "Disconnect and Reconnect", "Leave everything open on the PC, change your settings, and go back where you were."),
            ("\uE9D9", "Stats", "Turning them on or off during a stream works again."),
            ("\uE72C", "New Xbox app", "Works with the rebuilt Xbox app from the preview.")
        };
    }
}
