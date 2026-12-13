namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.4";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE753", "Streaming", "Play your gaming PC's games here with Moonlight, and add them to the Xbox app. The PC only needs Sunshine, Vibeshine or Apollo."),
            ("\uE71A", "End or quit from here", "While you stream, end the stream or close the game on the PC from the widget."),
            ("\uE790", "One look", "Every tab now opens with a card that shows how things are, and uses the same rows, buttons and colours."),
            ("\uE7FC", "Easier with a controller", "The d-pad now reaches everything on every tab.")
        };
    }
}
