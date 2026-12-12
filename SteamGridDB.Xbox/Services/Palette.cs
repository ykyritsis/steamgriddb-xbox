using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>Theme.xaml's colours and styles, for the parts of the pages that are built in code.</summary>
    public static class Palette
    {
        public static SolidColorBrush Get(string name)
        {
            switch (name)
            {
                case "White": return new SolidColorBrush(Colors.White);   // not kept: each opened widget window has its own UI thread
                case "Clear": return new SolidColorBrush(Colors.Transparent);
                default: return (SolidColorBrush)Application.Current.Resources[name];
            }
        }

        public static Style Style(string name) => (Style)Application.Current.Resources[name];
    }
}
