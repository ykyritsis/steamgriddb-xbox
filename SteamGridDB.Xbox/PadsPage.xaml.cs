using System;
using System.Collections.Generic;
using System.Linq;

using SteamGridDB.Xbox.Services;

using Windows.Data.Json;
using Windows.System;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace SteamGridDB.Xbox
{
    /// <summary>The Controllers tab: what is connected, how full it is, and who is player 1.</summary>
    public sealed partial class PadsPage : Page, IHubPage
    {
        private sealed class Place { public Image Picture; public TextBlock Name, Detail; }

        private sealed class Row
        {
            public string Key;
            public Grid Root;
            public Image Picture;
            public TextBlock Name, Detail, Percent, Number;
            public FontIcon Battery;
            public Button Shake, Player;
        }

        private readonly Place[] places = new Place[4];
        private readonly List<Row> rows = new List<Row>();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };

        private string shown;
        private DateTime pinged = DateTime.MinValue, noteUntil = DateTime.MinValue, since;
        private long lastNote = -1;

        public PadsPage()
        {
            InitializeComponent();

            for (int i = 0; i < places.Length; i++)
            {
                places[i] = MakePlace(i);
            }

            timer.Tick += (s, e) => Tick();
            KeyDown += Page_KeyDown;
            Unloaded += (s, e) => timer.Stop();
        }

        public (string Button, string Text)[] Hints { get; } = { ("A", "Select"), ("X", "Vibrate"), ("Y", "Pair") };

        public void SetActive(bool active)
        {
            if (active)
            {
                since = DateTime.UtcNow;
                pinged = DateTime.MinValue;
                timer.Start();
                Tick();
            }
            else
            {
                timer.Stop();
            }
        }

        private void Tick()
        {
            DateTime now = DateTime.UtcNow;

            if (now - pinged > TimeSpan.FromSeconds(1))
            {
                pinged = now;
                PadsLink.Ping();
            }

            if (NoteBar.Visibility == Visibility.Visible && now > noteUntil)
            {
                NoteBar.Visibility = Visibility.Collapsed;
            }

            string text = PadsLink.ReadState();
            JsonObject state = null;
            bool alive = text != null && JsonObject.TryParse(text, out state) && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (long)CompanionLink.Num(state, "beat") < 5000;

            if (!alive)
            {
                _ = PadsLink.StartAsync();

                if (now - since > TimeSpan.FromSeconds(8) && shown != string.Empty)
                {
                    shown = string.Empty;
                    Show(new List<JsonObject>());
                    NothingText.Text = "Controllers could not be read. Trying again";
                }

                return;
            }

            since = now;
            JsonArray list = CompanionLink.Arr(state, "pads") ?? new JsonArray();
            string stamp = list.Stringify();

            if (stamp != shown)
            {
                shown = stamp;
                Show(list.Where(v => v.ValueType == JsonValueType.Object).Select(v => v.GetObject()).ToList());
            }

            long note = (long)CompanionLink.Num(state, "noteId");

            if (note != lastNote)
            {
                if (lastNote >= 0 && note > 0)
                {
                    NoteText.Text = CompanionLink.Str(state, "note") ?? string.Empty;
                    NoteBar.Visibility = Visibility.Visible;
                    noteUntil = now.AddSeconds(6);
                }

                lastNote = note;
            }
        }

        // ------------------------------------------------------------------ the card

        private Place MakePlace(int index)
        {
            Place place = new Place
            {
                Picture = new Image { Height = 34, HorizontalAlignment = HorizontalAlignment.Center },
                Name = new TextBlock { Text = "Player " + (index + 1), FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                Detail = new TextBlock { Style = Palette.Style("Small"), HorizontalAlignment = HorizontalAlignment.Center }
            };
            StackPanel body = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };

            body.Children.Add(place.Picture);
            body.Children.Add(place.Name);
            body.Children.Add(place.Detail);
            Grid.SetColumn(body, index);
            Players.Children.Add(body);

            return place;
        }

        private void Show(List<JsonObject> pads)
        {
            for (int i = 0; i < places.Length; i++)
            {
                JsonObject pad = pads.FirstOrDefault(p => (int)CompanionLink.Num(p, "player") == i + 1);

                SetPicture(places[i].Picture, pad == null ? "pad" : CompanionLink.Str(pad, "art"));
                places[i].Picture.Opacity = pad == null ? 0.25 : 1;
                places[i].Name.Foreground = Palette.Get(pad != null ? "White" : "Muted");
                places[i].Detail.Text = pad == null ? "Free" : BatteryText(pad) ?? CompanionLink.Str(pad, "link") ?? string.Empty;
                places[i].Detail.Foreground = Palette.Get(pad != null && IsLow(pad) ? "Amber" : "Muted");
            }

            CountText.Text = pads.Count == 0 ? string.Empty : pads.Count.ToString();
            Nothing.Visibility = pads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            NothingText.Text = "No controller connected";

            // Rows stay with their place, so the d-pad does not lose its way when something changes
            while (rows.Count < pads.Count)
            {
                Row row = MakeRow();
                rows.Add(row);
                PadRows.Children.Add(row.Root);
            }

            while (rows.Count > pads.Count)
            {
                bool hadFocus = IsInside(FocusManager.GetFocusedElement() as DependencyObject, rows[rows.Count - 1].Root);

                PadRows.Children.Remove(rows[rows.Count - 1].Root);
                rows.RemoveAt(rows.Count - 1);

                if (hadFocus)
                {
                    PairButton.Focus(FocusState.Programmatic);
                }
            }

            for (int i = 0; i < pads.Count; i++)
            {
                Fill(rows[i], pads[i]);
            }
        }

        // ------------------------------------------------------------------ one controller

        private Row MakeRow()
        {
            Row row = new Row
            {
                Picture = new Image { Width = 52, Height = 36 },
                Root = new Grid { MinHeight = 56, Padding = new Thickness(8, 0, 8, 0), Background = Palette.Get("Row"), CornerRadius = new CornerRadius(8), ColumnSpacing = 10 },
                Name = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                Detail = new TextBlock { Style = Palette.Style("Small") },
                Percent = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Foreground = Palette.Get("Soft") },
                Battery = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20 },
                Number = new TextBlock { VerticalAlignment = VerticalAlignment.Center },
                Shake = new Button { Style = Palette.Style("BoxedIconButton"), Content = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 15, Glyph = "" } },
                Player = new Button { Style = Palette.Style("SecondaryButton"), Padding = new Thickness(11, 0, 9, 0), MinWidth = 88 }
            };

            foreach (GridLength width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
            {
                row.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            }

            StackPanel words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            StackPanel battery = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
            StackPanel number = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };

            words.Children.Add(row.Name);
            words.Children.Add(row.Detail);
            battery.Children.Add(row.Percent);
            battery.Children.Add(row.Battery);
            number.Children.Add(row.Number);
            number.Children.Add(new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10, Glyph = "", Foreground = Palette.Get("Muted") });
            row.Player.Content = number;

            UIElement[] parts = { row.Picture, words, battery, row.Shake, row.Player };

            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetColumn((FrameworkElement)parts[i], i);
                row.Root.Children.Add(parts[i]);
            }

            ToolTipService.SetToolTip(row.Shake, "Vibrate, to see which one this is");
            row.Shake.Click += (s, e) => PadsLink.Send("buzz", row.Key);

            MenuFlyout menu = new MenuFlyout();

            for (int i = 1; i <= 4; i++)
            {
                string player = i.ToString();
                MenuFlyoutItem item = new MenuFlyoutItem { Text = "Player " + player };
                item.Click += (s, e) => PadsLink.Send("player", row.Key, player);
                menu.Items.Add(item);
            }

            row.Player.Flyout = menu;

            return row;
        }

        private static void Fill(Row row, JsonObject pad)
        {
            int player = (int)CompanionLink.Num(pad, "player");
            string battery = BatteryText(pad), name = CompanionLink.Str(pad, "name") ?? "Controller";
            bool xbox = CompanionLink.Bool(pad, "xbox");

            row.Key = CompanionLink.Str(pad, "key") ?? string.Empty;
            row.Name.Text = name;
            SetPicture(row.Picture, CompanionLink.Str(pad, "art"));
            row.Detail.Text = CompanionLink.Str(pad, "link") ?? string.Empty;
            row.Percent.Text = battery ?? string.Empty;
            row.Percent.Visibility = battery == null ? Visibility.Collapsed : Visibility.Visible;
            row.Battery.Visibility = row.Percent.Visibility;
            row.Battery.Glyph = BatteryGlyph(pad);
            row.Battery.Foreground = Palette.Get(IsLow(pad) ? "Amber" : "Accent");
            row.Number.Text = player > 0 ? "Player " + player : "Player";
            row.Shake.Visibility = row.Player.Visibility = xbox ? Visibility.Visible : Visibility.Collapsed;

            AutomationProperties.SetName(row.Shake, "Vibrate " + name);
            AutomationProperties.SetName(row.Player, name + ", " + (player > 0 ? "player " + player : "no player number"));

            for (int i = 0; i < 4; i++)
            {
                ((MenuFlyout)row.Player.Flyout).Items[i].IsEnabled = i + 1 != player;
            }
        }

        private static void SetPicture(Image image, string art)
        {
            if (image.Tag as string != (art ?? "pad"))
            {
                image.Tag = art ?? "pad";
                image.Source = new BitmapImage(new Uri("ms-appx:///Assets/Pads/" + image.Tag + ".png")) { DecodePixelWidth = 54, DecodePixelType = DecodePixelType.Logical };
            }
        }

        private static bool IsLow(JsonObject pad)
        {
            int percent = (int)CompanionLink.Num(pad, "battery"), level = (int)CompanionLink.Num(pad, "level");

            return !CompanionLink.Bool(pad, "charging") && (percent >= 0 ? percent <= 15 : level >= 0 && level <= 1);
        }

        /// <summary>Percent, or a word for controllers that only tell a rough level. Null when it is not known.</summary>
        private static string BatteryText(JsonObject pad)
        {
            int percent = (int)CompanionLink.Num(pad, "battery"), level = (int)CompanionLink.Num(pad, "level");

            return percent >= 0 ? percent + "%" : level < 0 ? null : new[] { "Empty", "Low", "Medium", "Full" }[Math.Min(level, 3)];
        }

        private static string BatteryGlyph(JsonObject pad)
        {
            int percent = (int)CompanionLink.Num(pad, "battery"), level = (int)CompanionLink.Num(pad, "level");
            int tenth = Math.Min(10, percent >= 0 ? (int)Math.Round(percent / 10.0) : Math.Max(level, 0) * 10 / 3);

            return CompanionLink.Bool(pad, "charging")
                ? (tenth == 10 ? "" : tenth == 9 ? "" : ((char)(0xE85A + tenth)).ToString())
                : tenth == 10 ? "" : ((char)(0xE850 + tenth)).ToString();
        }

        // ------------------------------------------------------------------ buttons

        private static bool IsInside(DependencyObject inner, DependencyObject outer)
        {
            for (DependencyObject o = inner; o != null; o = VisualTreeHelper.GetParent(o))
            {
                if (o == outer)
                {
                    return true;
                }
            }

            return false;
        }

        private async void PairButton_Click(object sender, RoutedEventArgs e) => await (HubPage.Current ?? throw new InvalidOperationException()).OpenLinkAsync(new Uri("ms-settings:bluetooth"));

        private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Handled || VisualTreeHelper.GetOpenPopups(Window.Current).Count > 0)
            {
                return;
            }

            if (e.Key == VirtualKey.GamepadX)
            {
                DependencyObject focused = FocusManager.GetFocusedElement() as DependencyObject;
                Row row = rows.FirstOrDefault(r => IsInside(focused, r.Root)) ?? rows.FirstOrDefault();

                if (row?.Shake.Visibility == Visibility.Visible)
                {
                    PadsLink.Send("buzz", row.Key);
                }

                e.Handled = true;
            }
            else if (e.Key == VirtualKey.GamepadY)
            {
                e.Handled = true;
                PairButton_Click(sender, e);
            }
        }
    }
}
