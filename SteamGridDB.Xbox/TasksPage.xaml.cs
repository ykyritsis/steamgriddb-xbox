using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Gaming.XboxGameBar;
using SteamGridDB.Xbox.Services;
using Windows.Data.Json;
using Windows.Foundation;
using Windows.Storage;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Shapes;

namespace SteamGridDB.Xbox
{
    /// <summary>The Task Manager tab.</summary>
    public sealed partial class TasksPage : Page, IHubPage
    {
        private const int BackgroundShown = 25;   // the rest wait behind "Show more"

        private static SolidColorBrush Brush(byte r, byte g, byte b, byte a = 255) { return new SolidColorBrush(Color.FromArgb(a, r, g, b)); }

        private readonly SolidColorBrush green = Palette.Get("Accent"), amber = Palette.Get("Amber");
        private readonly SolidColorBrush white = Brush(255, 255, 255), muted = Brush(0x9A, 0x9C, 0xA1), card = Brush(0x23, 0x24, 0x28), row = Brush(0x1F, 0x20, 0x24);
        private readonly SolidColorBrush selectedRow = Brush(0x35, 0x48, 0x39), clear = Palette.Get("Clear"), tabOn = Brush(0x2C, 0x2D, 0x31);
        private readonly SolidColorBrush endIdle = Brush(0x7A, 0x34, 0x34), endSure = Brush(0xC4, 0x3B, 0x3B);

        private sealed class Item
        {
            public string Key, Name, Exe, Icon, Priority;
            public double Cpu, Gpu, Ram;
            public bool App, System;
        }

        /// <summary>One row on screen. Rows are reused: a row shows whichever app is at its place in the list.</summary>
        private sealed class RowView
        {
            public Button Button;
            public Image Icon;
            public FontIcon NoIcon;
            public TextBlock Name, Cpu, Gpu, Ram;
            public string Key, IconFile, Shown;   // Shown: what the row says now, so only a row that changed is touched
        }

        private sealed class Stat { public TextBlock Value, Detail; public ColumnDefinition Done, Left; public Border Bar; }

        private sealed class Graph
        {
            public string Key;
            public TextBlock Value, Detail;
            public Canvas Canvas;
            public Polyline Line;
            public Polygon Fill;
            public bool AutoScale;
            public double[] Points = new double[0];
        }

        private readonly Stat cpu, gpu, ram, vram;
        private readonly List<Graph> graphs = new List<Graph>();
        private readonly List<RowView> appViews = new List<RowView>(), backgroundViews = new List<RowView>();
        private readonly Dictionary<string, BitmapImage> images = new Dictionary<string, BitmapImage>();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };

        private XboxGameBarWidget widget;
        private JsonObject state;
        private Dictionary<string, Item> items = new Dictionary<string, Item>();
        private List<string> order = new List<string>();      // the list's order: kept still while the player is using it
        private string sort = "cpu", selected, message;
        private DateTime touched = DateTime.MinValue, sureUntil = DateTime.MinValue, messageUntil = DateTime.MinValue, pinged = DateTime.MinValue, watchingSince = DateTime.MaxValue;
        private long lastBeat, lastNote = -1;
        private int apps, processes;
        private bool showAll, sure;   // sure: End task is armed and waits for the second press

        public TasksPage()
        {
            InitializeComponent();
            cpu = MakeStat(0, "CPU");
            gpu = MakeStat(1, "GPU");
            ram = MakeStat(2, "RAM");
            vram = MakeStat(3, "VRAM");
            MakeGraph("cpu", "CPU");
            MakeGraph("gpu", "GPU");
            MakeGraph("ram", "RAM");
            MakeGraph("vram", "VRAM");
            MakeGraph("disk", "Disk");
            MakeGraph("net", "Network", true);

            sort = ApplicationData.Current.LocalSettings.Values["tasks-sort"] as string ?? "cpu";
            var menu = new MenuFlyout();
            foreach (var s in new[] { ("cpu", "CPU usage"), ("gpu", "GPU usage"), ("ram", "RAM usage"), ("name", "Name") })
            {
                var item = new ToggleMenuFlyoutItem { Text = s.Item2, Tag = s.Item1, IsChecked = s.Item1 == sort };
                if (item.IsChecked) SortText.Text = s.Item2;
                item.Click += (o, e) =>
                {
                    sort = s.Item1;
                    ApplicationData.Current.LocalSettings.Values["tasks-sort"] = sort;
                    SortText.Text = s.Item2;
                    foreach (ToggleMenuFlyoutItem other in menu.Items) other.IsChecked = (string)other.Tag == sort;
                    Reorder();
                    Show();
                };
                menu.Items.Add(item);
            }
            Sort.Flyout = menu;

            var priorities = new MenuFlyout();
            foreach (var p in new[] { ("high", "High"), ("above", "Above normal"), ("normal", "Normal"), ("below", "Below normal"), ("idle", "Low") })
            {
                var item = new ToggleMenuFlyoutItem { Text = p.Item2, Tag = p.Item1 };
                item.Click += (o, e) => { if (selected != null) AgentLink.Send("priority", selected, p.Item1); };
                priorities.Items.Add(item);
            }
            priorities.Opening += (o, e) =>
            {
                Item it;
                var now = selected != null && items.TryGetValue(selected, out it) ? it.Priority : null;
                foreach (ToggleMenuFlyoutItem i in priorities.Items) i.IsChecked = (string)i.Tag == now;
            };
            Priority.Flyout = priorities;

            ShowTab(true);
            KeyDown += Page_KeyDown;
            timer.Tick += (s, e) => Tick();
            Unloaded += (s, e) => timer.Stop();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            widget = e.Parameter as XboxGameBarWidget;
        }

        /// <summary>The agent goes quiet when another tab is open: nothing is measured unless someone looks.</summary>
        public void SetActive(bool active)
        {
            if (active) { watchingSince = DateTime.MaxValue; timer.Start(); Tick(); }
            else timer.Stop();
        }

        // ------------------------------------------------------------------ building blocks

        private static TextBlock Text(string text, double size, Brush brush) { return new TextBlock { Text = text, FontSize = size, Foreground = brush, VerticalAlignment = VerticalAlignment.Center }; }

        private Stat MakeStat(int column, string title)
        {
            var s = new Stat { Value = Text("-", 20, white), Done = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) }, Left = new ColumnDefinition { Width = new GridLength(100, GridUnitType.Star) } };
            s.Detail = Text("", 11, muted);
            s.Detail.TextTrimming = TextTrimming.CharacterEllipsis;
            s.Value.FontWeight = FontWeights.SemiBold;
            s.Bar = new Border { Background = green, CornerRadius = new CornerRadius(1.5) };
            var bar = new Grid { Height = 3, Margin = new Thickness(10, 5, 10, 5), CornerRadius = new CornerRadius(1.5), Background = Palette.Get("Neutral") };
            bar.ColumnDefinitions.Add(s.Done);
            bar.ColumnDefinitions.Add(s.Left);
            bar.Children.Add(s.Bar);
            var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var t in new[] { Text(title, 12, muted), s.Value, s.Detail }) { t.HorizontalAlignment = HorizontalAlignment.Center; body.Children.Add(t); }
            body.Children.Insert(2, bar);
            Grid.SetColumn(body, column);
            Stats.Children.Add(body);
            return s;
        }

        private void SetStat(Stat s, double percent)
        {
            s.Value.Foreground = percent >= 90 ? amber : white;
            s.Bar.Background = percent >= 90 ? amber : green;
            s.Value.Text = Math.Round(percent) + "%";
            s.Done.Width = new GridLength(percent, GridUnitType.Star);
            s.Left.Width = new GridLength(100 - percent, GridUnitType.Star);
        }

        private void MakeGraph(string key, string title, bool autoScale = false)
        {
            var g = new Graph
            {
                Key = key, AutoScale = autoScale, Value = Text("", 15, white), Detail = Text("", 12, muted), Canvas = new Canvas { Height = 46 },
                Line = new Polyline { Stroke = green, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round },
                Fill = new Polygon { Fill = new SolidColorBrush(green.Color) { Opacity = 0.16 } }
            };
            g.Value.FontWeight = FontWeights.SemiBold;
            g.Detail.TextTrimming = TextTrimming.CharacterEllipsis;
            g.Canvas.Children.Add(g.Fill);
            g.Canvas.Children.Add(g.Line);
            g.Canvas.SizeChanged += (s, e) => Draw(g);
            var head = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 0, 0, 8) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(Text(title, 14, white));
            Grid.SetColumn(g.Detail, 1);
            head.Children.Add(g.Detail);
            Grid.SetColumn(g.Value, 2);
            head.Children.Add(g.Value);
            var body = new StackPanel();
            body.Children.Add(head);
            body.Children.Add(g.Canvas);
            Graphs.Children.Add(new Border { Background = card, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Child = body });
            graphs.Add(g);
        }

        /// <summary>Newest sample at the right edge; a fresh graph grows in from the right.</summary>
        private static void Draw(Graph g)
        {
            double w = g.Canvas.ActualWidth, h = g.Canvas.ActualHeight;
            if (w <= 0 || g.Points.Length < 2) return;
            var top = g.AutoScale ? Math.Max(g.Points.Max() * 1.15, 1) : 100;
            var line = new PointCollection();
            for (var i = 0; i < g.Points.Length; i++)
                line.Add(new Point(w - (g.Points.Length - 1 - i) * w / 59, h - 1 - Math.Min(1, g.Points[i] / top) * (h - 2)));
            var fill = new PointCollection { new Point(line[0].X, h) };
            foreach (var p in line) fill.Add(p);
            fill.Add(new Point(w, h));
            g.Line.Points = line;
            g.Fill.Points = fill;
        }

        private RowView MakeRow()
        {
            var v = new RowView
            {
                Icon = new Image { Width = 24, Height = 24 }, NoIcon = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = "", FontSize = 16, Foreground = muted },
                Name = Text("", 14, white), Cpu = Text("", 13, muted), Gpu = Text("", 13, muted), Ram = Text("", 13, white)
            };
            v.Name.TextTrimming = TextTrimming.CharacterEllipsis;
            var g = new Grid();
            foreach (var width in new[] { new GridLength(36), new GridLength(1, GridUnitType.Star), new GridLength(54), new GridLength(54), new GridLength(74) })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            v.Icon.HorizontalAlignment = v.NoIcon.HorizontalAlignment = HorizontalAlignment.Left;
            g.Children.Add(v.Icon);
            g.Children.Add(v.NoIcon);
            var column = 1;
            foreach (var t in new[] { v.Name, v.Cpu, v.Gpu, v.Ram })
            {
                if (column > 1) t.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(t, column++);
                g.Children.Add(t);
            }
            v.Button = new Button
            {
                Style = Palette.Style("Flat"), Content = g, Height = 44, Padding = new Thickness(10, 0, 8, 0), Background = row,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            v.Button.Click += (s, e) => Select(v.Key == selected ? null : v.Key);
            v.Button.GotFocus += (s, e) => touched = DateTime.UtcNow;
            return v;
        }

        // ------------------------------------------------------------------ state -> UI

        private async void Tick()
        {
            // Closed or behind a closed Game Bar: let the agent go quiet too.
            if (widget != null && !widget.Visible) { watchingSince = DateTime.MaxValue; return; }
            var now = DateTime.UtcNow;
            if (watchingSince > now) watchingSince = now;
            if (now - pinged > TimeSpan.FromSeconds(1)) { pinged = now; AgentLink.Ping(); }
            var state = AgentLink.ReadState();
            var age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (long)AgentLink.Num(state, "beat");
            var live = age < 5000;
            // A quiet agent wakes by itself on the ping; start one only when it is gone.
            if (!live && (age > 55000 || now - watchingSince > TimeSpan.FromSeconds(3))) await AgentLink.StartAsync();
            LiveDot.Fill = live ? green : muted;
            LiveText.Text = !live || processes == 0 ? "Starting" : apps + (apps == 1 ? " app" : " apps") + "  •  " + processes + " processes";
            if (now > sureUntil && sure) AskSure(false);

            var beat = (long)AgentLink.Num(state, "beat");
            if (live && beat != lastBeat) { lastBeat = beat; Read(state); }
            ShowSummary();
        }

        private void Read(JsonObject s)
        {
            state = s;
            SetStat(cpu, AgentLink.Num(s, "cpu"));
            SetStat(gpu, AgentLink.Num(s, "gpu"));
            SetStat(ram, AgentLink.Num(s, "ram"));
            SetStat(vram, AgentLink.Num(s, "vram"));
            cpu.Detail.Text = AgentLink.Num(s, "ghz").ToString("0.0") + " GHz";
            gpu.Detail.Text = ShortGpu(AgentLink.Str(s, "gpuName") ?? "");
            ram.Detail.Text = Short(AgentLink.Num(s, "ramUsed"), AgentLink.Num(s, "ramTotal"));
            vram.Detail.Text = Short(AgentLink.Num(s, "vramUsed"), AgentLink.Num(s, "vramTotal"));
            if (PerformanceView.Visibility == Visibility.Visible) ReadGraphs(s);   // six times sixty numbers

            apps = (int)AgentLink.Num(s, "apps");
            processes = (int)AgentLink.Num(s, "processes");
            var note = (long)AgentLink.Num(s, "noteId");
            if (lastNote >= 0 && note != lastNote) Say(AgentLink.Str(s, "note"));
            lastNote = note;

            var next = new Dictionary<string, Item>();
            foreach (var v in AgentLink.Arr(s, "rows") ?? new JsonArray())
            {
                var o = v.GetObject();
                var it = new Item
                {
                    Key = AgentLink.Str(o, "k"), Name = AgentLink.Str(o, "n") ?? "", Exe = AgentLink.Str(o, "e") ?? "", Icon = AgentLink.Str(o, "i"), Priority = AgentLink.Str(o, "p"),
                    Cpu = AgentLink.Num(o, "c"), Gpu = AgentLink.Num(o, "g"), Ram = AgentLink.Num(o, "m"), App = AgentLink.Bool(o, "a"), System = AgentLink.Bool(o, "s")
                };
                if (it.Key != null) next[it.Key] = it;
            }
            items = next;
            if (selected != null && !items.ContainsKey(selected)) Select(null);
            // Hold the order while someone is reading or moving through the list, so a row never moves from under them.
            if (DateTime.UtcNow - touched > TimeSpan.FromSeconds(5)) Reorder();
            else
            {
                var known = new HashSet<string>(order);
                order = order.Where(items.ContainsKey).Concat(items.Keys.Where(k => !known.Contains(k))).ToList();
            }
            if (ProcessesView.Visibility == Visibility.Visible) Show();
        }

        private void ReadGraphs(JsonObject s)
        {
            var history = AgentLink.Obj(s, "history");
            foreach (var g in graphs)
            {
                var a = AgentLink.Arr(history, g.Key);
                if (a != null) g.Points = a.Select(x => x.GetNumber()).ToArray();
                var pct = Math.Round(AgentLink.Num(s, g.Key)) + "%";
                switch (g.Key)
                {
                    case "cpu": g.Value.Text = pct; g.Detail.Text = AgentLink.Num(s, "ghz").ToString("0.0") + " GHz  ·  " + AgentLink.Str(s, "cpuName"); break;
                    case "gpu": g.Value.Text = pct; g.Detail.Text = AgentLink.Str(s, "gpuName") ?? ""; break;
                    case "ram": g.Value.Text = pct; g.Detail.Text = Of(AgentLink.Num(s, "ramUsed"), AgentLink.Num(s, "ramTotal")); break;
                    case "vram": g.Value.Text = pct; g.Detail.Text = Of(AgentLink.Num(s, "vramUsed"), AgentLink.Num(s, "vramTotal")); break;
                    case "disk": g.Value.Text = pct; g.Detail.Text = (AgentLink.Num(s, "diskBps") / 1048576).ToString("0.0") + " MB/s"; break;
                    case "net": g.Value.Text = (AgentLink.Num(s, "net") * 8 / 1000000).ToString("0.0") + " Mbps"; break;
                }
                Draw(g);
            }
        }

        /// <summary>"11.5 / 32 GB": short enough for a tile on a narrow widget.</summary>
        private static string Short(double usedMb, double totalMb) { return totalMb <= 0 ? "" : (usedMb / 1024).ToString("0.0") + " / " + Math.Round(totalMb / 1024) + " GB"; }

        internal static string ShortGpu(string name)
        {
            foreach (var maker in new[] { "AMD", "Radeon", "NVIDIA", "GeForce", "Intel(R)", "Intel", "Arc(TM)", "(TM)", "(R)", "Graphics" }) name = name.Replace(maker, "");
            return name.Trim();
        }

        private static string Of(double usedMb, double totalMb) { return (usedMb / 1024).ToString("0.0") + " of " + (totalMb / 1024).ToString("0.0") + " GB"; }

        private void Reorder()
        {
            IEnumerable<Item> sorted;
            switch (sort)
            {
                case "gpu": sorted = items.Values.OrderByDescending(i => i.Gpu).ThenByDescending(i => i.Cpu).ThenByDescending(i => i.Ram); break;
                case "ram": sorted = items.Values.OrderByDescending(i => i.Ram); break;
                case "name": sorted = items.Values.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase); break;
                default: sorted = items.Values.OrderByDescending(i => i.Cpu).ThenByDescending(i => i.Gpu).ThenByDescending(i => i.Ram); break;
            }
            order = sorted.Select(i => i.Key).ToList();
        }

        private void Show()
        {
            var focused = FocusManager.GetFocusedElement() as Button;
            var focusedKey = appViews.Concat(backgroundViews).FirstOrDefault(v => v.Button == focused && v.Button.Visibility == Visibility.Visible)?.Key;

            var find = Search.Text.Trim();
            var all = order.Select(k => items[k])
                .Where(i => find == "" || i.Name.IndexOf(find, StringComparison.CurrentCultureIgnoreCase) >= 0 || i.Exe.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var background = all.Where(i => !i.App).ToList();
            var hidden = 0;
            if (find == "" && !showAll && background.Count > BackgroundShown)
            {
                // A selected program stays in sight even when it drops down the list.
                var shown = background.Take(BackgroundShown).Concat(background.Skip(BackgroundShown).Where(i => i.Key == selected)).ToList();
                hidden = background.Count - shown.Count;
                background = shown;
            }
            Fill(AppRows, appViews, all.Where(i => i.App).ToList());
            Fill(BackgroundRows, backgroundViews, background);
            BackgroundTitle.Visibility = background.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            BackgroundTitle.Margin = new Thickness(0, all.Count > background.Count + hidden ? 14 : 2, 0, 6);   // no gap when it comes first
            More.Visibility = hidden > 0 || (showAll && find == "") ? Visibility.Visible : Visibility.Collapsed;
            More.Content = hidden > 0 ? "Show " + hidden + " more" : "Show fewer";
            Nothing.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Nothing.Text = find == "" ? "Reading processes..." : "Nothing called “" + find + "” is running";

            // The focus belongs to an app, not to a place in the list: follow it when the order changed.
            if (focusedKey != null)
            {
                var view = appViews.Concat(backgroundViews).FirstOrDefault(v => v.Key == focusedKey && v.Button.Visibility == Visibility.Visible);
                if (view != null && view.Button != focused)
                {
                    var was = touched;
                    view.Button.Focus(focused.FocusState == FocusState.Unfocused ? FocusState.Programmatic : focused.FocusState);
                    touched = was;
                }
            }
        }

        private void Fill(StackPanel panel, List<RowView> views, List<Item> list)
        {
            while (views.Count < list.Count)
            {
                var v = MakeRow();
                views.Add(v);
                panel.Children.Add(v.Button);
            }
            for (var i = 0; i < views.Count; i++)
            {
                var v = views[i];
                if (i >= list.Count) { if (v.Key != null) v.Button.Visibility = Visibility.Collapsed; v.Key = v.Shown = null; continue; }
                var it = list[i];
                string cpuText = it.Cpu < 10 && it.Cpu > 0 ? it.Cpu.ToString("0.0") + "%" : Math.Round(it.Cpu) + "%", gpuText = Math.Round(it.Gpu) + "%";
                var ramText = it.Ram >= 1000 ? (it.Ram / 1024).ToString("0.0") + " GB" : Math.Round(it.Ram) + " MB";
                var says = string.Join("|", it.Key, it.Name, it.Icon, cpuText, gpuText, ramText, it.Key == selected);
                if (v.Shown == says) continue;
                v.Shown = says;
                v.Button.Visibility = Visibility.Visible;
                v.Key = it.Key;
                v.Name.Text = it.Name;
                v.Cpu.Text = cpuText;
                v.Gpu.Text = gpuText;
                v.Ram.Text = ramText;
                v.Cpu.Foreground = it.Cpu >= 10 ? green : muted;
                v.Gpu.Foreground = it.Gpu >= 10 ? green : muted;
                v.Button.Background = it.Key == selected ? selectedRow : row;
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(v.Button, it.Name + ", CPU " + v.Cpu.Text + ", GPU " + v.Gpu.Text + ", RAM " + v.Ram.Text);
                if (v.IconFile != it.Icon || v.Icon.Source == null)
                {
                    v.IconFile = it.Icon;
                    v.Icon.Source = Picture(it.Icon);
                    v.NoIcon.Visibility = it.Icon == null ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }

        private BitmapImage Picture(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            BitmapImage img;
            if (!images.TryGetValue(file, out img))
                images[file] = img = new BitmapImage(new Uri("ms-appdata:///local/Agent/icons/" + file)) { DecodePixelWidth = 40 };
            return img;
        }

        // ------------------------------------------------------------------ actions

        private void Select(string key)
        {
            selected = key;
            touched = DateTime.UtcNow;
            AskSure(false);
            foreach (var v in appViews.Concat(backgroundViews)) { v.Button.Background = v.Key != null && v.Key == selected ? selectedRow : row; v.Shown = null; }
            Item it = null;
            var can = key != null && items.TryGetValue(key, out it) && !it.System;
            Priority.Visibility = EndTask.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
            message = it != null && it.System ? it.Name + " is part of Windows" : null;
            messageUntil = DateTime.MaxValue;
            ShowSummary();
        }

        private void EndTask_Click(object sender, RoutedEventArgs e)
        {
            Item it;
            if (selected == null || !items.TryGetValue(selected, out it)) return;
            if (!sure) { AskSure(true); ShowSummary(); return; }
            AskSure(false);
            AgentLink.Send("end", selected);
            Say("Ending " + it.Name + "...");
        }

        /// <summary>Ending an app loses unsaved work, so the first press only arms the button for a few seconds.</summary>
        private void AskSure(bool ask)
        {
            sure = ask;
            EndTask.Content = ask ? "Confirm" : "End task";
            EndTask.Background = ask ? endSure : endIdle;
            sureUntil = ask ? DateTime.UtcNow.AddSeconds(4) : DateTime.MinValue;
        }

        private void Say(string text)
        {
            message = text;
            messageUntil = DateTime.UtcNow.AddSeconds(5);
            ShowSummary();
        }

        public (string Button, string Text)[] Hints { get; } = { ("A", "Select"), ("B", "Back") };

        private void ShowSummary()
        {
            Item it;
            items.TryGetValue(selected ?? "", out it);
            var text = sure && it != null ? "Unsaved work in " + it.Name + " will be lost" : message != null && DateTime.UtcNow < messageUntil ? message : it?.Name;
            Summary.Text = text ?? "";
            NoteBar.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.GamepadB && e.Key != VirtualKey.Escape) return;
            // B steps back one thing at a time; with nothing left to undo, Game Bar gets it.
            if (sure) AskSure(false);
            else if (selected != null) Select(null);
            else if (Search.Text != "") Search.Text = "";
            else return;
            ShowSummary();
            e.Handled = true;
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e) { if (items.Count > 0) Show(); }
        private void List_Touched(object sender, PointerRoutedEventArgs e) { touched = DateTime.UtcNow; }
        private void More_Click(object sender, RoutedEventArgs e) { showAll = !showAll; Show(); }
        private void ProcessesTab_Click(object sender, RoutedEventArgs e) { ShowTab(true); }
        private void PerformanceTab_Click(object sender, RoutedEventArgs e) { ShowTab(false); }

        private void ShowTab(bool list)
        {
            ProcessesView.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
            PerformanceView.Visibility = list ? Visibility.Collapsed : Visibility.Visible;
            ProcessesTab.Background = list ? tabOn : clear;
            PerformanceTab.Background = list ? clear : tabOn;
            ProcessesTab.Foreground = list ? white : muted;
            PerformanceTab.Foreground = list ? muted : white;
            if (state == null) return;
            if (list) Show(); else ReadGraphs(state);
        }
    }
}
