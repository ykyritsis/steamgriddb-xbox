using System;
using System.Linq;

using Microsoft.Gaming.XboxGameBar;

using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

using SteamGridDB.Xbox.Services;

namespace SteamGridDB.Xbox
{
    /// <summary>A page inside one of the widget's tabs that does something only while it is on screen.</summary>
    public interface IHubPage
    {
        void SetActive(bool active);

        /// <summary>What the controller buttons do on this page right now.</summary>
        (string Button, string Text)[] Hints { get; }
    }

    /// <summary>
    /// The widget's frame: Library, Streaming, Controllers, OptiHelper, Task Manager and Settings. A page is created when its tab is first opened and then
    /// kept, so switching is instant and nothing runs for a tab that is never used.
    /// </summary>
    public sealed partial class HubPage : Page
    {
        private sealed class HubTab
        {
            public string Key, Name;
            public bool IsVisible = true;
            public Button Button;
            public TextBlock Label;
            public FontIcon Glyph;
            public Frame Frame;
            public Type Page;
        }

        private HubTab[] tabs;
        private readonly HubTab streamTab, optiTab, settingsTab;
        private HubTab current;
        private readonly bool firstRun;
        private XboxGameBarWidget widget;

        public HubPage()
        {
            InitializeComponent();
            tabs = new[]
            {
                new HubTab { Key = "library", Name = "Library", Label = LibraryLabel, Button = LibraryTab, Glyph = LibraryGlyph, Frame = LibraryFrame, Page = typeof(PrimaryWidget) },
                (streamTab = new HubTab { Key = "stream", Name = "Streaming", Label = StreamLabel, Button = StreamTab, Glyph = StreamGlyph, Frame = StreamFrame, Page = typeof(StreamPage) }),
                new HubTab { Key = "pads", Name = "Controllers", Label = PadsLabel, Button = PadsTab, Glyph = PadsGlyph, Frame = PadsFrame, Page = typeof(PadsPage) },
                (optiTab = new HubTab { Key = "opti", Name = "OptiHelper", Label = OptiLabel, Button = OptiTab, Glyph = OptiGlyph, Frame = OptiFrame, Page = typeof(OptiPage) }),
                new HubTab { Key = "tasks", Name = "Task Manager", Label = TasksLabel, Button = TasksTab, Glyph = TasksGlyph, Frame = TasksFrame, Page = typeof(TasksPage) },
                (settingsTab = new HubTab { Key = "settings", Name = "Settings", Button = SettingsTab, Glyph = SettingsGlyph, Frame = SettingsFrame, Page = typeof(SettingsPage) })
            };

            // Asked before anything below saves a setting
            firstRun = ApplicationData.Current.LocalSettings.Values.Count == 0;
            Contrast.Apply();
            LoadTabs();
            KeyDown += HubPage_KeyDown;
            PreviewKeyDown += (s, e) => NoteControllerUse(e.Key);
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            widget = e.Parameter as XboxGameBarWidget;

            if (widget != null)
            {
                // Game Bar's own transparency slider
                Backdrop.Opacity = widget.RequestedOpacity;
                widget.RequestedOpacityChanged += async (s, a) =>
                    await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => Backdrop.Opacity = widget.RequestedOpacity);
                widget.VisibleChanged += Widget_VisibleChanged;
            }
            else
            {
                // Opened from Start, as a window
                Window.Current.VisibilityChanged += (s, a) => SetShown(a.Visible);
            }

            ShowRenameNote();

            ShowNewsBar(firstRun);
            StartUpdateChecks();
            WatchControllers();

            if (SetupNeeded(firstRun))
            {
                ShowSetup();
            }
            else
            {
                await OpenFirstTabAsync();
            }
        }

        private void Open(HubTab tab)
        {
            if (tab == current)
            {
                return;
            }

            (current?.Frame.Content as IHubPage)?.SetActive(false);
            current = tab;

            foreach (HubTab t in tabs)
            {
                bool selected = t == tab;
                t.Frame.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
                t.Button.Background = Palette.Get(selected ? "Neutral" : "Clear");
                t.Button.Foreground = Palette.Get(selected ? "White" : "Muted");
                t.Glyph.Foreground = Palette.Get(selected ? "Accent" : "Muted");
            }

            if (tab.Frame.Content == null)
            {
                tab.Frame.Navigate(tab.Page, widget);
            }

            if (IsShown)
            {
                (tab.Frame.Content as IHubPage)?.SetActive(true);
            }

            ShowHints();
        }

        private void Tab_Click(object sender, RoutedEventArgs e)
        {
            tabPicked = true;
            Open(tabs.First(t => t.Button == sender));
        }

        // Controller: LB and RB move between the tabs (when Game Bar passes them on)
        private void HubPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            int step = e.Key == VirtualKey.GamepadLeftShoulder ? -1 : e.Key == VirtualKey.GamepadRightShoulder ? 1 : 0;

            if (step == 0 || e.Handled || SetupLayer.Visibility == Visibility.Visible || VisualTreeHelper.GetOpenPopups(Window.Current).Count > 0)
            {
                return;
            }

            e.Handled = true;
            HubTab[] shown = VisibleTabs;
            HubTab next = shown[(Array.IndexOf(shown, current) + step + shown.Length) % shown.Length];
            tabPicked = true;
            Open(next);
            next.Button.Focus(FocusState.Keyboard);
        }
    }
}
