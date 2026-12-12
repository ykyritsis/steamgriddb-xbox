using System;
using System.IO;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.UI.ViewManagement.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.SteamGridDB;

namespace SteamGridDB.Xbox
{
    /// <summary>
    /// The setup guide. Windows closes the widget when its file access is switched on, so nothing here depends on
    /// staying open: it comes back until it is closed, and works out again which steps are done.
    /// </summary>
    public sealed partial class SetupPanel : UserControl
    {
        private const string keyPage = "https://www.steamgriddb.com/profile/preferences/api";
        private const string accessSetting = "ms-settings:privacy-broadfilesystemaccess";

        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        private HubPage hub;
        private bool keyChanged;
        private bool checking;

        public SetupPanel()
        {
            InitializeComponent();
            timer.Tick += async (s, e) => await CheckAccessAsync();
            Unloaded += (s, e) => timer.Stop();
            KeyBox.GotFocus += KeyBox_GotFocus;
        }

        public async void Start(HubPage page)
        {
            hub = page;
            keyChanged = false;
            KeyBox.Text = string.Empty;
            ShowKey(null);
            timer.Start();
            await CheckAccessAsync();

            // Somewhere for a controller to start: the step that is next
            (AccessButton.Visibility == Visibility.Visible ? AccessButton : FixButton).Focus(FocusState.Programmatic);
        }

        // ------------------------------------------------------------------ step 1

        private async Task CheckAccessAsync()
        {
            if (checking)
            {
                return;
            }

            checking = true;

            try
            {
                await StorageFolder.GetFolderFromPathAsync(PrimaryWidget.ThirdPartyLibrariesPath);
                ShowAccess(true, "The widget can read your Xbox app library.", false);
            }
            catch (UnauthorizedAccessException)
            {
                ShowAccess(false, "Turn on file system access for Xbox Library Manager. Windows closes the widget when you do that: open it again and carry on here.", true);
            }
            catch (FileNotFoundException)
            {
                ShowAccess(false, "The Xbox app has no library on this PC yet. Open the Xbox app once and sign in, then come back.", false);
            }
            catch (Exception ex)
            {
                ShowAccess(false, "Your Xbox app library could not be opened: " + ex.Message, true);
            }
            finally
            {
                checking = false;
            }
        }

        private void ShowAccess(bool done, string text, bool setting)
        {
            Mark(AccessMark, AccessGlyph, done, "1");

            if (AccessText.Text != text)
            {
                AccessText.Text = text;
            }

            AccessButton.Visibility = setting ? Visibility.Visible : Visibility.Collapsed;
            FixButton.IsEnabled = done;
        }

        private async void Access_Click(object sender, RoutedEventArgs e) => await hub.OpenLinkAsync(new Uri(accessSetting));

        // ------------------------------------------------------------------ step 2

        private void ShowKey(string problem)
        {
            bool has = AppSettings.SteamGridDbApiKey != null;

            Mark(KeyMark, KeyGlyph, has, "2");
            KeyText.Text = problem ?? (has
                ? "Your key is saved. To use another one, paste it below."
                : "SteamGridDB has by far the most covers. Without a key, covers come from the Xbox, PlayStation and Nintendo stores and IGN.");
            KeyText.Foreground = Palette.Get(problem == null ? "Muted" : "Amber");
        }

        private void KeyBox_TextChanged(object sender, TextChangedEventArgs e) => KeyButton.IsEnabled = KeyBox.Text.Trim().Length > 0;

        private async void GetKey_Click(object sender, RoutedEventArgs e) => await hub.OpenLinkAsync(new Uri(keyPage));

        private async void SaveKey_Click(object sender, RoutedEventArgs e)
        {
            string key = KeyBox.Text.Trim();

            KeyButton.IsEnabled = false;
            KeyText.Foreground = Palette.Get("Muted");
            KeyText.Text = "Trying the key...";

            bool works = false;

            try
            {
                using (SteamGridDbClient client = new SteamGridDbClient(key, 15))
                {
                    works = await client.IsKeyAcceptedAsync();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());
            }

            if (works)
            {
                AppSettings.SteamGridDbApiKey = key;
                keyChanged = true;
                KeyBox.Text = string.Empty;
                ShowKey(null);
            }
            else
            {
                ShowKey("That did not work. Check that you copied the whole key and that you are online, then try again.");
                KeyButton.IsEnabled = true;
            }
        }

        private async void KeyBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (KeyBox.FocusState != FocusState.Keyboard)
            {
                return;
            }

            // The on-screen keyboard, for people with a controller. Game Bar hides itself without the short wait
            await Task.Delay(100);

            try
            {
                CoreInputView.GetForCurrentView().TryShow((CoreInputViewKind)7);
            }
            catch (Exception)
            {
                // Not available here: a real keyboard still works
            }
        }

        // ------------------------------------------------------------------ step 3 and closing

        private void Fix_Click(object sender, RoutedEventArgs e) => Close(true);

        private void Close_Click(object sender, RoutedEventArgs e) => Close(false);

        private void Close(bool fix)
        {
            timer.Stop();
            hub.CloseSetup(fix, keyChanged);
        }

        private static void Mark(Border mark, FontIcon glyph, bool done, string number)
        {
            mark.Background = Palette.Get(done ? "AccentFill" : "Neutral");
            glyph.FontFamily = new FontFamily(done ? "Segoe MDL2 Assets" : "Segoe UI");
            glyph.Glyph = done ? "" : number;
        }
    }
}
