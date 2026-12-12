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
    }

    /// <summary>
    /// The widget's frame: Library, OptiHelper and Task Manager. A page is created when its tab is first opened and then
    /// kept, so switching is instant and nothing runs for a tab that is never used.
    /// </summary>
    public sealed partial class HubPage : Page
    {
        private const string tabSetting = "hub-tab";

        private sealed class HubTab
        {
            public string Key;
            public Button Button;
            public FontIcon Glyph;
            public Frame Frame;
            public Type Page;
        }

        private readonly HubTab[] tabs;
        private HubTab current;
        private XboxGameBarWidget widget;

        public HubPage()
        {
            InitializeComponent();
            tabs = new[]
            {
                new HubTab { Key = "library", Button = LibraryTab, Glyph = LibraryGlyph, Frame = LibraryFrame, Page = typeof(PrimaryWidget) },
                new HubTab { Key = "opti", Button = OptiTab, Glyph = OptiGlyph, Frame = OptiFrame, Page = typeof(OptiPage) },
                new HubTab { Key = "tasks", Button = TasksTab, Glyph = TasksGlyph, Frame = TasksFrame, Page = typeof(TasksPage) }
            };
            KeyDown += HubPage_KeyDown;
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
            }

            ShowRenameNote();

            string last = ApplicationData.Current.LocalSettings.Values[tabSetting] as string;
            Open(tabs.FirstOrDefault(t => t.Key == last) ?? tabs[0]);
            StartUpdateChecks();

            // Borderless and Lossless Scaling are applied by OptiHelper's helper as games start, so bring it up with the
            // widget for people who use OptiHelper. Others never have it running.
            if (CompanionLink.WasUsed)
            {
                await CompanionLink.EnsureRunningAsync(CompanionLink.ReadState());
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
            ApplicationData.Current.LocalSettings.Values[tabSetting] = tab.Key;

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

            (tab.Frame.Content as IHubPage)?.SetActive(true);
        }

        private void Tab_Click(object sender, RoutedEventArgs e) => Open(tabs.First(t => t.Button == sender));

        // Controller: LB and RB move between the tabs (when Game Bar passes them on)
        private void HubPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            int step = e.Key == VirtualKey.GamepadLeftShoulder ? -1 : e.Key == VirtualKey.GamepadRightShoulder ? 1 : 0;

            if (step == 0 || e.Handled || VisualTreeHelper.GetOpenPopups(Window.Current).Count > 0)
            {
                return;
            }

            e.Handled = true;
            HubTab next = tabs[(Array.IndexOf(tabs, current) + step + tabs.Length) % tabs.Length];
            Open(next);
            next.Button.Focus(FocusState.Keyboard);
        }
    }
}
