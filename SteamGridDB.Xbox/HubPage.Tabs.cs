using System;
using System.Collections.Generic;
using System.Linq;

using SteamGridDB.Xbox.Services;

using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace SteamGridDB.Xbox
{
    // Which tabs there are and in what order, as chosen on the Settings tab. Hiding a tab only takes its button away: what
    // it was set to do, such as borderless for a game, keeps working.
    public sealed partial class HubPage
    {
        private const string tabsSetting = "tabs";

        /// <summary>One line of the Settings tab.</summary>
        public sealed class TabChoice
        {
            public string Key, Name, Glyph;
            public bool Visible;
        }

        internal IReadOnlyList<TabChoice> TabChoices =>
            tabs.Where(t => t != settingsTab).Select(t => new TabChoice { Key = t.Key, Name = t.Name, Glyph = t.Glyph.Glyph, Visible = t.IsVisible }).ToList();

        private HubTab[] VisibleTabs => tabs.Where(t => t.IsVisible).ToArray();

        /// <summary>The saved order: names with commas between them, and a minus before the hidden ones.</summary>
        private void LoadTabs()
        {
            string[] saved = (ApplicationData.Current.LocalSettings.Values[tabsSetting] as string ?? string.Empty).Split(',');
            List<HubTab> order = new List<HubTab>();

            foreach (string entry in saved)
            {
                HubTab tab = tabs.FirstOrDefault(t => t != settingsTab && t.Key == entry.TrimStart('-'));

                if (tab != null && !order.Contains(tab))
                {
                    tab.IsVisible = !entry.StartsWith("-", StringComparison.Ordinal);
                    order.Add(tab);
                }
            }

            // A tab that came with an update goes where it is by default: behind the one before it
            for (int i = 0; i < tabs.Length; i++)
            {
                if (tabs[i] != settingsTab && !order.Contains(tabs[i]))
                {
                    order.Insert(i == 0 ? 0 : order.IndexOf(tabs[i - 1]) + 1, tabs[i]);
                }
            }

            // The extras are there for who wants them: the installer asks. Somebody who had the widget before keeps what they had
            if (firstRun)
            {
                string[] wanted = WantedExtras();

                foreach (HubTab extra in order.Where(t => t.Key == "opti" || t.Key == "tasks"))
                {
                    extra.IsVisible = wanted.Contains(extra.Key);
                }
            }

            if (!order.Any(t => t.IsVisible))
            {
                order[0].IsVisible = true;
            }

            tabs = order.Concat(new[] { settingsTab }).ToArray();

            if (firstRun)
            {
                SaveTabs();
            }
            else
            {
                LayoutTabs();
            }
        }

        /// <summary>What was chosen in install.ps1. Without it, only who used OptiHelper before gets the extras.</summary>
        private static string[] WantedExtras()
        {
            try
            {
                return System.IO.File.ReadAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "extras.txt")).Trim().Split(',');
            }
            catch (Exception)
            {
                return CompanionLink.WasUsed ? new[] { "opti", "tasks" } : new string[0];
            }
        }

        private void SaveTabs()
        {
            ApplicationData.Current.LocalSettings.Values[tabsSetting] = string.Join(",", tabs.Where(t => t != settingsTab).Select(t => (t.IsVisible ? string.Empty : "-") + t.Key));
            LayoutTabs();
        }

        private void LayoutTabs()
        {
            HubTab[] visible = VisibleTabs;

            TabRow.Children.Clear();
            TabRow.ColumnDefinitions.Clear();

            for (int i = 0; i < visible.Length; i++)
            {
                TabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = visible[i] == settingsTab ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(visible[i].Button, i);
                TabRow.Children.Add(visible[i].Button);

                // Five names only fit a small widget in smaller letters
                if (visible[i].Label != null)
                {
                    visible[i].Label.FontSize = visible.Length > 5 ? 11 : 12;
                }
            }
        }

        internal void ShowTab(string key, bool show)
        {
            HubTab tab = tabs.First(t => t.Key == key);

            if (show || VisibleTabs.Length > 2)
            {
                tab.IsVisible = show;
                SaveTabs();
            }
        }

        internal void MoveTab(string key, int step)
        {
            int from = Array.FindIndex(tabs, t => t.Key == key), to = from + step;

            // The Settings tab stays last
            if (from < 0 || to < 0 || to >= tabs.Length - 1)
            {
                return;
            }

            HubTab moved = tabs[from];
            tabs[from] = tabs[to];
            tabs[to] = moved;
            SaveTabs();
        }

        /// <summary>The settings of the Library tab. They live on its page, which knows the games.</summary>
        internal async void ShowLibrarySettings() => await LibraryPage().ShowSettingsAsync();

        private PrimaryWidget LibraryPage()
        {
            HubTab library = tabs.First(t => t.Key == "library");

            if (library.Frame.Content == null)
            {
                library.Frame.Navigate(library.Page, widget);
            }

            return (PrimaryWidget)library.Frame.Content;
        }

        internal async void UseExtraLaunchers(bool on) => await LibraryPage().UseExtraLaunchersAsync(on);

        internal async void UndoEverything()
        {
            TextBlock text = new TextBlock
            {
                Text = "\u2022  Every game gets its original cover back. The covers you chose are lost\n\n" +
                    "\u2022  The files of Steam, Ubisoft Connect and EA go back to how they were, so games can go missing from the Xbox app again\n\n" +
                    "\u2022  OptiScaler is removed from your games\n\n" +
                    "The Xbox app restarts. Games you added to it stay.",
                TextWrapping = TextWrapping.Wrap
            };

            if (await ShowDialogAsync("Undo everything?", new ScrollViewer { Content = text }, "Undo everything", "Cancel") != ContentDialogResult.Primary)
            {
                return;
            }

            PrimaryWidget library = LibraryPage();
            Open(tabs.First(t => t.Key == "library"));
            await library.UndoEverythingAsync();
        }
    }
}
