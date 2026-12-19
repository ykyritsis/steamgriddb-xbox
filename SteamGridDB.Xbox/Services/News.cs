namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.6.19";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE7FC", "Steam and Ubisoft games are back", "Launcher updates hid them from the Xbox app. The widget brings them back by itself."),
            ("\uE8FD", "A much simpler Library", "Games and apps apart, and an Edit button next to each one."),
            ("\uE8C8", "No more doubles", "A game that is there twice says so. One press on Fix and it shows once."),
            ("\uE90F", "One Fix button", "It only shows when something is wrong: missing games, doubles or covers."),
            ("\uE7B3", "EA games stay", "If they come and go in the Xbox app, Fix keeps them there.")
        };
    }
}
