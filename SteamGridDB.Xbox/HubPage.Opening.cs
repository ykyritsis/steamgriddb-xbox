using System;
using System.Linq;
using System.Threading.Tasks;

using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Gaming.Input;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

using SteamGridDB.Xbox.Services;

namespace SteamGridDB.Xbox
{
    // What the widget shows when it opens: the tab that fits the moment, the setup guide the first time, a word about what
    // is new after an update, and which controller buttons do something.
    public sealed partial class HubPage
    {
        private const string setupSetting = "setup";
        private const string newsSetting = "seen-news";
        private const string bumperSetting = "bumpers-work";

        /// <summary>The frame of the window the calling page is in. Each opened widget has a window and thread of its own.</summary>
        internal static HubPage Current => (Window.Current?.Content as Frame)?.Content as HubPage;

        // ------------------------------------------------------------------ the tab that fits

        // Program of the game that was running when the tab was last chosen for the player; empty when there was none
        private string shownGame = string.Empty;
        private bool tabPicked;

        /// <summary>The running game as OptiHelper's helper sees it, or empty. Only programs that are surely games count.</summary>
        private static string RunningGame(JsonObject state)
        {
            JsonObject game = CompanionLink.IsAlive(state) ? CompanionLink.Obj(state, "game") : null;

            return CompanionLink.Bool(game, "running") && CompanionLink.Bool(game, "known") ? CompanionLink.Str(game, "exe") ?? string.Empty : string.Empty;
        }

        /// <summary>
        /// Opens Streaming during a stream, OptiHelper when a game is running and the first tab otherwise. OptiHelper's helper is what notices games, so
        /// people who never opened that tab always get the first one.
        /// </summary>
        private async Task OpenFirstTabAsync()
        {
            JsonObject state = CompanionLink.WasUsed ? CompanionLink.ReadState() : null;

            shownGame = RunningGame(state);
            Open(StreamLink.IsStreaming && streamTab.IsVisible ? streamTab : shownGame.Length > 0 && optiTab.IsVisible ? optiTab : VisibleTabs[0]);

            if (!CompanionLink.WasUsed || CompanionLink.IsAlive(state))
            {
                return;
            }

            // Borderless and Lossless Scaling are applied by the helper as games start, so it runs whenever the widget does
            await WakeAsync();
            OpenForNewGame();
        }

        /// <summary>Has OptiHelper's helper look at what is running now. It sleeps while nobody watches.</summary>
        private static async Task WakeAsync()
        {
            for (int i = 0; i < 40; i++)
            {
                JsonObject state = CompanionLink.ReadState();
                await CompanionLink.EnsureRunningAsync(state);

                if (CompanionLink.IsAlive(state))
                {
                    return;
                }

                await Task.Delay(100);
            }
        }

        /// <summary>Whether the widget is on screen. Nothing is refreshed while it is not.</summary>
        internal bool IsShown { get; private set; } = true;

        private async void SetShown(bool shown)
        {
            IsShown = shown;

            // Nothing on any tab is worth a running helper while nobody looks
            if (!shown || !updating)
            {
                (current?.Frame.Content as IHubPage)?.SetActive(shown);
            }

            if (!shown)
            {
                tabPicked = false;

                return;
            }

            OpenForStream();

            if (CompanionLink.WasUsed)
            {
                await WakeAsync();

                if (IsShown)
                {
                    OpenForNewGame();
                }
            }
        }

        /// <summary>
        /// Moves to OptiHelper when another game is running than the last time. Never while the player is in the middle
        /// of something, and not again for the same game, so a tab they picked stays.
        /// </summary>
        private void OpenForNewGame()
        {
            string game = RunningGame(CompanionLink.ReadState());

            if (game == shownGame)
            {
                return;
            }

            bool opening = shownGame.Length == 0 && game.Length > 0 && tabPicked;
            shownGame = game;

            if (game.Length == 0 || opening || !optiTab.IsVisible || SetupLayer.Visibility == Visibility.Visible ||
                (LibraryFrame.Content as PrimaryWidget)?.IsInTheMiddle == true || VisualTreeHelper.GetOpenPopups(Window.Current).Count > 0)
            {
                return;
            }

            Open(optiTab);
            (OptiFrame.Content as OptiPage)?.ShowRunningGame();
        }

        private bool streamShown;

        /// <summary>Opens on the stream's controls the first time the widget is opened during a stream.</summary>
        private void OpenForStream()
        {
            bool streaming = StreamLink.IsStreaming;

            if (streaming && !streamShown && streamTab.IsVisible && SetupLayer.Visibility != Visibility.Visible && (LibraryFrame.Content as PrimaryWidget)?.IsInTheMiddle != true &&
                VisualTreeHelper.GetOpenPopups(Window.Current).Count == 0)
            {
                Open(streamTab);
            }

            streamShown = streaming;
        }

        private async void Widget_VisibleChanged(Microsoft.Gaming.XboxGameBar.XboxGameBarWidget sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => SetShown(sender.Visible));
        }

        // ------------------------------------------------------------------ setup guide

        private static bool SetupNeeded(bool firstRun)
        {
            var settings = ApplicationData.Current.LocalSettings.Values;

            if (settings[setupSetting] == null)
            {
                settings[setupSetting] = firstRun ? "open" : "done";
            }

            return settings[setupSetting] as string == "open";
        }

        internal void ShowSetup()
        {
            // Hidden, not only covered: a controller would otherwise find its way to what is behind
            Main.Visibility = Visibility.Collapsed;
            SetupLayer.Visibility = Visibility.Visible;
            Setup.Start(this);
        }

        /// <summary>Closes the guide. With fix, the Library tab goes on to find covers, which it asks about first.</summary>
        internal async void CloseSetup(bool fix, bool keyChanged)
        {
            ApplicationData.Current.LocalSettings.Values[setupSetting] = "done";
            SetupLayer.Visibility = Visibility.Collapsed;
            Main.Visibility = Visibility.Visible;

            bool loaded = LibraryFrame.Content != null;

            if (fix || current == null)
            {
                Open(fix ? tabs.First(t => t.Key == "library") : VisibleTabs[0]);
            }

            if (LibraryFrame.Content is PrimaryWidget library && (fix || (loaded && keyChanged)))
            {
                await library.FinishSetupAsync(loaded && keyChanged, fix);
            }
        }

        // ------------------------------------------------------------------ what's new

        private void ShowNewsBar(bool firstRun)
        {
            var settings = ApplicationData.Current.LocalSettings.Values;

            if (firstRun)
            {
                settings[newsSetting] = News.Version;
            }
            else if (settings[newsSetting] as string != News.Version)
            {
                NewsText.Text = "Updated to " + News.Version;
                NewsBar.Visibility = Visibility.Visible;
            }
        }

        private void HideNewsBar()
        {
            ApplicationData.Current.LocalSettings.Values[newsSetting] = News.Version;
            NewsBar.Visibility = Visibility.Collapsed;
        }

        private void NewsClose_Click(object sender, RoutedEventArgs e) => HideNewsBar();

        private void News_Click(object sender, RoutedEventArgs e) => ShowNews();

        internal async void ShowNews()
        {
            HideNewsBar();

            StackPanel list = new StackPanel { Spacing = 14 };

            foreach (var (glyph, title, text) in News.Items)
            {
                Grid row = new Grid { ColumnSpacing = 14 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = glyph, FontSize = 18, Foreground = Palette.Get("Accent"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) });

                StackPanel words = new StackPanel();
                words.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                words.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(words, 1);
                row.Children.Add(words);
                list.Children.Add(row);
            }

            await ShowDialogAsync("New in " + News.Version, new ScrollViewer { Content = list }, null, "Close");
        }

        // ------------------------------------------------------------------ help

        internal async void ReportProblem()
        {
            TextBlock text = new TextBlock
            {
                Text = "This puts the widget's logs in one file and takes you to the report page on GitHub, where you describe the problem and attach the file.\n\n" +
                    "In it: the version, your device, Windows and graphics card, your settings, and the names and folders of games.\n\n" +
                    "Left out: your SteamGridDB key and your Windows user name. Nothing is sent until you post it, and reports are public.",
                TextWrapping = TextWrapping.Wrap
            };

            if (await ShowDialogAsync("Report a problem", text, "Make the file", "Cancel") != ContentDialogResult.Primary)
            {
                return;
            }

            try
            {
                StorageFile file = await ProblemReport.CreateAsync();
                string where = System.IO.Path.GetDirectoryName(file.Path);

                ContentDialogResult next = await ShowDialogAsync("The file is ready",
                    new TextBlock { Text = $"{file.Name}\n\nIt is in {where}. Attach it to your report: you need a free GitHub account to post one.", TextWrapping = TextWrapping.Wrap },
                    "Report page", "Close", "Show the file");

                if (next == ContentDialogResult.Primary)
                {
                    await OpenLinkAsync(ProblemReport.PageLink());
                }
                else if (next == ContentDialogResult.Secondary)
                {
                    await Windows.System.Launcher.LaunchFolderPathAsync(where);
                }
            }
            catch (Exception ex)
            {
                await ShowDialogAsync("The file could not be made", new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap }, null, "Close");
            }
        }

        /// <summary>Opens a page or a Windows setting. Game Bar wants widgets to ask it for that.</summary>
        internal async Task OpenLinkAsync(Uri link)
        {
            try
            {
                if (widget != null)
                {
                    await widget.LaunchUriAsync(link);
                }
                else
                {
                    await Windows.System.Launcher.LaunchUriAsync(link);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());
            }
        }

        internal async Task<ContentDialogResult> ShowDialogAsync(string title, object content, string primary, string close, string secondary = "")
        {
            ContentDialog dialog = new ContentDialog
            {
                Title = title,
                Content = content,
                PrimaryButtonText = primary ?? string.Empty,
                SecondaryButtonText = secondary,
                CloseButtonText = close,
                RequestedTheme = ElementTheme.Dark,
                Style = Palette.Style("DarkContentDialogStyle"),
                PrimaryButtonStyle = Palette.Style("GreenButton"),
                SecondaryButtonStyle = Palette.Style("ContentDialogButtonStyle"),
                CloseButtonStyle = Palette.Style("ContentDialogButtonStyle"),
                XamlRoot = XamlRoot
            };

            try
            {
                return await dialog.ShowAsync();
            }
            catch (InvalidOperationException)
            {
                return ContentDialogResult.None;   // another dialog is open
            }
        }

        // ------------------------------------------------------------------ button hints

        private bool controllerUsed;

        private void WatchControllers()
        {
            CoreDispatcher dispatcher = Dispatcher;
            EventHandler<Gamepad> changed = async (s, e) =>
            {
                try
                {
                    await dispatcher.RunAsync(CoreDispatcherPriority.Low, ShowHints);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(ex.ToString());   // the widget's window closed at that moment
                }
            };

            Gamepad.GamepadAdded += changed;
            Gamepad.GamepadRemoved += changed;

            // The events outlive a closed widget
            Unloaded += (s, e) =>
            {
                Gamepad.GamepadAdded -= changed;
                Gamepad.GamepadRemoved -= changed;
            };
            ShowHints();
        }

        /// <summary>
        /// Shows what the buttons do on the open tab, for people with a controller. LB and RB are only listed once they
        /// have worked here: Game Bar keeps them for itself on some versions.
        /// </summary>
        internal void ShowHints()
        {
            bool wanted = controllerUsed || Gamepad.Gamepads.Count > 0 || Package.Current.Id.Name == "LibraryManager.Test";
            var hints = (current?.Frame.Content as IHubPage)?.Hints;

            HintBar.Visibility = wanted && hints != null ? Visibility.Visible : Visibility.Collapsed;

            if (HintBar.Visibility == Visibility.Collapsed)
            {
                return;
            }

            HintRow.Children.Clear();

            if (ApplicationData.Current.LocalSettings.Values[bumperSetting] != null)
            {
                hints = hints.Concat(new[] { ("LB RB", "Tabs") }).ToArray();
            }

            foreach (var (button, text) in hints)
            {
                StackPanel hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };

                hint.Children.Add(new Border
                {
                    MinWidth = 20,
                    Height = 20,
                    Padding = new Thickness(button.Length > 1 ? 7 : 0, 0, button.Length > 1 ? 7 : 0, 0),
                    CornerRadius = new CornerRadius(10),
                    Background = Palette.Get("Neutral"),
                    Child = new TextBlock { Text = button, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                });
                hint.Children.Add(new TextBlock { Text = text, Style = Palette.Style("Small"), VerticalAlignment = VerticalAlignment.Center });
                HintRow.Children.Add(hint);
            }
        }

        private void NoteControllerUse(Windows.System.VirtualKey key)
        {
            bool bumper = key == Windows.System.VirtualKey.GamepadLeftShoulder || key == Windows.System.VirtualKey.GamepadRightShoulder;

            if (bumper && ApplicationData.Current.LocalSettings.Values[bumperSetting] == null)
            {
                ApplicationData.Current.LocalSettings.Values[bumperSetting] = true;
                ShowHints();
            }

            if (!controllerUsed && key >= Windows.System.VirtualKey.GamepadA && key <= Windows.System.VirtualKey.GamepadRightThumbstickLeft)
            {
                controllerUsed = true;
                ShowHints();
            }
        }
    }
}
