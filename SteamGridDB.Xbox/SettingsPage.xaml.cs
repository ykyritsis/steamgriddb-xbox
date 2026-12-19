using System.Collections.Generic;

using SteamGridDB.Xbox.Services;

using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace SteamGridDB.Xbox
{
    /// <summary>The Settings tab: which tabs there are and in what order, and the way to everything else.</summary>
    public sealed partial class SettingsPage : Page, IHubPage
    {
        private bool filling;

        public SettingsPage()
        {
            InitializeComponent();
            VersionText.Text = UpdateService.CurrentVersion.ToString(3);
            LaunchersSwitch.IsOn = AppSettings.UseExtraLaunchers;
            LaunchersSwitch.Toggled += (s, e) => HubPage.Current?.UseExtraLaunchers(LaunchersSwitch.IsOn);
            ContrastSwitch.IsOn = Contrast.IsWanted;
            ContrastSwitch.Toggled += (s, e) => Contrast.IsWanted = ContrastSwitch.IsOn;
        }

        public (string Button, string Text)[] Hints { get; } = { ("A", "Select") };

        public void SetActive(bool active)
        {
            if (active && TabRows.Children.Count == 0)
            {
                ShowTabs();
            }
        }

        private void ShowTabs()
        {
            HubPage hub = HubPage.Current;

            if (hub == null)
            {
                return;
            }

            IReadOnlyList<HubPage.TabChoice> tabs = hub.TabChoices;
            int visible = 0;

            foreach (HubPage.TabChoice tab in tabs)
            {
                visible += tab.Visible ? 1 : 0;
            }

            TabRows.Children.Clear();

            for (int i = 0; i < tabs.Count; i++)
            {
                TabRows.Children.Add(MakeRow(tabs[i], i, tabs.Count, visible));
            }
        }

        private Grid MakeRow(HubPage.TabChoice tab, int index, int count, int visible)
        {
            Grid row = new Grid { Height = 46, Padding = new Thickness(14, 0, 8, 0), Background = Palette.Get("Row"), CornerRadius = new CornerRadius(8), ColumnSpacing = 4 };

            foreach (GridLength width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            }

            FontIcon icon = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, Glyph = tab.Glyph, Foreground = Palette.Get(tab.Visible ? "Accent" : "Outline") };
            TextBlock name = new TextBlock { Text = tab.Name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Foreground = Palette.Get(tab.Visible ? "White" : "Muted") };
            ToggleSwitch shown = new ToggleSwitch { IsOn = tab.Visible, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 0, Width = 48, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

            // One tab always stays
            shown.IsEnabled = !tab.Visible || visible > 1;
            AutomationProperties.SetName(shown, "Show " + tab.Name);
            shown.Toggled += (s, e) =>
            {
                if (!filling)
                {
                    HubPage.Current?.ShowTab(tab.Key, shown.IsOn);
                    Refill(index, 2);
                }
            };

            UIElement[] parts = { icon, name, MakeArrow(tab, index, -1, index > 0), MakeArrow(tab, index, 1, index < count - 1), shown };

            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetColumn((FrameworkElement)parts[i], i);
                row.Children.Add(parts[i]);
            }

            return row;
        }

        private Button MakeArrow(HubPage.TabChoice tab, int index, int step, bool enabled)
        {
            Button arrow = new Button
            {
                Style = Palette.Style("IconButton"),
                IsEnabled = enabled,
                Content = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Glyph = step < 0 ? "" : "" }
            };

            AutomationProperties.SetName(arrow, "Move " + tab.Name + (step < 0 ? " up" : " down"));
            arrow.Click += (s, e) =>
            {
                HubPage.Current?.MoveTab(tab.Key, step);
                Refill(index + step, step < 0 ? 0 : 1);
            };

            return arrow;
        }

        /// <summary>Draws the rows again and puts the focus back on the tab that was changed: 0 up, 1 down, 2 the switch.</summary>
        private void Refill(int index, int part)
        {
            filling = true;
            ShowTabs();
            filling = false;

            Grid row = (Grid)TabRows.Children[index];
            row.UpdateLayout();

            foreach (int child in new[] { part + 2, part == 0 ? 3 : 2, 4 })
            {
                if (row.Children[child] is Control control && control.IsEnabled && control.Focus(FocusState.Programmatic))
                {
                    return;
                }
            }
        }

        private void Library_Click(object sender, RoutedEventArgs e) => HubPage.Current?.ShowLibrarySettings();

        private void Setup_Click(object sender, RoutedEventArgs e) => HubPage.Current?.ShowSetup();

        private void News_Click(object sender, RoutedEventArgs e) => HubPage.Current?.ShowNews();

        private void Credits_Click(Windows.UI.Xaml.Documents.Hyperlink sender, Windows.UI.Xaml.Documents.HyperlinkClickEventArgs args) =>
            _ = HubPage.Current?.OpenLinkAsync(new System.Uri("https://github.com/ykyritsis/steamgriddb-xbox/blob/master/SteamGridDB.Xbox/Assets/Pads/CREDITS.md"));

        private void Undo_Click(object sender, RoutedEventArgs e) => HubPage.Current?.UndoEverything();

        private void Report_Click(object sender, RoutedEventArgs e) => HubPage.Current?.ReportProblem();
    }
}
