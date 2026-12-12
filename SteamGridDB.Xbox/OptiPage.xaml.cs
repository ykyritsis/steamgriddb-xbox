using System;
using System.Collections.Generic;
using System.Linq;

using Windows.Data.Json;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;

using SteamGridDB.Xbox.Services;

namespace SteamGridDB.Xbox
{
    /// <summary>
    /// The widget. Tiles for the game in front (borderless, OptiScaler, Lossless Scaling), each showing its state with a
    /// coloured dot, and a library of every game OptiScaler can go into. It shows what the companion reports
    /// (state.json) and sends the player's choices back as requests; all real work happens in the companion.
    /// </summary>
    public sealed partial class OptiPage : Page, IHubPage
    {
        // ------------------------------------------------------------------ colours

        private static SolidColorBrush B(byte r, byte g, byte b, byte a = 0xFF) => new SolidColorBrush(Color.FromArgb(a, r, g, b));
        private readonly SolidColorBrush Green = Palette.Get("Accent"), Orange = Palette.Get("Amber"), Red = B(0xEF, 0x72, 0x72), Grey = B(0x6E, 0x70, 0x76);
        private readonly SolidColorBrush White = Palette.Get("White"), MutedText = Palette.Get("Muted"), Clear = Palette.Get("Clear");
        private readonly SolidColorBrush RowBg = Palette.Get("Row"), CardBg = Palette.Get("Card"), CardOnBg = Palette.Get("AccentRow");

        // ------------------------------------------------------------------ tiles

        /// <summary>One tile: icon, coloured dot, title and current value. Tapping either flips it (toggle tiles) or
        /// opens a dropdown of choices.</summary>
        private sealed class Tile
        {
            public Brush Off, Lit;         // background when off and on
            public Button Button;
            public Ellipse Dot;
            public TextBlock Title, Value, State;
            public FontIcon Glyph;
            public MenuFlyout Menu;
            public List<(string Value, string Text, ToggleMenuFlyoutItem Item)> Choices = new List<(string, string, ToggleMenuFlyoutItem)>();
            public string Current;
            public bool On;
            public bool Visible = true;
            public DateTime HoldUntil;     // after a tap, show the player's choice until the companion catches up

            public bool Held => DateTime.UtcNow < HoldUntil;

            public void SetChoice(string value)
            {
                if (Held) return;
                Current = value;
                var c = Choices.FirstOrDefault(x => string.Equals(x.Value, value, StringComparison.OrdinalIgnoreCase));
                Value.Text = c.Text ?? value ?? "";
                foreach (var x in Choices) x.Item.IsChecked = ReferenceEquals(x.Item, c.Item);
            }

            public void SetOn(bool on, string onText = "On", string offText = "Off")
            {
                if (Held) return;
                On = on;
                Value.Text = on ? onText : offText;
                Button.Background = on ? Lit : Off;
            }

            /// <summary>The light in the corner, and what it means in a word or two.</summary>
            public void SetDot(SolidColorBrush color, string state = "")
            {
                Dot.Visibility = color == null ? Visibility.Collapsed : Visibility.Visible;
                if (color != null) { Dot.Fill = color; State.Foreground = color; }
                State.Text = color == null ? "" : state;
                Windows.UI.Xaml.Automation.AutomationProperties.SetHelpText(Button, (Value.Text + " " + State.Text).Trim());
            }
        }

        /// <summary>Replaces a tile's icon with plain text (matches the Game Bar widgets' look).</summary>
        private static void SetTextGlyph(Tile t, string text)
        {
            // Same element as the icon, drawn in a text font instead of the icon font: no XAML tree changes.
            t.Glyph.FontFamily = new FontFamily("Segoe UI");
            t.Glyph.FontWeight = FontWeights.SemiBold;
            t.Glyph.FontSize = 16;
            t.Glyph.Glyph = text;
        }

        private Tile MakeTile(string glyph, string title, Action onTap = null, (string, string)[] choices = null, Action<string> onPick = null)
        {
            var t = new Tile { Off = CardBg, Lit = CardOnBg };
            t.Glyph = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = glyph, FontSize = 18, Foreground = Green, HorizontalAlignment = HorizontalAlignment.Left };
            t.Dot = new Ellipse { Width = 8, Height = 8, Fill = Grey, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            t.Title = new TextBlock { Text = title, FontSize = 12, Foreground = MutedText, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) };
            t.Value = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = White, TextTrimming = TextTrimming.CharacterEllipsis };
            t.State = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var light = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
            light.Children.Add(t.State);
            light.Children.Add(t.Dot);
            var top = new Grid();
            top.Children.Add(t.Glyph);
            top.Children.Add(light);
            var body = new StackPanel();
            body.Children.Add(top);
            body.Children.Add(t.Title);
            body.Children.Add(t.Value);
            t.Button = new Button
            {
                Style = Palette.Style("Flat"), Content = body, Background = CardBg, Padding = new Thickness(12, 10, 12, 10), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, MinHeight = 78
            };
            SetName(t.Button, title);
            if (choices != null)
            {
                t.Menu = new MenuFlyout();
                foreach (var (value, text) in choices) AddChoice(t, value, text, onPick);
                t.Button.Flyout = t.Menu;
            }
            else if (onTap != null) t.Button.Click += (s, e) => { if (!updating) onTap(); };
            return t;
        }

        /// <summary>A tile whose dropdown items say what each choice does, in plain words.</summary>
        private Tile MakeHintTile(string glyph, string title, (string Value, string Label, string Hint)[] choices, Action<string> onPick)
        {
            var t = MakeTile(glyph, title);
            t.Menu = new MenuFlyout();
            foreach (var c in choices) AddHintChoice(t, c.Value, c.Label, c.Hint, onPick);
            t.Button.Flyout = t.Menu;
            return t;
        }

        private void AddHintChoice(Tile t, string value, string label, string hint, Action<string> onPick)
        {
            var full = label + "  -  " + hint;
            var item = new ToggleMenuFlyoutItem { Text = full, Tag = full };
            item.Click += (s, e) =>
            {
                t.HoldUntil = DateTime.MinValue;
                t.SetChoice(value);
                t.HoldUntil = DateTime.UtcNow.AddSeconds(4);
                onPick?.Invoke(value);
            };
            t.Menu.Items.Insert(t.Choices.Count, item);
            t.Choices.Add((value, label, item));
        }

        /// <summary>Greys out choices that cannot work here and says why in their dropdown line (null = it works).</summary>
        private static void SetSupported(Tile t, Func<string, string> whyNot)
        {
            foreach (var c in t.Choices)
            {
                var why = whyNot(c.Value);
                var text = why == null ? c.Item.Tag as string ?? c.Text : c.Text + "  (" + why + ")";
                if (c.Item.Text != text) c.Item.Text = text;
                c.Item.IsEnabled = why == null;
            }
        }

        private static string LatencyWhyNot(string v, string gpu, string fg)
        {
            if (fg == "xefg") return v == "xell" ? null : "XeSS frame gen always uses XeLL";
            if (v == "game") return null;
            if (gpu == "nvidia") return "NVIDIA cards use the game's own Reflex";
            return v == "antilag2" && gpu != "amd" ? "AMD only" : null;
        }

        private static string MultiWhyNot(string v, string gpu, string fg, int max)
        {
            if (v == "2") return null;
            if (gpu != "intel") return "Intel Arc only";
            if (fg != "xefg") return "XeSS frame gen only";
            return max > 0 && int.Parse(v) > max ? "not on your GPU" : null;
        }

        private static string LatencyName(string v) => v == "antilag2" ? "Anti-Lag 2" : v == "xell" ? "XeLL" : v == "latencyflex" ? "LatencyFlex" : "";

        private void AddChoice(Tile t, string value, string text, Action<string> onPick)
        {
            var item = new ToggleMenuFlyoutItem { Text = text };
            item.Click += (s, e) =>
            {
                t.HoldUntil = DateTime.MinValue;
                t.SetChoice(value);
                t.HoldUntil = DateTime.UtcNow.AddSeconds(4);
                onPick?.Invoke(value);
            };
            t.Menu.Items.Insert(t.Choices.Count, item);
            t.Choices.Add((value, text, item));
        }

        /// <summary>The last line of a tile's dropdown: whether a choice works right away or waits for a restart.</summary>
        private static void AddNote(Tile t, string text)
        {
            t.Menu.Items.Add(new MenuFlyoutSeparator());
            t.Menu.Items.Add(new MenuFlyoutItem { Text = text, IsEnabled = false });
        }

        private static void SetName(UIElement e, string name) => Windows.UI.Xaml.Automation.AutomationProperties.SetName(e, name);

        /// <summary>Lays the visible tiles out two to a row.</summary>
        private static void Arrange(Grid grid, IEnumerable<Tile> tiles)
        {
            if (grid.ColumnDefinitions.Count == 0)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            var all = tiles.ToList();
            var visible = all.Where(t => t.Visible).ToList();
            var rows = Math.Max(1, (visible.Count + 1) / 2);
            grid.Visibility = visible.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            while (grid.RowDefinitions.Count < rows) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            while (grid.RowDefinitions.Count > rows) grid.RowDefinitions.RemoveAt(grid.RowDefinitions.Count - 1);
            foreach (var t in all)
            {
                if (!grid.Children.Contains(t.Button)) grid.Children.Add(t.Button);
                t.Button.Visibility = t.Visible ? Visibility.Visible : Visibility.Collapsed;
            }
            for (var i = 0; i < visible.Count; i++)
            {
                Grid.SetRow(visible[i].Button, i / 2);
                Grid.SetColumn(visible[i].Button, i % 2);
                Grid.SetColumnSpan(visible[i].Button, i % 2 == 0 && i == visible.Count - 1 ? 2 : 1);   // no hole at the end
            }
        }

        // ------------------------------------------------------------------ the widget

        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        private bool updating;                 // true while the UI is filled from state
        private long seenMessageId = -1;
        private DateTime messageUntil = DateTime.MinValue;
        private bool waitingForState = true;
        private bool? showAll;                 // the list or the game, once the player picked one
        private bool active;
        private DateTime rescanned = DateTime.MinValue;
        private bool hasGame;
        private string libraryStamp;

        private readonly Tile borderless, upscaler, frameGen, fgMulti, fgInput, hudFix, stats, install, overlay, latency;
        private readonly Tile lsOn, lsFrameGen, lsTarget, lsScaling, lsSharp, lsFlow, lsFit, lsFps, lsPerf, lsSync, lsCapture;
        private readonly List<Tile> optiTiles, lsTiles;

        public OptiPage()
        {
            InitializeComponent();

            borderless = MakeTile("", "Borderless", onTap: ToggleBorderless);
            upscaler = MakeTile("\uE8A3", "Upscaler", choices: new[]
            {
                ("auto", "Auto"), ("fsr4", "FSR 4.1.2"), ("fsr4lite", "FSR 4.1.2 Lite (INT8)"), ("fsr31", "FSR 3.1.5"), ("fsr2", "FSR 2.3.4"), ("xess", "XeSS")
            }, onPick: v => CompanionLink.Send("set", r => r["upscaler"] = JsonValue.CreateStringValue(v)));
            frameGen = MakeHintTile("", "Frame generation", new[]
            {
                ("off", "Off", "No generated frames."),
                ("fsrfg", "FSR frame gen", "adds about 2x the frames. Works on most GPUs."),
                ("xefg", "XeSS frame gen", "Intel's ML version, about 2x. Works on AMD and NVIDIA too."),
            }, v => CompanionLink.Send("set", r => r["frameGen"] = JsonValue.CreateStringValue(v)));
            fgMulti = MakeHintTile("\uE8EF", "Multiplier", new[]
            {
                ("2", "2x", "one extra frame for every real one. For more on Radeon, use Lossless Scaling."),
                ("3", "3x", "two extra frames."),
                ("4", "4x", "three extra frames."),
            }, v => CompanionLink.Send("set", r => r["fgMulti"] = JsonValue.CreateNumberValue(int.Parse(v))));
            fgInput = MakeHintTile("\uE8AB", "Frame gen input", new[]
            {
                ("upscaler", "OptiFG", "works in any game. Keep HUD fix on."),
                ("dlssg", "Game's DLSS frame gen", "for games that ship DLSS frame gen."),
                ("fsrfg", "Game's FSR 3.1 frame gen", "for games that ship FSR 3.1 frame gen."),
            }, v => CompanionLink.Send("set", r => r["fgInput"] = JsonValue.CreateStringValue(v)));
            hudFix = MakeHintTile("\uE7B3", "HUD ghosting fix", new[]
            {
                ("on", "On", "stops menus and HUD from ghosting in frame gen. Turn off if the game crashes."),
                ("off", "Off", "no fix. HUD may ghost or smear when frame gen is on."),
            }, v => CompanionLink.Send("set", r => r["hudFix"] = JsonValue.CreateStringValue(v)));
            stats = MakeTile("", "Stats overlay", choices: new[] { ("off", "Off"), ("fps", "FPS"), ("simple", "FPS + frame time"), ("detailed", "Detailed"), ("latency", "Detailed + anti-lag timing") },
                onPick: v => CompanionLink.Send("set", r => r["stats"] = JsonValue.CreateStringValue(v)));
            overlay = MakeTile("\uE8E9", "Overlay size", choices: new[] { ("1", "1x"), ("1.5", "1.5x"), ("2", "2x (max)") },
                onPick: v => CompanionLink.Send("set", r => r["overlay"] = JsonValue.CreateStringValue(v)));
            latency = MakeHintTile("\uE916", "Anti-lag", new[]
            {
                ("game", "Game's setting", "follows Reflex in the game's own menu."),
                ("antilag2", "Anti-Lag 2", "AMD's method. Best choice on Radeon."),
                ("xell", "XeLL", "Intel's method. Comes with XeSS frame gen, so that turns on too."),
                ("latencyflex", "LatencyFlex", "works on any card. Try it if the others stutter."),
                ("reflexoff", "Off", "no lag reduction."),
            }, v => CompanionLink.Send("set", r => r["latency"] = JsonValue.CreateStringValue(v)));
            install = MakeTile("", "OptiScaler", onTap: InstallOrRemove);
            SetTextGlyph(install, "OPTI");

            lsOn = MakeTile("", "Lossless Scaling", onTap: ToggleLossless);
            lsFrameGen = MakeTile("", "Multiplier", choices: new[] { ("off", "Off"), ("x2", "2x"), ("x3", "3x"), ("x4", "4x"), ("x5", "5x"), ("x6", "6x"), ("x8", "8x"), ("x10", "10x"), ("adaptive", "Adaptive") },
                onPick: v => SendLs("framegen", v));
            lsTarget = MakeTile("", "Adaptive target", choices: new[] { ("60", "60 fps"), ("90", "90 fps"), ("120", "120 fps"), ("144", "144 fps") },
                onPick: v => SendLs("target", v));
            lsScaling = MakeTile("", "Upscaling", choices: new[]
            {
                ("Off", "Off"), ("LS1", "LS1"), ("FSR", "FSR"), ("NIS", "NIS"), ("SGSR", "SGSR"), ("Integer", "Integer"), ("Nearest", "Nearest"), ("Anime4K", "Anime4K")
            }, onPick: v => SendLs("scaling", v));
            lsSharp = MakeTile("", "Sharpness", choices: Enumerable.Range(0, 11).Select(i => (i.ToString(), i.ToString())).ToArray(), onPick: v => SendLs("sharpness", v));
            lsFlow = MakeTile("", "Flow scale", choices: new[] { ("25", "25%"), ("50", "50%"), ("65", "65%"), ("75", "75%"), ("85", "85%"), ("100", "100%") },
                onPick: v => SendLs("flow", v));
            lsFit = MakeTile("", "Fit", choices: new[] { ("AspectRatio", "Keep shape"), ("Fullscreen", "Fill screen") }, onPick: v => SendLs("fit", v));
            lsFps = MakeTile("", "FPS counter", onTap: () => ToggleLs(lsFps, "fps", "true", "false"));
            lsPerf = MakeTile("", "Performance mode", onTap: () => ToggleLs(lsPerf, "perf", "PERFORMANCE", "BALANCED"));
            lsSync = MakeTile("\uE895", "Sync", choices: new[] { ("OFF", "Off"), ("DEFAULT", "Default"), ("VSYNC1", "V-Sync") }, onPick: v => SendLs("sync", v));
            lsCapture = MakeTile("", "Capture", choices: new[] { ("DXGI", "DXGI"), ("WGC", "WGC") }, onPick: v => SendLs("capture", v));

            foreach (var (tile, when) in new[]
            {
                (upscaler, "Changes right away. Auto: after a game restart"), (frameGen, "On and off right away. Another type: after a game restart"), (fgMulti, "Changes right away"),
                (fgInput, "Changes after a game restart"), (hudFix, "Changes after a game restart"), (latency, "Changes right away. To or from XeLL: after a game restart"),
                (stats, "Changes right away. Also shows the anti-lag method in use"), (overlay, "Changes right away")
            }) AddNote(tile, when);

            optiTiles = new List<Tile> { upscaler, frameGen, fgMulti, fgInput, hudFix, latency, stats, overlay, install };
            lsTiles = new List<Tile> { lsOn, lsFrameGen, lsTarget, lsScaling, lsSharp, lsFlow, lsFit, lsFps, lsPerf, lsSync, lsCapture };
            Arrange(DisplayTiles, new[] { borderless });
            Arrange(OptiTiles, optiTiles);
            Arrange(LsTiles, lsTiles);

            timer.Tick += (s, e) => Refresh();
            KeyDown += Page_KeyDown;
            Unloaded += (s, e) => timer.Stop();
        }

        /// <summary>Called when this tab is opened or left. Games and covers may have changed on the Library tab in the
        /// meantime, so the helper looks again.</summary>
        public void SetActive(bool on)
        {
            active = on;
            if (!on) { timer.Stop(); return; }
            timer.Start();
            Refresh();
            if (DateTime.UtcNow - rescanned > TimeSpan.FromSeconds(20)) Rescan();
        }

        private void Rescan()
        {
            rescanned = DateTime.UtcNow;
            CompanionLink.Send("library");
        }

        // ------------------------------------------------------------------ art

        private readonly Dictionary<string, BitmapImage> images = new Dictionary<string, BitmapImage>();

        private BitmapImage Art(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            if (!images.TryGetValue(file, out var img))
            {
                // Covers are 1024 pixels wide and shown small; the banner is the only big picture
                img = new BitmapImage { DecodePixelWidth = file.Contains("-cover-") ? 120 : 0, DecodePixelType = DecodePixelType.Logical };
                img.UriSource = new Uri("ms-appdata:///local/Companion/art/" + Uri.EscapeDataString(file));
                images[file] = img;
            }
            return img;
        }

        // ------------------------------------------------------------------ state -> UI

        private JsonObject state, game;

        private async void Refresh()
        {
            state = CompanionLink.ReadState();
            await CompanionLink.EnsureRunningAsync(state);
            if (!active) return;
            var alive = CompanionLink.IsAlive(state);
            updating = true;
            try
            {
                ShowMessage();
                GpuText.Text = CompanionLink.Str(state, "gpuName") ?? "";
                if (!alive)
                {
                    GameView.Visibility = Visibility.Collapsed;
                    LibraryView.Visibility = Visibility.Collapsed;
                    Empty(waitingForState ? "Starting..." : "OptiHelper is not running", waitingForState ? "" : "Close and reopen the widget to start it.", false);
                    StyleTabs(showAll ?? false);
                    return;
                }
                waitingForState = false;
                game = CompanionLink.Obj(state, "game");
                hasGame = game != null;
                var count = CompanionLink.Arr(state, "library")?.Count ?? 0;
                AllTab.Content = count > 0 ? "All games (" + count + ")" : "All games";
                // With no game running the list is the useful view, until the player picks one
                var all = showAll ?? !hasGame;
                StyleTabs(all);
                GameView.Visibility = !all && hasGame ? Visibility.Visible : Visibility.Collapsed;
                LibraryView.Visibility = all ? Visibility.Visible : Visibility.Collapsed;
                LsIcon.Source = Art(CompanionLink.Str(state, "losslessIcon"));
                if (all) { EmptyPanel.Visibility = Visibility.Collapsed; ShowLibrary(); }
                else if (hasGame) { EmptyPanel.Visibility = Visibility.Collapsed; ShowGame(); }
                else Empty("No game running", "Start a game and its settings show up here.", true);
            }
            finally { updating = false; }
        }

        private void Empty(string title, string text, bool button)
        {
            EmptyPanel.Visibility = Visibility.Visible;
            EmptyTitle.Text = title;
            EmptyText.Text = text;
            EmptyButton.Visibility = button ? Visibility.Visible : Visibility.Collapsed;
        }

        private bool? styledAll;

        private void StyleTabs(bool all)
        {
            if (styledAll == all) return;
            styledAll = all;
            HubPage.Current?.ShowHints();
            GameTab.Background = Palette.Get(all ? "Clear" : "Pill");
            GameTab.Foreground = Palette.Get(all ? "Muted" : "White");
            AllTab.Background = Palette.Get(all ? "Pill" : "Clear");
            AllTab.Foreground = Palette.Get(all ? "White" : "Muted");
            RescanButton.Visibility = all ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowMessage()
        {
            var id = (long)CompanionLink.Num(state, "messageId");
            var text = CompanionLink.Str(state, "message");
            if (seenMessageId < 0) seenMessageId = id;            // do not replay an old message when the widget opens
            else if (id != seenMessageId && !string.IsNullOrEmpty(text))
            {
                seenMessageId = id;
                MessageText.Text = text;
                messageUntil = DateTime.UtcNow.AddSeconds(8);
            }
            if (DateTime.UtcNow > messageUntil) MessageText.Text = "";
        }

        private void Header(string name, string sub, string art, string icon)
        {
            GameName.Text = name;
            GameSub.Text = sub;
            BannerImage.Source = Art(art);
            BannerShade.Visibility = BannerImage.Source == null ? Visibility.Collapsed : Visibility.Visible;
            var img = Art(icon);
            IconBrush.ImageSource = img;
            IconGlyph.Visibility = img == null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowGame()
        {
            var exe = CompanionLink.Str(game, "exe") ?? "";
            var running = CompanionLink.Bool(game, "running");
            var fps = CompanionLink.Num(game, "liveFps");
            var frameMs = CompanionLink.Num(game, "liveFrameMs");
            var readout = running && CompanionLink.Bool(game, "liveLink") && fps > 0
                ? "  ·  " + Math.Round(fps) + " fps  ·  " + frameMs.ToString("0.0") + " ms"
                  + (CompanionLink.Num(game, "liveLow1Fps") > 0 ? "  ·  1% low " + Math.Round(CompanionLink.Num(game, "liveLow1Fps")) : "") : "";
            Header(CompanionLink.Str(game, "name") ?? "Game", System.IO.Path.GetFileName(exe) + (running ? readout : "  ·  closed"),
                CompanionLink.Str(game, "art") ?? CompanionLink.Str(game, "cover"), CompanionLink.Str(game, "cover") ?? CompanionLink.Str(game, "icon"));

            // ---- Borderless
            var window = CompanionLink.Str(game, "window");
            var note = CompanionLink.Str(game, "borderlessNote");
            borderless.SetOn(CompanionLink.Bool(game, "borderless"));
            borderless.Button.IsEnabled = running;
            if (!string.IsNullOrEmpty(note) && !borderless.Held) borderless.Value.Text = "Can't apply";
            if (!borderless.On) borderless.SetDot(Grey);
            else if (!running) borderless.SetDot(Grey, "Next launch");
            else if (window == "borderless" || window == "fullscreen") borderless.SetDot(Green, "Active");
            else if (!string.IsNullOrEmpty(note)) borderless.SetDot(Red, "Not working");
            else borderless.SetDot(Orange, "Applying");

            ShowFix(running);

            // ---- OptiScaler
            var antiCheat = Names(CompanionLink.Arr(game, "antiCheat"));
            AntiCheatBanner.Visibility = antiCheat.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            AntiCheatText.Text = antiCheat.Count > 0 ? string.Join(", ", antiCheat) + " found: OptiScaler stays out of this game. Borderless and Lossless Scaling are fine." : "";
            var tech = Names(CompanionLink.Arr(game, "tech"));
            TechChips.Children.Clear();
            foreach (var t in tech.Take(5)) TechChips.Children.Add(Chip(t));
            TechChips.Visibility = tech.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var canUpscale = CompanionLink.Bool(game, "canUpscale") && antiCheat.Count == 0;
            var installed = CompanionLink.Bool(game, "installed");
            var pending = CompanionLink.Str(game, "pending") ?? "";
            var live = CompanionLink.Str(game, "live") ?? "";
            var busy = CompanionLink.Str(game, "busy") ?? "";
            var other = CompanionLink.Str(game, "otherOpti");
            var liveLink = CompanionLink.Bool(game, "liveLink");
            var opti = CompanionLink.Obj(state, "optiscaler");
            var phase = CompanionLink.Str(opti, "phase") ?? "";
            var downloading = phase == "downloading" || phase == "unpacking";

            if (CompanionLink.Str(state, "gpu") == "nvidia" && !upscaler.Choices.Any(c => c.Value == "dlss"))
                AddChoice(upscaler, "dlss", "DLSS", v => CompanionLink.Send("set", r => r["upscaler"] = JsonValue.CreateStringValue(v)));
            var up = CompanionLink.Str(game, "upscaler") ?? "auto";
            upscaler.SetChoice(up == "fsr22" ? "fsr2" : up);
            frameGen.SetChoice(CompanionLink.Str(game, "frameGen") ?? "off");
            fgInput.SetChoice(CompanionLink.Str(game, "fgInput") ?? "upscaler");
            hudFix.SetChoice(CompanionLink.Str(game, "hudFix") ?? "on");
            stats.SetChoice(CompanionLink.Str(game, "stats") ?? "off");
            overlay.SetChoice(CompanionLink.Str(game, "overlay") ?? "2");
            var gpuKind = CompanionLink.Str(state, "gpu") ?? "";
            var fgKind = CompanionLink.Str(game, "frameGen") ?? "off";
            var multiMax = (int)CompanionLink.Num(game, "fgMultiMax");
            SetSupported(latency, v => LatencyWhyNot(v, gpuKind, fgKind));
            SetSupported(fgMulti, v => MultiWhyNot(v, gpuKind, fgKind, multiMax));
            var multi = ((int)CompanionLink.Num(game, "fgMulti")).ToString();
            fgMulti.SetChoice(MultiWhyNot(multi, gpuKind, fgKind, multiMax) == null && multi != "0" ? multi : "2");
            latency.SetChoice(CompanionLink.Str(game, "latency") ?? "game");
            // Every tile says where its setting stands: in use, waiting for a restart, or on its way. With the game closed
            // the line above the tiles says it once for all of them.
            var waiting = Names(CompanionLink.Arr(game, "needsRestart"));
            var loaded = installed && running && live != "notloaded";
            foreach (var (t, key) in new[] { (upscaler, "upscaler"), (frameGen, "frameGen"), (fgMulti, "fgMulti"), (fgInput, "fgInput"), (hudFix, "hudFix"), (stats, "stats"), (overlay, "overlay"), (latency, "latency") })
            {
                t.Visible = canUpscale || installed;
                if (!loaded) t.SetDot(null);
                else if (waiting.Contains(key)) t.SetDot(Orange, "Restart game");
                else if (t.Held && live == "applying") t.SetDot(Orange, "Switching");
                else if (t.Current == "off" || t.Current == "reflexoff" || ((t == fgInput || t == hudFix || t == fgMulti) && fgKind == "off") || (t == overlay && stats.Current == "off")) t.SetDot(Grey);
                else t.SetDot(Green, "Active");
            }
            if (loaded && liveLink && !waiting.Contains("upscaler") && CompanionLink.Bool(game, "liveUpscalerPending")) upscaler.SetDot(Orange, "Switching");
            // fakenvapi says which method it is really using, the plugin which overlay is on screen.
            var method = CompanionLink.Str(game, "liveLatency");
            var needsReflex = false;
            if (loaded && method != null && !latency.Held && !waiting.Contains("latency"))
            {
                var chosen = latency.Current;
                if (method == "") { if (chosen != "reflexoff") { latency.SetDot(Orange, "Needs Reflex"); needsReflex = chosen != "game"; if (chosen == "game") latency.SetDot(Grey); } }
                else if (chosen == "game") latency.Value.Text = "Game's setting (" + LatencyName(method) + ")";
                else if (chosen != "reflexoff" && chosen != method) latency.SetDot(Orange, "Using " + LatencyName(method));
            }
            var shownInGame = CompanionLink.Str(game, "liveStats");
            if (loaded && liveLink && shownInGame != null && !stats.Held && !waiting.Contains("stats") && shownInGame != (CompanionLink.Str(game, "stats") ?? "off")) stats.SetDot(Orange, "Changed in game");

            var notes = new List<string>();
            if (installed && running && live == "notloaded") notes.Add("Restart the game once to load OptiScaler. After that, most changes happen while you play.");
            else if (loaded && waiting.Count > 0) notes.Add("Restart the game to use: " + string.Join(", ", optiTiles.Where(x => x.Visible && waiting.Contains(KeyOf(x))).Select(x => x.Title.Text)));
            if (needsReflex) notes.Add("Anti-lag is waiting: turn on Reflex in the game's own settings.");
            RestartBanner.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            RestartText.Text = string.Join("\n", notes);
            frameGen.Visible = (canUpscale || installed) && CompanionLink.Bool(game, "canFrameGen");
            // The input and HUD fix only matter with frame gen, so they follow the frame gen tile.
            fgInput.Visible = frameGen.Visible;
            fgMulti.Visible = frameGen.Visible && fgKind != "off";
            hudFix.Visible = frameGen.Visible;

            install.Visible = (canUpscale || installed) && string.IsNullOrEmpty(other);
            install.Value.Text = downloading ? (phase == "unpacking" ? "Unpacking..." : "Downloading...") : busy == "install" ? "Installing..." : busy == "remove" ? "Removing..." : busy == "repair" ? "Repairing..."
                : pending == "install" ? "Installs on close" : pending == "remove" ? "Removed on close" : installed ? "Remove" : "Install";
            install.Button.IsEnabled = !downloading && busy == "" && pending == "";
            install.SetDot(null);
            DownloadBar.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
            DownloadBar.Value = CompanionLink.Num(opti, "progress");
            Arrange(OptiTiles, optiTiles);

            if (antiCheat.Count > 0) Status(OptiDot, OptiStatus, Red, "Blocked: anti-cheat");
            else if (!string.IsNullOrEmpty(other)) Status(OptiDot, OptiStatus, Red, "Another tool's OptiScaler is here");
            else if (downloading || busy != "") Status(OptiDot, OptiStatus, Orange, downloading ? "Downloading..." : busy == "install" ? "Installing..." : busy == "repair" ? "Repairing..." : "Removing...");
            else if (pending == "install") Status(OptiDot, OptiStatus, Orange, "Installs when the game closes");
            else if (pending == "remove") Status(OptiDot, OptiStatus, Orange, "Comes out when the game closes");
            else if (!installed) Status(OptiDot, OptiStatus, Grey, tech.Count == 0 ? "No DLSS, FSR or XeSS here" : "Not installed");
            else if (CompanionLink.Bool(game, "damaged")) Status(OptiDot, OptiStatus, Red, "Needs repair");
            else if (!running) Status(OptiDot, OptiStatus, Green, "Ready. Starts with the game");
            else if (live == "notloaded") Status(OptiDot, OptiStatus, Orange, "Restart the game once");
            else if (live == "restart") Status(OptiDot, OptiStatus, Orange, "Restart needed");
            else if (live == "applying") Status(OptiDot, OptiStatus, Orange, "Switching...");
            else Status(OptiDot, OptiStatus, Green, "Active");

            // ---- Lossless Scaling
            var ls = CompanionLink.Obj(game, "lossless");
            var lsInstalled = CompanionLink.Bool(ls, "installed");
            var lsBusy = CompanionLink.Bool(ls, "busy");
            lsOn.SetOn(CompanionLink.Bool(ls, "enabled"));
            lsOn.Button.IsEnabled = lsInstalled && !lsBusy;
            var fg = CompanionLink.Str(ls, "frameGen") ?? "x2";
            var scaling = CompanionLink.Str(ls, "scaling") ?? "Off";
            lsFrameGen.SetChoice(fg);
            lsTarget.SetChoice(((int)CompanionLink.Num(ls, "target")).ToString());
            lsScaling.SetChoice(scaling);
            lsSharp.SetChoice(((int)CompanionLink.Num(ls, "sharpness")).ToString());
            lsFlow.SetChoice(((int)CompanionLink.Num(ls, "flow")).ToString());
            if (lsFlow.Value.Text.Length > 0 && !lsFlow.Value.Text.EndsWith("%")) lsFlow.Value.Text += "%";
            lsFit.SetChoice(CompanionLink.Str(ls, "fit") ?? "AspectRatio");
            lsFps.SetOn(CompanionLink.Bool(ls, "fps"));
            lsPerf.SetOn(CompanionLink.Bool(ls, "perf"));
            lsSync.SetChoice(CompanionLink.Str(ls, "sync") ?? "OFF");
            lsCapture.SetChoice(CompanionLink.Str(ls, "capture") ?? "DXGI");
            var shown = lsInstalled && lsOn.On;
            foreach (var t in lsTiles.Skip(1)) { t.Visible = shown; t.Button.IsEnabled = !lsBusy; t.SetDot(null); }
            lsTarget.Visible = shown && (fg == "adaptive" || lsFrameGen.Current == "adaptive");
            lsSharp.Visible = shown && scaling != "Off" && scaling != "Integer" && scaling != "Nearest";
            lsOn.Visible = lsInstalled;
            var lsActive = CompanionLink.Bool(ls, "active");
            lsOn.SetDot(!lsOn.On ? Grey : lsActive ? Green : Orange, !lsOn.On ? "" : lsActive ? "Active" : "Waiting");
            Arrange(LsTiles, lsTiles);

            if (!lsInstalled) Status(LsDot, LsStatus, Red, "Not installed (sold on Steam)");
            else if (lsBusy) Status(LsDot, LsStatus, Orange, "Applying...");
            else if (!lsOn.On) Status(LsDot, LsStatus, Grey, "Off");
            else if (lsActive) Status(LsDot, LsStatus, Green, "Scaling now");
            else if (CompanionLink.Bool(ls, "starting")) Status(LsDot, LsStatus, Orange, "Starting in the tray...");
            else if (!running) Status(LsDot, LsStatus, Orange, "Waiting for the game");
            else if (!CompanionLink.Bool(ls, "running")) Status(LsDot, LsStatus, Red, "Lossless Scaling is not running");
            else Status(LsDot, LsStatus, Orange, "Starts when the game is in front");
        }

        // ---- undo and repair

        private string fixCommand;

        /// <summary>Offers to repair OptiScaler after a game update, or to undo what came just before the game closed.</summary>
        private void ShowFix(bool running)
        {
            var crash = CompanionLink.Obj(game, "crash");
            var blocked = (CompanionLink.Arr(game, "antiCheat")?.Count ?? 0) > 0;
            string text = null, button = null, skip = null;
            fixCommand = null;
            if (CompanionLink.Bool(game, "installed") && CompanionLink.Bool(game, "damaged") && !blocked)
            {
                fixCommand = "repair";
                text = "Some of OptiScaler's files are missing or replaced, usually after a game update. Repair puts them back and keeps your settings." + (running ? " Close the game first." : "");
                button = "Repair";
            }
            else if (crash != null && CompanionLink.Str(crash, "kind") == "settings")
            {
                fixCommand = "putback";
                var changed = Names(CompanionLink.Arr(crash, "changed"));
                text = "The game closed soon after this changed: " + string.Join(", ", optiTiles.Where(t => changed.Contains(KeyOf(t))).Select(t => t.Title.Text)) + ". Go back to the settings that worked?";
                button = "Put back";
                skip = "Keep the new ones";
            }
            else if (crash != null)
            {
                fixCommand = "remove";
                text = "The game closed soon after OptiScaler was added. Take it out again? The game's own files come back.";
                button = "Remove OptiScaler";
                skip = "Leave it in";
            }
            FixBanner.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            if (text == null) return;
            if (FixText.Text != text) FixText.Text = text;
            FixButton.Content = button;
            FixButton.IsEnabled = !running && string.IsNullOrEmpty(CompanionLink.Str(game, "busy"));
            FixSkip.Content = skip;
            FixSkip.Visibility = skip == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Fix_Click(object sender, RoutedEventArgs e)
        {
            if (fixCommand == null) return;
            foreach (var t in optiTiles) t.HoldUntil = DateTime.MinValue;   // show the settings that come back at once
            CompanionLink.Send(fixCommand);
            FixButton.IsEnabled = false;
        }

        private void FixSkip_Click(object sender, RoutedEventArgs e) => CompanionLink.Send("keep");

        // ---- in the widget's frame

        /// <summary>Shows the game that just started instead of the list.</summary>
        public void ShowRunningGame() { showAll = null; Refresh(); }

        public (string Button, string Text)[] Hints => new[] { ("A", "Select"), ("X", styledAll == true ? "This game" : "All games") };

        private void Page_KeyDown(object sender, Windows.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Handled || e.Key != Windows.System.VirtualKey.GamepadX || VisualTreeHelper.GetOpenPopups(Window.Current).Count > 0) return;
            e.Handled = true;
            showAll = styledAll != true;
            libraryStamp = null;
            Refresh();
        }

        private string KeyOf(Tile t) => t == upscaler ? "upscaler" : t == frameGen ? "frameGen" : t == fgMulti ? "fgMulti" : t == fgInput ? "fgInput" : t == hudFix ? "hudFix"
            : t == latency ? "latency" : t == stats ? "stats" : t == overlay ? "overlay" : "";

        private static void Status(Ellipse dot, TextBlock text, SolidColorBrush color, string what) { dot.Fill = color; text.Text = what; }

        private static List<string> Names(JsonArray arr) =>
            arr == null ? new List<string>() : arr.Where(v => v.ValueType == JsonValueType.String).Select(v => v.GetString()).ToList();

        private Border Chip(string text) => new Border
        {
            Background = Palette.Get("AccentRow"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 2, 9, 3),
            Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Green }
        };

        // ------------------------------------------------------------------ library

        private void ShowLibrary()
        {
            var list = CompanionLink.Arr(state, "library");
            var scanning = CompanionLink.Bool(state, "libraryScanning");
            var busyExe = CompanionLink.Str(state, "busyExe") ?? "";
            var stamp = (list?.Stringify() ?? "") + (scanning && (list?.Count ?? 0) == 0) + busyExe;
            if (stamp == libraryStamp) return;      // rebuild only when something changed (keeps focus steady)
            libraryStamp = stamp;
            LibraryList.Children.Clear();
            var count = list?.Count ?? 0;
            LibraryEmpty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LibraryEmpty.Text = scanning ? "Looking for games..." : "No installed games with DLSS, FSR or XeSS found.";
            if (list == null) return;
            foreach (var v in list)
                if (v.ValueType == JsonValueType.Object) LibraryList.Children.Add(LibraryRow(v.GetObject(), busyExe));
        }

        private UIElement LibraryRow(JsonObject g, string busyExe)
        {
            var exe = CompanionLink.Str(g, "exe");
            var name = CompanionLink.Str(g, "name") ?? "";
            var installed = CompanionLink.Bool(g, "installed");
            var ac = Names(CompanionLink.Arr(g, "antiCheat"));
            var other = CompanionLink.Str(g, "other");
            var busy = string.Equals(exe, busyExe, StringComparison.OrdinalIgnoreCase);

            var grid = new Grid { Background = RowBg, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6), ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // The cover the Xbox app shows, as picked on the Library tab; else the game's wide art or icon
            var artBorder = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(8), Background = Palette.Get("Pill") };
            var art = Art(CompanionLink.Str(g, "cover")) ?? Art(CompanionLink.Str(g, "art")) ?? Art(CompanionLink.Str(g, "icon"));
            if (art != null) artBorder.Background = new ImageBrush { ImageSource = art, Stretch = Stretch.UniformToFill };
            grid.Children.Add(artBorder);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = White, TextTrimming = TextTrimming.CharacterEllipsis });
            var canUpscale = CompanionLink.Bool(g, "canUpscale");
            var tech = Names(CompanionLink.Arr(g, "tech")).Where(x => !x.EndsWith("frame gen")).Take(4).ToList();
            var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2, 0, 0) };
            var dot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
            var st = new TextBlock { FontSize = 12, Foreground = MutedText, TextTrimming = TextTrimming.CharacterEllipsis };
            var damaged = installed && CompanionLink.Bool(g, "damaged") && ac.Count == 0;
            if (busy) { dot.Fill = Orange; st.Text = damaged ? "Working..." : installed ? "Removing..." : "Installing..."; }
            else if (ac.Count > 0) { dot.Fill = Red; st.Text = "Anti-cheat: " + ac[0]; }
            else if (!string.IsNullOrEmpty(other)) { dot.Fill = Red; st.Text = "Another tool's OptiScaler"; }
            else if (damaged) { dot.Fill = Orange; st.Text = "Files missing after a game update"; }
            else if (installed) { dot.Fill = Green; st.Text = "OptiScaler on · " + string.Join(" · ", tech); }
            else if (!canUpscale) { dot.Fill = Grey; st.Text = "Borderless and Lossless Scaling only"; }
            else { dot.Fill = Grey; st.Text = string.Join(" · ", tech); }
            statusRow.Children.Add(dot);
            statusRow.Children.Add(st);
            info.Children.Add(statusRow);
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            if (ac.Count == 0 && string.IsNullOrEmpty(other) && (canUpscale || installed))
            {
                var button = new Button
                {
                    Style = Palette.Style(installed && !damaged ? "SecondaryButton" : "GreenButton"), Content = damaged ? "Repair" : installed ? "Remove" : "Install", Height = 32, MinWidth = 78, FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center, IsEnabled = !busy && string.IsNullOrEmpty(busyExe)
                };
                SetName(button, (damaged ? "Repair OptiScaler in " : installed ? "Remove OptiScaler from " : "Install OptiScaler in ") + name);
                button.Click += (s, e) =>
                {
                    CompanionLink.Send(damaged ? "repair" : installed ? "remove" : "install", r => r["exe"] = JsonValue.CreateStringValue(exe));
                    ((Button)s).IsEnabled = false;
                };
                Grid.SetColumn(button, 2);
                grid.Children.Add(button);
            }
            return grid;
        }

        private void GameTab_Click(object sender, RoutedEventArgs e) { showAll = false; Refresh(); }

        private void AllTab_Click(object sender, RoutedEventArgs e) { showAll = true; libraryStamp = null; Refresh(); }

        private void Rescan_Click(object sender, RoutedEventArgs e) { Rescan(); libraryStamp = null; }

        // ------------------------------------------------------------------ UI -> companion

        private void ToggleBorderless()
        {
            var on = !borderless.On;
            borderless.HoldUntil = DateTime.MinValue;
            borderless.SetOn(on);
            borderless.HoldUntil = DateTime.UtcNow.AddSeconds(2.5);
            CompanionLink.Send("borderless", r => r["on"] = JsonValue.CreateBooleanValue(on));
        }

        private void InstallOrRemove()
        {
            if (CompanionLink.Bool(game, "installed")) CompanionLink.Send("remove");
            else
            {
                var up = upscaler.Current ?? "auto";
                var fg = frameGen.Visible ? frameGen.Current ?? "off" : "off";
                var st = stats.Current ?? "off";
                CompanionLink.Send("install", r =>
                {
                    r["upscaler"] = JsonValue.CreateStringValue(up);
                    r["frameGen"] = JsonValue.CreateStringValue(fg);
                    r["stats"] = JsonValue.CreateStringValue(st);
                });
            }
            install.Button.IsEnabled = false;
        }

        private void ToggleLossless()
        {
            var on = !lsOn.On;
            lsOn.HoldUntil = DateTime.MinValue;
            lsOn.SetOn(on);
            lsOn.HoldUntil = DateTime.UtcNow.AddSeconds(4);
            var fg = lsFrameGen.Current ?? "x2";
            CompanionLink.Send("lossless", r =>
            {
                r["on"] = JsonValue.CreateBooleanValue(on);
                if (on) { r["lsKey"] = JsonValue.CreateStringValue("framegen"); r["lsValue"] = JsonValue.CreateStringValue(fg); }
            });
        }

        private void ToggleLs(Tile t, string key, string onValue, string offValue)
        {
            var on = !t.On;
            t.HoldUntil = DateTime.MinValue;
            t.SetOn(on);
            t.HoldUntil = DateTime.UtcNow.AddSeconds(4);
            SendLs(key, on ? onValue : offValue);
        }

        private static void SendLs(string key, string value) => CompanionLink.Send("lsset", r =>
        {
            r["lsKey"] = JsonValue.CreateStringValue(key);
            r["lsValue"] = JsonValue.CreateStringValue(value);
        });
    }
}
