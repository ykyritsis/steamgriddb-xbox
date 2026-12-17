using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Storage;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;

using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.SteamGridDB;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    /// <summary>One game the PC offers, or its desktop.</summary>
    public sealed class StreamGame : INotifyPropertyChanged
    {
        private bool added, open;

        public event PropertyChangedEventHandler PropertyChanged;

        public long Id { get; set; }

        /// <summary>The name the PC knows it by.</summary>
        public string Name { get; set; }
        public string Title { get; set; }
        public string ArtFile { get; set; }
        public bool IsTool { get; set; }
        public ImageSource Art { get; set; }
        public ImageSource XboxLogo { get; set; }

        public bool IsDesktop => Name == "Desktop";
        public string Glyph => IsDesktop ? "\uE977" : "\uE7FC";
        public string PlayName => "Play " + Title;

        public bool Added { get => added; set => Set(ref added, value); }
        public bool Open { get => open; set => Set(ref open, value); }

        public string About => open ? "Open on the PC" : IsDesktop ? "For games not in the list" : string.Empty;
        public SolidColorBrush AboutColor => Palette.Get(open ? "Accent" : "Muted");
        public Visibility AboutShown => About.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public string KeepText => added ? "In Xbox app" : "Add to Xbox app";
        public string KeepName => added ? Title + " is in the Xbox app. Remove" : "Add " + Title + " to the Xbox app";
        public SolidColorBrush KeepColor => Palette.Get(added ? "Muted" : "White");
        public Visibility AddedShown => added ? Visibility.Visible : Visibility.Collapsed;
        public Visibility LogoShown => !added && XboxLogo != null ? Visibility.Visible : Visibility.Collapsed;

        // All of the row's texts follow from these two, so everything is read again
        private void Set(ref bool field, bool value)
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            }
        }
    }

    /// <summary>
    /// The Streaming tab: plays the PC's games on this device with Moonlight, and puts them in the Xbox app as covers of
    /// their own.
    /// </summary>
    public sealed partial class StreamPage : Page, IHubPage
    {
        private readonly ObservableCollection<StreamGame> tiles = new ObservableCollection<StreamGame>();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly Dictionary<string, TextBlock> qualityTexts = new Dictionary<string, TextBlock>();
        private readonly Dictionary<string, Button> qualityButtons = new Dictionary<string, Button>();

        private readonly Dictionary<string, string> names = new Dictionary<string, string>();

        private JsonObject state;
        private string listKey, host, link, attention;
        private string shownNews;
        private DateTime shownAt = DateTime.MinValue, since = DateTime.MinValue, noteUntil = DateTime.MinValue, sureUntil = DateTime.MinValue;
        private long lastNote = -1, nowArtFor = -1;
        private List<CustomGameEntry> added = new List<CustomGameEntry>();
        private bool adding, changed, active;

        public (string Button, string Text)[] Hints { get; } = { ("A", "Select"), ("X", "Read games again") };

        public StreamPage()
        {
            InitializeComponent();
            TopCard.LeftButton.Click += Client_Click;
            TopCard.RightButton.Click += Pc_Click;
            TopCard.AttentionButton.Click += Attention_Click;
            TopCard.RightLogo.Source = new BitmapImage(new Uri("ms-appx:///Assets/Sunshine.png"));
            Games.ItemsSource = tiles;
            MakeQuality();
            ShowClient(null);
            ShowPc(null);
            timer.Tick += (s, e) => Tick();
            KeyDown += Page_KeyDown;
            Unloaded += (s, e) => SetActive(false);
        }

        /// <summary>The helper stops by itself when nothing looks at this page any more.</summary>
        public async void SetActive(bool active)
        {
            if (this.active == active)
            {
                return;
            }

            this.active = active;

            if (!active)
            {
                timer.Stop();
                TopCard.Show(LinkLook.Idle);

                return;
            }

            since = DateTime.UtcNow;
            timer.Start();
            Tick();
            await ReadAddedAsync();
        }

        private async void Tick()
        {
            HelperLink.Streaming.Look();

            JsonObject before = state;
            state = HelperLink.Streaming.ReadState();

            bool alive = HelperLink.Age(state) < TimeSpan.FromSeconds(4);

            if (alive)
            {
                lastTime = null;
                RepeatEnd();

                // The helper writes every second to say it is there. Only news is drawn, and now and then the minutes
                string news = ReferenceEquals(before, state) ? shownNews : System.Text.RegularExpressions.Regex.Replace(state.Stringify(), "\"beat\":\\d+", string.Empty);

                if (news != shownNews || DateTime.UtcNow - shownAt > TimeSpan.FromSeconds(5))
                {
                    shownNews = news;
                    shownAt = DateTime.UtcNow;
                    Show();
                }
            }
            else
            {
                if (shownNews == null && state != null)
                {
                    ShowLast();
                }

                state = lastTime ?? state;

                await HelperLink.Streaming.StartAsync();

                if (DateTime.UtcNow - since > TimeSpan.FromSeconds(12))
                {
                    Note("The widget's helper does not start. Restarting the device usually fixes that", true);
                }
            }

            if (DateTime.UtcNow > sureUntil && EndButton.Tag != null)
            {
                AskSure(false);
            }

            if (!adding && NoteBar.Visibility == Visibility.Visible && DateTime.UtcNow > noteUntil)
            {
                NoteBar.Visibility = Visibility.Collapsed;
            }
        }

        // ------------------------------------------------------------------ what the helper sees

        private JsonObject lastTime;

        /// <summary>
        /// The games as they were last time, while the helper starts. Whether the PC is there and what is open on it can have
        /// changed, so nothing is said about that. A press already counts: the helper reads it when it is there.
        /// </summary>
        private void ShowLast()
        {
            lastTime = state = JsonObject.Parse(state.Stringify());

            foreach (string name in new[] { "stream", "running", "busy", "note", "noteId", "listError", "listing" })
            {
                state.Remove(name);
            }

            if (Json.Str(state, "host") != null)
            {
                state["link"] = JsonValue.CreateStringValue("checking");
            }

            Show();
            shownNews = string.Empty;
            lastNote = -1;
        }

        private void Show()
        {
            JsonObject client = Json.Obj(state, "client"), stream = Json.Obj(state, "stream"), running = Json.Obj(state, "running");
            string busy = Json.Str(state, "busy");

            host = Json.Str(state, "host");
            link = Json.Str(state, "link");
            ShowClient(client);
            ShowPc(Pcs().FirstOrDefault(h => Json.Str(h, "id") == host));
            ShowLine(stream != null);
            ShowAttention(client, busy);
            ShowNow(stream, running, busy);
            ShowQuality(stream != null);
            ShowGames(Json.Num(stream ?? running, "id"));

            long note = (long)Json.Num(state, "noteId");

            if (lastNote >= 0 && note != lastNote && Json.Str(state, "note") is string text)
            {
                Note(text);
            }

            lastNote = note;
        }

        private IEnumerable<JsonObject> Pcs() => (Json.Arr(state, "hosts") ?? new JsonArray()).Where(h => h.ValueType == JsonValueType.Object).Select(h => h.GetObject());

        private void ShowClient(JsonObject client)
        {
            bool found = Json.Bool(client, "found");

            TopCard.LeftName.Text = "Moonlight";
            TopCard.LeftState.Text = client == null ? "Looking" : found ? Json.Str(client, "version") is string v ? "Found, version " + v : "Found" : "Not on this device";
            TopCard.LeftDot.Fill = Palette.Get(client == null ? "Outline" : found ? "Accent" : "Amber");
            TopCard.LeftLogo.Opacity = found ? 1 : 0.4;
            SetLogo(TopCard.LeftLogo, Json.Str(client, "logo"));
            TopCard.LeftGlyph.Visibility = TopCard.LeftLogo.Source == null ? Visibility.Visible : Visibility.Collapsed;
            TopCard.LeftGlyph.Foreground = Palette.Get(found ? "White" : "Muted");
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(TopCard.LeftButton, "Moonlight, " + TopCard.LeftState.Text);
        }

        private void ShowPc(JsonObject pc)
        {
            bool online = link == "online";

            TopCard.RightName.Text = Json.Str(pc, "name") ?? "Your PC";
            TopCard.RightState.Text = state == null || link == "checking" ? "Looking" : online ? (Json.Str(pc, "kind") ?? "Sunshine") + " is ready" : link == "waking" ? "Waking" : link == "offline" ? "Off or asleep" : "Not added yet";
            TopCard.RightDot.Fill = Palette.Get(online ? "Accent" : state == null || link == "checking" ? "Outline" : "Amber");
            // Sunshine's logo is also Vibeshine's; Apollo has its own
            string kind = Json.Str(pc, "kind");
            TopCard.RightLogo.Visibility = pc != null && kind != "Apollo" ? Visibility.Visible : Visibility.Collapsed;
            TopCard.RightLogo.Opacity = online ? 1 : 0.4;
            TopCard.RightGlyph.Visibility = TopCard.RightLogo.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            TopCard.RightGlyph.Foreground = Palette.Get(online ? "White" : "Muted");
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(TopCard.RightButton, TopCard.RightName.Text + ", " + TopCard.RightState.Text);
        }

        private static ImageSource Picture(string art, int width) => art == null ? null : new BitmapImage(new Uri("ms-appdata:///local/Streaming/art/" + art)) { DecodePixelWidth = width };

        private static void SetLogo(Image image, string file)
        {
            if (image.Tag as string != file)
            {
                image.Tag = file;
                image.Source = Picture(file, 64);
            }
        }

        private void ShowLine(bool streaming)
        {
            bool ready = link == "online" && Json.Bool(Json.Obj(state, "client"), "found");

            TopCard.Show(streaming ? LinkLook.Flowing : ready ? LinkLook.On : link == "waking" ? LinkLook.Trying : link == "checking" ? LinkLook.Idle : LinkLook.Broken);
        }

        private void ShowAttention(JsonObject client, string busy)
        {
            string pc = TopCard.RightName.Text;
            bool canWake = Json.Bool(Pcs().FirstOrDefault(h => Json.Str(h, "id") == host), "wake");
            string text = null, button = null;

            attention = !Json.Bool(client, "found") ? "client" : link;

            switch (attention)
            {
                case "client":
                    text = "Moonlight plays your PC's games here. It is free. A portable copy is found once you have opened it";
                    button = "Get Moonlight";
                    break;
                case "none":
                    text = "Open Moonlight and add your PC once. It needs Sunshine, Vibeshine or Apollo on the PC";
                    button = "Open Moonlight";
                    break;
                case "unpaired":
                    text = "Moonlight sees your PC but is not paired with it. Press the PC in Moonlight and follow the PIN";
                    button = "Open Moonlight";
                    break;
                case "waking":
                    text = "Waking " + pc + ". This can take up to a minute";
                    break;
                case "offline":
                    text = canWake ? pc + " does not answer. It may be asleep" : pc + " does not answer. Turn it on to play";
                    button = canWake ? "Wake" : null;
                    break;
            }

            // While a stream is open it proves the rest; the PC may be too busy to answer in time
            TopCard.Attention.Visibility = text != null && Json.Obj(state, "stream") == null ? Visibility.Visible : Visibility.Collapsed;
            TopCard.AttentionText.Text = text ?? string.Empty;
            TopCard.AttentionButton.Content = button;
            TopCard.AttentionButton.Visibility = button != null ? Visibility.Visible : Visibility.Collapsed;
            TopCard.AttentionRing.IsActive = attention == "waking";
            TopCard.AttentionRing.Visibility = attention == "waking" ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void Attention_Click(object sender, RoutedEventArgs e)
        {
            switch (attention)
            {
                case "client":
                    await HubPage.Current.OpenLinkAsync(new Uri("https://moonlight-stream.org/"));
                    break;
                case "none":
                case "unpaired":
                    HelperLink.Streaming.Send("open");
                    break;
                case "offline":
                    HelperLink.Streaming.Send("wake");
                    break;
            }
        }

        // ------------------------------------------------------------------ details

        private static TextBlock Line(string text, string style = "Head") => new TextBlock { Text = text, Style = Palette.Style(style), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = false };

        private void Client_Click(object sender, RoutedEventArgs e)
        {
            JsonObject client = Json.Obj(state, "client");
            var panel = new StackPanel { Width = 300, Spacing = 4 };

            if (Json.Bool(client, "found"))
            {
                panel.Children.Add(new TextBlock { Text = "Moonlight " + Json.Str(client, "version"), FontSize = 15, FontWeight = Windows.UI.Text.FontWeights.SemiBold });
                panel.Children.Add(Line(Json.Str(client, "path")));

                Flyout flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.Bottom };
                Button open = new Button { Content = "Open Moonlight", Style = Palette.Style("SecondaryButton"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };

                open.Click += (s, a) =>
                {
                    HelperLink.Streaming.Send("open");
                    flyout.Hide();
                };
                panel.Children.Add(open);
                flyout.ShowAt(TopCard.LeftButton);
            }
            else
            {
                panel.Children.Add(new TextBlock { Text = "Not found yet", FontSize = 15, FontWeight = Windows.UI.Text.FontWeights.SemiBold });
                panel.Children.Add(Line("Looked in Program Files, the installed apps, and programs that are running now. A portable copy is found once it has been opened."));
                new Flyout { Content = panel, Placement = FlyoutPlacementMode.Bottom }.ShowAt(TopCard.LeftButton);
            }
        }

        private void Pc_Click(object sender, RoutedEventArgs e)
        {
            var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Bottom };
            JsonObject[] pcs = Pcs().ToArray();

            foreach (JsonObject pc in pcs)
            {
                string id = Json.Str(pc, "id");
                bool online = Json.Bool(pc, "online");
                var item = new ToggleMenuFlyoutItem
                {
                    Text = Json.Str(pc, "name") + (online ? "  •  " + Json.Str(pc, "kind") + "  •  " + Json.Str(pc, "address") + (pcs.Count(p => Json.Str(p, "name") == Json.Str(pc, "name")) > 1 ? ":" + Json.Num(pc, "port") : string.Empty) + "  •  " + Math.Max(1, Json.Num(pc, "ms")) + " ms" : "  •  off or asleep"),
                    IsChecked = id == host
                };

                item.Click += (s, a) => HelperLink.Streaming.Send("select", id);
                menu.Items.Add(item);
            }

            if (pcs.Length > 0)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
            }

            if (link == "offline" && Json.Bool(pcs.FirstOrDefault(h => Json.Str(h, "id") == host), "wake"))
            {
                var wake = new MenuFlyoutItem { Text = "Wake " + TopCard.RightName.Text };

                wake.Click += (s, a) => HelperLink.Streaming.Send("wake");
                menu.Items.Add(wake);
            }

            var other = new MenuFlyoutItem { Text = "Add another PC in Moonlight", IsEnabled = Json.Bool(Json.Obj(state, "client"), "found") };

            other.Click += (s, a) => HelperLink.Streaming.Send("open");
            menu.Items.Add(other);
            menu.ShowAt(TopCard.RightButton);
        }

        // ------------------------------------------------------------------ the game that is open

        private void ShowNow(JsonObject stream, JsonObject running, string busy)
        {
            JsonObject now = stream ?? running;

            // Without a card too: something started elsewhere, or a PC that does not tell what it has open
            EndAnyButton.Visibility = now == null && busy == null && link == "online" ? Visibility.Visible : Visibility.Collapsed;

            // "starting" has a card too, so the press is seen to do something
            if (now == null && (busy == null || busy == "stats"))
            {
                Now.Visibility = Visibility.Collapsed;
                changed = false;
                AskSure(false);

                return;
            }

            bool streaming = stream != null, idle = busy == null || busy == "stats";
            string name = Json.Str(now, "name") ?? (busy == "starting" ? starting : null);

            Now.Visibility = Visibility.Visible;
            NowName.Text = name == "Desktop" ? TopCard.RightName.Text + " desktop" : name ?? "A game";
            openName = name;
            NowDot.Fill = Palette.Get(streaming ? "Accent" : "Amber");
            NowState.Text = busy == "starting" ? "Connecting to " + TopCard.RightName.Text
                : busy == "reconnecting" ? "Reconnecting"
                : busy == "disconnecting" ? "Disconnecting"
                : busy == "ending" ? "Ending on " + TopCard.RightName.Text + ". Can take a few minutes"
                : busy == "stats" ? "Streaming from " + TopCard.RightName.Text
                : streaming && changed ? "Reconnect to use the new quality"
                : streaming ? "Streaming from " + TopCard.RightName.Text + Minutes(Json.Num(stream, "since"))
                : "Paused  \u2022  still open on " + TopCard.RightName.Text;
            ResumeButton.Visibility = !streaming && idle && name != null ? Visibility.Visible : Visibility.Collapsed;
            DisconnectButton.Visibility = streaming && idle ? Visibility.Visible : Visibility.Collapsed;
            ApplyButton.Visibility = streaming && idle && changed ? Visibility.Visible : Visibility.Collapsed;
            EndButton.Visibility = busy != "ending" ? Visibility.Visible : Visibility.Collapsed;
            nothingToLose = busy == "starting" || busy == "reconnecting";

            StreamGame tile = tiles.FirstOrDefault(t => t.Name == name);

            openIsTool = name == "Desktop" || tile?.IsTool == true;
            openHost = Json.Str(now, "host");
            changed &= streaming || !idle;   // connecting again uses the new quality anyway

            if (nowArtFor != (tile?.Id ?? 0))
            {
                nowArtFor = tile?.Id ?? 0;
                NowArt.Source = tile?.Art;
            }
        }

        private static string Minutes(double from)
        {
            double minutes = from > 0 ? (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - from) / 60000 : 0;

            return minutes < 1 ? string.Empty : minutes < 60 ? $"  •  {(int)minutes} min" : $"  •  {(int)minutes / 60} h {(int)minutes % 60} min";
        }

        private string starting, openName, openHost;
        private bool openIsTool, nothingToLose;

        private void Play(string name, string on = "")
        {
            starting = name;
            endAsked = DateTime.MinValue;
            HelperLink.Streaming.Send("play", name, on);
        }

        private void Resume_Click(object sender, RoutedEventArgs e) => Play(openName, openHost ?? string.Empty);

        private void Disconnect_Click(object sender, RoutedEventArgs e) => HelperLink.Streaming.Send("disconnect");

        private void End_Click(object sender, RoutedEventArgs e)
        {
            // Nothing to lose on the desktop: what is open there stays open
            if (EndButton.Tag == null && !openIsTool && !nothingToLose)
            {
                AskSure(true);

                return;
            }

            AskSure(false);
            AskEnd();
        }

        private DateTime endAsked = DateTime.MinValue, endSent;
        private double endNote;

        private void AskEnd()
        {
            endAsked = endSent = DateTime.UtcNow;
            endNote = Json.Num(state, "noteId");
            HelperLink.Streaming.Send("end");
        }

        /// <summary>A helper that is just starting throws away what was asked before, so this is asked again until it is seen to happen.</summary>
        private void RepeatEnd()
        {
            if (endAsked == DateTime.MinValue)
            {
                return;
            }

            if (Json.Str(state, "busy") == "ending" || Json.Num(state, "noteId") > endNote || DateTime.UtcNow - endAsked > TimeSpan.FromSeconds(45))
            {
                endAsked = DateTime.MinValue;
            }
            else if (DateTime.UtcNow - endSent > TimeSpan.FromSeconds(3))
            {
                endSent = DateTime.UtcNow;
                HelperLink.Streaming.Send("end");
            }
        }

        private DateTime endAnyUntil;

        private void EndAny_Click(object sender, RoutedEventArgs e)
        {
            if (DateTime.UtcNow > endAnyUntil)
            {
                endAnyUntil = DateTime.UtcNow.AddSeconds(6);
                Note("Ends whatever is open on " + TopCard.RightName.Text + " and gives it its screen back. Press again to do it");

                return;
            }

            endAnyUntil = DateTime.MinValue;
            AskEnd();
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            changed = false;
            HelperLink.Streaming.Send("again");
        }

        /// <summary>Ending closes the game, which can lose progress, so the button asks once more.</summary>
        private void AskSure(bool ask)
        {
            if (ask == (EndButton.Tag != null))
            {
                return;
            }

            EndButton.Tag = ask ? "sure" : null;
            EndButton.Content = ask ? "Saved? End" : "End stream";
            sureUntil = DateTime.UtcNow.AddSeconds(5);
        }

        // ------------------------------------------------------------------ quality

        private void MakeQuality()
        {
            foreach (var (key, title) in new[] { ("size", "Resolution"), ("fps", "Frame rate"), ("kbps", "Bitrate"), ("hdr", "HDR"), ("vrr", "VRR"), ("stats", "Stats") })
            {
                var value = new TextBlock { FontSize = 13, FontWeight = Windows.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Text = "-" };
                var words = new StackPanel { Spacing = 1 };

                words.Children.Add(new TextBlock { Text = title, Style = Palette.Style("Small"), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
                words.Children.Add(value);

                var button = new Button { Content = words, Style = Palette.Style("SecondaryButton"), Background = Palette.Get("Card"), Height = 48, Padding = new Thickness(2, 0, 2, 0), HorizontalAlignment = HorizontalAlignment.Stretch };

                button.Click += (s, e) => Quality_Click(key);
                QualityRow.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(button, QualityRow.Children.Count);
                QualityRow.Children.Add(button);
                qualityTexts[key] = value;
                qualityButtons[key] = button;
                names[key] = title;
            }
        }

        private static string Value(JsonObject quality, string key)
        {
            if (key == "fps" || key == "kbps" || key == "autoKbps")
            {
                double n = Json.Num(quality, key);

                return n < 0 ? "auto" : n > 0 ? n.ToString(CultureInfo.InvariantCulture) : null;
            }

            return Json.Str(quality, key);
        }

        private static string Words(string key, string value)
        {
            switch (key)
            {
                case "size":
                    string height = value?.Split('x').Last();

                    return value == null ? "-" : height == "2160" ? "4K" : height + "p";
                case "kbps":
                    return value == null || value == "auto" ? "-" : Math.Round(double.Parse(value, CultureInfo.InvariantCulture) / 1000) + " Mbps";
                case "fps":
                    return value == null ? "-" : value + " fps";
                default:
                    return value == "on" ? "On" : "Off";
            }
        }

        private void ShowQuality(bool streaming)
        {
            JsonObject chosen = Json.Obj(state, "quality"), own = Json.Obj(state, "own");

            QualityRow.Visibility = Json.Bool(Json.Obj(state, "client"), "found") && link != "none" && link != "unpaired" ? Visibility.Visible : Visibility.Collapsed;

            foreach (string key in qualityTexts.Keys)
            {
                string mine = Value(chosen, key);
                string text = Words(key, mine == "auto" ? Value(state, "autoKbps") : mine ?? Value(own, key));

                // Muted: that is how Moonlight is set, nothing was chosen here
                if (qualityTexts[key].Text != text || qualityTexts[key].Tag as string != mine)
                {
                    qualityTexts[key].Text = text;
                    Windows.UI.Xaml.Automation.AutomationProperties.SetName(qualityButtons[key], names[key] + ", " + text);
                    qualityTexts[key].Tag = mine;
                    qualityTexts[key].Foreground = Palette.Get(mine == null ? "Soft" : "Accent");
                }
            }
        }

        private void Quality_Click(string key)
        {
            JsonObject chosen = Json.Obj(state, "quality"), own = Json.Obj(state, "own"), screen = Json.Obj(state, "screen");
            string now = Value(chosen, key);

            if (state == null)
            {
                return;
            }

            if (key == "hdr" || key == "vrr" || key == "stats")
            {
                SetQuality(key, (now ?? Value(own, key)) == "on" ? "off" : "on");

                return;
            }

            var menu = new MenuFlyout();
            string[] values = key == "size" ? new[] { "1280x720", "1920x1080", "1920x1200", "2560x1440", "3840x2160" }
                : key == "fps" ? new[] { "30", "60", "90", "120" }
                : new[] { "10000", "20000", "30000", "40000", "60000", "80000", "100000", "150000" };
            string fits = key == "kbps" ? null : Value(screen, key);

            if (fits != null && !values.Contains(fits))
            {
                values = values.Concat(new[] { fits }).OrderBy(v => double.Parse(v.Split('x').Last(), CultureInfo.InvariantCulture)).ToArray();
            }

            // Just below the screen's own rate, so every frame stays within what VRR can follow
            string vrrRate = null;

            if (key == "fps" && fits != null && (Value(chosen, "vrr") ?? Value(own, "vrr")) == "on")
            {
                double rate = double.Parse(fits, CultureInfo.InvariantCulture);

                vrrRate = Math.Floor(rate - rate * rate / 3600).ToString(CultureInfo.InvariantCulture);
                values = values.Concat(new[] { vrrRate }).Distinct().OrderBy(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            }

            if (key == "kbps")
            {
                AddChoice(menu, key, "Automatic (" + Words(key, Value(state, "autoKbps")) + ")", "auto", now == "auto");
            }

            AddChoice(menu, key, "As in Moonlight (" + Words(key, Value(own, key)) + ")", null, now == null);
            menu.Items.Add(new MenuFlyoutSeparator());

            foreach (string value in values)
            {
                string text = key == "size" ? value.Replace("x", " × ") : Words(key, value);

                AddChoice(menu, key, text + (value == vrrRate ? "  •  best with VRR" : value == fits ? "  •  this screen" : string.Empty), value, now == value);
            }

            menu.ShowAt(qualityButtons[key]);
        }

        private void AddChoice(MenuFlyout menu, string key, string text, string value, bool isChecked)
        {
            var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = isChecked };

            item.Click += (s, e) => SetQuality(key, value);
            menu.Items.Add(item);
        }

        private void SetQuality(string key, string value)
        {
            HelperLink.Streaming.Send("set", key, value);
            // The stats are switched in the open stream; everything else needs a new connection
            changed |= key != "stats" && Json.Obj(state, "stream") != null;
        }

        // ------------------------------------------------------------------ games

        private void ShowGames(double openId)
        {
            JsonObject[] games = (Json.Arr(state, "games") ?? new JsonArray()).Where(g => g.ValueType == JsonValueType.Object).Select(g => g.GetObject()).ToArray();
            string key = string.Join("|", games.Select(g => Json.Num(g, "id") + Json.Str(g, "name") + Json.Str(g, "art")));
            bool listing = Json.Bool(state, "listing");

            if (key != listKey)
            {
                listKey = key;
                nowArtFor = -1;
                tiles.Clear();
                SetLogo(AddAllLogo, Json.Str(state, "xboxLogo"));

                ImageSource xbox = AddAllLogo.Source;

                // The desktop first: below a long list nobody would find it
                foreach (JsonObject g in games.OrderByDescending(g => Json.Str(g, "name") == "Desktop"))
                {
                    string art = Json.Str(g, "art");

                    string name = Json.Str(g, "name");

                    tiles.Add(new StreamGame
                    {
                        Id = (long)Json.Num(g, "id"),
                        Name = name,
                        Title = name == "Desktop" ? TopCard.RightName.Text + " desktop" : name,
                        IsTool = Json.Bool(g, "tool"),
                        ArtFile = art,
                        Art = name == "Desktop" ? null : Picture(art, 80),
                        XboxLogo = xbox
                    });
                }

                ShowAdded();
            }

            foreach (StreamGame tile in tiles)
            {
                tile.Open = openId != 0 && tile.Id == (long)openId;
            }

            GamesHeader.Visibility = tiles.Count > 0 || listing || link == "online" ? Visibility.Visible : Visibility.Collapsed;
            GamesRing.IsActive = listing;
            GamesRing.Visibility = listing ? Visibility.Visible : Visibility.Collapsed;
            GamesCount.Text = tiles.Count == 0 ? string.Empty : tiles.Count(t => !t.IsTool).ToString();
            RefreshButton.IsEnabled = link == "online" && !listing;

            MissingText.Text = tiles.Count == 0 ? string.Empty : "Game missing? Add it on " + TopCard.RightName.Text + " in " + (Json.Str(Pcs().FirstOrDefault(h => Json.Str(h, "id") == host), "kind") ?? "Sunshine") + " under Applications, and it shows up here";

            string problem = Json.Str(state, "listError");
            string nothing = tiles.Count > 0 ? null
                : listing || link == "online" && problem == null && Json.Num(state, "beat") > 0 && DateTime.UtcNow - since < TimeSpan.FromSeconds(8) ? "Reading the games on " + TopCard.RightName.Text
                : link == "online" ? (problem ?? TopCard.RightName.Text + " offers no games yet") + ". Vibeshine can add your Steam games under Integrations; in Sunshine you add them yourself"
                : link == "offline" ? "The games on " + TopCard.RightName.Text + " show up here once it is on"
                : null;

            Nothing.Visibility = nothing != null ? Visibility.Visible : Visibility.Collapsed;
            NothingText.Text = nothing ?? string.Empty;
        }

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            var game = (StreamGame)((FrameworkElement)sender).DataContext;

            if (Json.Str(state, "busy") != null)
            {
                return;
            }

            if (Json.Obj(state, "stream") != null)
            {
                Note("Something is streaming already. End that stream first", true);

                return;
            }

            // When the PC sleeps, the player wakes it first
            Play(game.Name);
        }

        private async void Keep_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            var game = (StreamGame)button.DataContext;

            if (!game.Added)
            {
                await AddAsync(new List<StreamGame> { game });

                return;
            }

            var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
            var remove = new MenuFlyoutItem { Text = "Remove from Xbox app", Icon = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = "\uE74D" }, IsEnabled = !adding };

            remove.Click += async (s, a) => await RemoveAsync(game);
            menu.Items.Add(remove);
            menu.ShowAt(button);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e) => HelperLink.Streaming.Send("refresh");

        // ------------------------------------------------------------------ covers in the Xbox app

        private async Task ReadAddedAsync()
        {
            try
            {
                added = (await CustomLibraryWriter.GetEntriesAsync()).Where(StreamLink.IsStreamed).ToList();
                ShowAdded();
            }
            catch (Exception ex)
            {
                // No file access yet, or no Xbox app: the setup guide deals with both
                System.Diagnostics.Debug.WriteLine(ex.ToString());
            }
        }

        private List<CustomGameEntry> EntriesOf(StreamGame tile) =>
            added.Where(e => StreamLink.NameOf(e) == tile.Name && string.Equals(StreamLink.PcOf(e), TopCard.RightName.Text, StringComparison.OrdinalIgnoreCase)).ToList();

        private void ShowAdded()
        {
            foreach (StreamGame tile in tiles)
            {
                tile.Added = EntriesOf(tile).Count > 0;
            }

            int left = tiles.Count(t => !t.IsTool && !t.Added), games = tiles.Count(t => !t.IsTool);

            AddAllText.Text = left == games ? "Add all to Xbox app" : "Add " + left + " more to Xbox app";
            AddAllButton.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed;
            AddAllButton.IsEnabled = !adding;
        }

        private async void AddAll_Click(object sender, RoutedEventArgs e)
        {
            List<StreamGame> wanted = tiles.Where(t => !t.IsTool && !t.Added).ToList();
            var text = new TextBlock
            {
                Text = $"Each game gets a cover with a small cloud on it. Press one in the Xbox app and it plays from {TopCard.RightName.Text}.\n\nThe Xbox app restarts once to show them.",
                TextWrapping = TextWrapping.Wrap
            };

            if (wanted.Count > 0 && await HubPage.Current.ShowDialogAsync($"Add {wanted.Count} game{(wanted.Count == 1 ? string.Empty : "s")}", text, "Add", "Cancel") == ContentDialogResult.Primary)
            {
                await AddAsync(wanted);
            }
        }

        private bool CanChangeLibrary()
        {
            if (adding)
            {
                return false;
            }

            if (Json.Obj(state, "stream") != null)
            {
                Note("End the stream first. The Xbox app restarts to show the change, and that would close it", true);

                return false;
            }

            if (!CustomLibraryWriter.IsHelperAvailable || Json.Str(state, "player") == null)
            {
                Note("The widget's helper is not running, so the Xbox app's library cannot be changed", true);

                return false;
            }

            return true;
        }

        private async Task AddAsync(List<StreamGame> wanted)
        {
            if (!CanChangeLibrary())
            {
                return;
            }

            adding = true;
            ShowAdded();

            try
            {
                string player = Json.Str(state, "player"), id = host, pc = TopCard.RightName.Text, key = AppSettings.SteamGridDbApiKey;
                StorageFolder images = await CustomLibraryWriter.GetImagesFolderAsync();
                var entries = new CustomGameEntry[wanted.Count];
                int done = 0;

                Progress($"Finding covers (0 of {wanted.Count})");

                using (SteamGridDbClient client = key == null ? null : new SteamGridDbClient(key))
                using (var gate = new SemaphoreSlim(4))
                {
                    await Task.WhenAll(wanted.Select(async (tile, i) =>
                    {
                        await gate.WaitAsync();

                        try
                        {
                            entries[i] = await StreamLink.CreateEntryAsync(player, id, pc, tile.Name, tile.Title, tile.IsTool, tile.ArtFile, client, images);
                            Progress($"Finding covers ({++done} of {wanted.Count})");
                        }
                        finally
                        {
                            gate.Release();
                        }
                    }));
                }

                Progress("Updating the Xbox app's library");

                List<string> ids = await CustomLibraryWriter.AddEntriesAsync(entries);

                // The Xbox app may save its old copy over ours in the first seconds after it starts
                await Task.Delay(4000);

                int kept = await CustomLibraryWriter.CountEntriesAsync(ids);

                await ReadAddedAsync();
                Finish(kept == ids.Count ? (kept == 1 ? $"{wanted[0].Title} is in the Xbox app now" : $"{kept} games are in the Xbox app now")
                    : $"The Xbox app kept {kept} of {ids.Count} games. Close it completely and add the rest again", kept != ids.Count);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());
                Finish("The games could not be added: " + ex.Message, true);
            }
        }

        private async Task RemoveAsync(StreamGame tile)
        {
            if (!CanChangeLibrary())
            {
                return;
            }

            adding = true;
            ShowAdded();
            Progress("Updating the Xbox app's library");

            try
            {
                await CustomLibraryWriter.RemoveEntriesAsync(EntriesOf(tile).Select(e => e.Id));
                await ReadAddedAsync();
                Finish(tile.Title + (CustomLibraryWriter.LastRemovalWaits ? " is removed. The Xbox app still shows it until it restarts" : " is no longer in the Xbox app"), false);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.ToString());
                Finish("The game could not be removed: " + ex.Message, true);
            }
        }

        // ------------------------------------------------------------------ messages

        private void Progress(string text)
        {
            NoteRing.IsActive = true;
            NoteRing.Visibility = Visibility.Visible;
            NoteText.Foreground = Palette.Get("White");
            NoteText.Text = text;
            NoteBar.Visibility = Visibility.Visible;
        }

        private void Finish(string text, bool problem)
        {
            adding = false;
            ShowAdded();
            Note(text, problem);
        }

        private void Note(string text, bool problem = false)
        {
            if (adding)
            {
                return;
            }

            NoteRing.IsActive = false;
            NoteRing.Visibility = Visibility.Collapsed;
            NoteText.Foreground = Palette.Get(problem ? "Amber" : "White");
            NoteText.Text = text;
            NoteBar.Visibility = Visibility.Visible;
            noteUntil = DateTime.UtcNow.AddSeconds(problem ? 10 : 6);
        }

        private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.GamepadX && RefreshButton.IsEnabled)
            {
                HelperLink.Streaming.Send("refresh");
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.GamepadB && EndButton.Tag != null)
            {
                AskSure(false);
                e.Handled = true;
            }
        }
    }
}
