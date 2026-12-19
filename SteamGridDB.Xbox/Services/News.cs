namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.6.16";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE7FC", "Steam and Ubisoft games are back", "Launcher updates hid them from the Xbox app. The widget brings them back by itself."),
            ("\uE8FD", "A much simpler Library", "One list. Press a game to change it, or the pencil for its cover."),
            ("\uE71D", "Add apps", "Press + to put Discord, Spotify or your browser in the Xbox app."),
            ("\uE90F", "One Fix button", "It only shows when something is wrong: missing games, doubles or covers."),
            ("\uE7B3", "EA games stay", "If they come and go in the Xbox app, Fix keeps them there.")
        };
    }
}
