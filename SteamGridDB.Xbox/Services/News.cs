namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.6.20";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE7A7", "Undo everything", "In Settings: puts back original covers and everything else the widget changed."),
            ("\uE90F", "Fix says what it changes", "It asks once, before it does anything."),
            ("\uE74D", "Removed means removed", "A game you take out of the Xbox app no longer counts as missing."),
            ("\uE710", "Epic, GOG, Amazon, Heroic, Irori", "Experimental: turn it on in Settings, and Fix offers to add their games."),
            ("\uE793", "More contrast", "Clearer colours, in Settings. On by itself with a Windows contrast theme.")
        };
    }
}
