namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.3";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("", "Covers come back by themselves", "When the Xbox app resets covers you chose, the widget puts them back. Games without a cover get one too. You can switch this off in the Library settings."),
            ("", "Undo after a crash", "If a game closes soon after you changed an OptiHelper setting, one button puts the old settings back."),
            ("", "Repair after a game update", "Updates can remove OptiScaler's files. OptiHelper now notices and puts them back with your settings."),
            ("", "Opens where you need it", "In a game the widget opens on OptiHelper, showing that game. Otherwise it opens on Library."),
            ("", "Filters", "Show only games without a cover, covers you chose, or games you added."),
            ("", "Help", "The ? at the top has the setup guide and a way to report a problem.")
        };
    }
}
