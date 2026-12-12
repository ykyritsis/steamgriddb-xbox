using Windows.UI;
using Windows.UI.Xaml.Media;

using SteamGridDB.Xbox.Services.LibraryManager;

namespace SteamGridDB.Xbox.Models
{
    /// <summary>
    /// One game of the Xbox app's custom library on the Add games tab.
    /// </summary>
    public class AddedGameRow
    {
        private static readonly Color quietColour = Color.FromArgb(0xFF, 0x9A, 0x9C, 0xA1);
        private static readonly Color problemColour = Color.FromArgb(0xFF, 0xE0, 0xB0, 0x60);

        public AddedGame Game { get; set; }

        /// <summary>The same game on the Games tab, which carries its cover; null while that list is loading.</summary>
        public GameEntry Cover { get; set; }

        public string Title => Game.Entry.Title;

        public string Detail
        {
            get
            {
                if (Game.Problem == null)
                {
                    return LaunchTarget.Describe(Game.Entry);
                }

                return Game.CanRepair ? $"{Game.Problem} - found {Game.Replacement.Executables[0].RelativePath}" : $"{Game.Problem} - edit to choose a file";
            }
        }

        public SolidColorBrush DetailBrush => new SolidColorBrush(Game.Problem == null ? quietColour : problemColour);

        public string EditLabel => $"Edit {Title}";

        public string RemoveLabel => $"Remove {Title} from the Xbox app";
    }
}
