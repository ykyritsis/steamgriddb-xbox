using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using SteamGridDB.Xbox.Services;

using Windows.Data.Json;
using Windows.Gaming.Input;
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
        private sealed class Place { public Picture Picture; public TextBlock Name, Detail; }

        /// <summary>The controller's photo, or the plain sign for a controller when there is none.</summary>
        private sealed class Picture : Grid
        {
            private readonly Image photo = new Image();
            private readonly Grid sign = new Grid();
            private readonly FontIcon icon = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 24, Glyph = "\uE7FC", Foreground = Palette.Get("Soft") };
            private readonly FontIcon add = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, Glyph = "\uE722", Foreground = Palette.Get("Accent"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 4, 2) };
            private Uri shown;

            /// <param name="choosable">Pressing it picks a photo, so a missing one shows a camera.</param>
            public Picture(bool choosable = false)
            {
                add.Visibility = choosable ? Visibility.Visible : Visibility.Collapsed;
                sign.Children.Add(icon);
                sign.Children.Add(add);
                Children.Add(sign);
                Children.Add(photo);
            }

            public void Set(Uri uri, bool strong = true)
            {
                sign.Visibility = uri == null ? Visibility.Visible : Visibility.Collapsed;
                icon.Foreground = Palette.Get(strong ? "Soft" : "Outline");

                if (uri != shown)
                {
                    shown = uri;
                    photo.Source = uri == null ? null : new BitmapImage(uri) { DecodePixelWidth = 60, DecodePixelType = DecodePixelType.Logical };
                }
            }
        }

        private sealed class Row
        {
            public string Key, Title, Art;
            public int Vendor, Product;
            public Grid Root;
            public Button Photo;
            public Picture Picture;
            public TextBlock Name, Detail, Percent, Number;
            public FontIcon Battery;
            public Button Shake, Player;
        }

        private readonly Place[] places = new Place[4];
        private readonly List<Row> rows = new List<Row>();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };

        private string shown;
        private JsonObject read;
        private DateTime noteUntil = DateTime.MinValue, since;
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

            HelperLink.Controllers.Look();

            if (NoteBar.Visibility == Visibility.Visible && now > noteUntil)
            {
                NoteBar.Visibility = Visibility.Collapsed;
            }

            JsonObject state = HelperLink.Controllers.ReadState();

            if (HelperLink.Age(state) > TimeSpan.FromSeconds(5))
            {
                _ = HelperLink.Controllers.StartAsync();

                if (now - since > TimeSpan.FromSeconds(8) && shown != string.Empty)
                {
                    shown = string.Empty;
                    Show(new List<JsonObject>());
                    NothingText.Text = "Controllers could not be read. Trying again";
                }

                return;
            }

            since = now;

            if (ReferenceEquals(state, read))
            {
                return;
            }

            read = state;
            JsonArray list = Json.Arr(state, "pads") ?? new JsonArray();
            string stamp = list.Stringify();

            if (stamp != shown)
            {
                shown = stamp;
                Show(list.Where(v => v.ValueType == JsonValueType.Object).Select(v => v.GetObject()).ToList());
            }

            long note = (long)Json.Num(state, "noteId");

            if (note != lastNote)
            {
                if (lastNote >= 0 && note > 0)
                {
                    ShowNote(Json.Str(state, "note") ?? string.Empty);
                }

                lastNote = note;
            }
        }

        private void ShowNote(string text)
        {
            NoteText.Text = text;
            NoteBar.Visibility = Visibility.Visible;
            noteUntil = DateTime.UtcNow.AddSeconds(6);
        }

        // ------------------------------------------------------------------ the card

        private Place MakePlace(int index)
        {
            Place place = new Place
            {
                Picture = new Picture { Width = 56, Height = 38, HorizontalAlignment = HorizontalAlignment.Center },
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
                JsonObject pad = pads.FirstOrDefault(p => (int)Json.Num(p, "player") == i + 1);

                places[i].Picture.Set(pad == null ? null : PadPictures.Find(Json.Str(pad, "name") ?? string.Empty, Json.Str(pad, "art")), pad != null);
                places[i].Name.Foreground = Palette.Get(pad != null ? "White" : "Muted");
                places[i].Detail.Text = pad == null ? "Free" : BatteryText(pad) ?? Json.Str(pad, "link") ?? string.Empty;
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
                Photo = new Button { Style = Palette.Style("IconButton"), Width = 64, Height = 48, Padding = new Thickness(2) },
                Picture = new Picture(true) { Width = 58, Height = 40 },
                Root = new Grid { MinHeight = 56, Padding = new Thickness(4, 0, 8, 0), Background = Palette.Get("Row"), CornerRadius = new CornerRadius(8), ColumnSpacing = 8 },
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

            row.Photo.Content = row.Picture;
            row.Photo.Click += (s, e) => PhotoMenu(row);
            ToolTipService.SetToolTip(row.Photo, "Choose a photo of this controller");

            UIElement[] parts = { row.Photo, words, battery, row.Shake, row.Player };

            for (int i = 0; i < parts.Length; i++)
            {
                Grid.SetColumn((FrameworkElement)parts[i], i);
                row.Root.Children.Add(parts[i]);
            }

            ToolTipService.SetToolTip(row.Shake, "Vibrate, to see which one this is");
            row.Shake.Click += (s, e) => Shake(row);

            MenuFlyout menu = new MenuFlyout();

            for (int i = 1; i <= 4; i++)
            {
                string player = i.ToString();
                MenuFlyoutItem item = new MenuFlyoutItem { Text = "Player " + player };
                item.Click += (s, e) => HelperLink.Controllers.Send("player", row.Key, player);
                menu.Items.Add(item);
            }

            row.Player.Flyout = menu;

            return row;
        }

        private static void Fill(Row row, JsonObject pad)
        {
            int player = (int)Json.Num(pad, "player");
            string battery = BatteryText(pad), name = Json.Str(pad, "name") ?? "Controller";
            bool xbox = Json.Bool(pad, "xbox");

            row.Key = Json.Str(pad, "key") ?? string.Empty;
            row.Vendor = (int)Json.Num(pad, "vendor");
            row.Product = (int)Json.Num(pad, "product");
            row.Name.Text = name;
            row.Title = name;
            row.Art = Json.Str(pad, "art");
            row.Picture.Set(PadPictures.Find(name, row.Art));
            AutomationProperties.SetName(row.Photo, "Photo of " + name);
            row.Detail.Text = Json.Str(pad, "link") ?? string.Empty;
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

        private void PhotoMenu(Row row)
        {
            if (!PadPictures.HasOwn(row.Title))
            {
                _ = ChoosePhotoAsync(row.Title);
                return;
            }

            MenuFlyout menu = new MenuFlyout();
            MenuFlyoutItem choose = new MenuFlyoutItem { Text = "Choose another photo" }, forget = new MenuFlyoutItem { Text = "Remove my photo" };
            string name = row.Title;

            choose.Click += (s, e) => _ = ChoosePhotoAsync(name);
            forget.Click += (s, e) =>
            {
                try
                {
                    PadPictures.Forget(name);
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
                {
                    ShowNote("The photo could not be removed. Try again");
                }

                shown = null;   // drawn again at the next look
            };
            menu.Items.Add(choose);
            menu.Items.Add(forget);
            menu.ShowAt(row.Photo);
        }

        private async Task ChoosePhotoAsync(string name)
        {
            try
            {
                if (await PadPictures.ChooseAsync(name))
                {
                    shown = null;
                }
            }
            catch (Exception ex)
            {
                // Not every Game Bar can open the file picker, and not every file is a picture
                System.Diagnostics.Debug.WriteLine(ex.ToString());
                ShowNote("That photo could not be used");
            }
        }

        private static bool IsLow(JsonObject pad)
        {
            int percent = (int)Json.Num(pad, "battery"), level = (int)Json.Num(pad, "level");

            return !Json.Bool(pad, "charging") && (percent >= 0 ? percent <= 15 : level >= 0 && level <= 1);
        }

        /// <summary>Percent, or a word for controllers that only tell a rough level. Null when it is not known.</summary>
        private static string BatteryText(JsonObject pad)
        {
            int percent = (int)Json.Num(pad, "battery"), level = (int)Json.Num(pad, "level");

            return percent >= 0 ? percent + "%" : level < 0 ? null : new[] { "Empty", "Low", "Medium", "Full" }[Math.Min(level, 3)];
        }

        private static string BatteryGlyph(JsonObject pad)
        {
            int percent = (int)Json.Num(pad, "battery"), level = (int)Json.Num(pad, "level");
            int tenth = Math.Min(10, percent >= 0 ? (int)Math.Round(percent / 10.0) : Math.Max(level, 0) * 10 / 3);

            return Json.Bool(pad, "charging")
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

        // ------------------------------------------------------------------ vibrate

        private bool shaking;

        /// <summary>
        /// Two strong shakes. With Game Bar open a controller ignores what programs behind it ask, so the widget shakes it
        /// itself. The helper asks the driver as well: that works for a controller Windows does not give to the widget.
        /// </summary>
        private async void Shake(Row row)
        {
            if (shaking)
            {
                return;
            }

            shaking = true;
            string result = "not found";

            try
            {
                Gamepad gamepad = Find(row);

                if (gamepad != null)
                {
                    result = "asked";
                }

                HelperLink.Controllers.Send("buzz", row.Key, result + " among " + Gamepad.Gamepads.Count);

                for (int i = 0; gamepad != null && i < 2; i++)
                {
                    gamepad.Vibration = new GamepadVibration { LeftMotor = 1, RightMotor = 1, LeftTrigger = 1, RightTrigger = 1 };
                    await Task.Delay(400);
                    gamepad.Vibration = new GamepadVibration();
                    await Task.Delay(200);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());   // unplugged at that moment
            }
            finally
            {
                shaking = false;
            }
        }

        /// <summary>Windows' own object for a controller in the list. Null when it is not certain which one it is.</summary>
        private Gamepad Find(Row row)
        {
            List<Gamepad> all = Gamepad.Gamepads.ToList();
            List<Gamepad> same = all.Where(g =>
            {
                RawGameController raw = RawGameController.FromGameController(g);

                return raw != null && raw.HardwareVendorId == row.Vendor && raw.HardwareProductId == row.Product;
            }).ToList();

            return same.Count == 1 ? same[0] : all.Count == 1 && rows.Count(r => r.Shake.Visibility == Visibility.Visible) == 1 ? all[0] : null;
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
                    Shake(row);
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
