namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.6.21";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE710", "Epic's new launcher", "Games of Epic's new launcher are found, for Games of other launchers in Settings."),
            ("\uE8F1", "Irori", "Its Epic, GOG, Amazon and itch.io games can be added too."),
            ("\uE7FC", "Battle.net games the Xbox app misses", "Such as World of Warcraft: Forever. Fix adds them, with the same switch.")
        };
    }
}
