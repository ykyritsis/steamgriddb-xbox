namespace SteamGridDB.Xbox.Services
{
    /// <summary>What the "What's new" window lists: the things a player would want to know, newest release only.</summary>
    public static class News
    {
        public const string Version = "2.5";

        // Icon, title, one sentence
        public static readonly (string, string, string)[] Items =
        {
            ("\uE7FC", "Controllers", "See every connected controller with its battery, vibrate one to find it, and choose who is player 1."),
            ("\uE713", "Your tabs, your order", "Behind the gear at the top: hide the tabs you do not use and put the rest in your own order."),
            ("\uE753", "Automatic bitrate", "Streaming picks the bitrate that fits your resolution and frame rate."),
            ("\uE945", "Lighter", "Uses much less memory, and next to nothing while it is closed.")
        };
    }
}
