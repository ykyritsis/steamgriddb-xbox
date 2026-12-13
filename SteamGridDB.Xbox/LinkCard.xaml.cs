using SteamGridDB.Xbox.Services;

using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;

namespace SteamGridDB.Xbox
{
    /// <summary>How the line between the two sides looks.</summary>
    public enum LinkLook
    {
        /// <summary>Not connected yet, and nothing is wrong.</summary>
        Idle,
        /// <summary>Connected.</summary>
        On,
        /// <summary>Connected, and something is going over it.</summary>
        Flowing,
        /// <summary>On its way: not connected, but being worked on.</summary>
        Trying,
        /// <summary>Something needs the player first.</summary>
        Waiting,
        /// <summary>Not connected.</summary>
        Broken
    }

    /// <summary>The card every tab opens with.</summary>
    public sealed partial class LinkCard : UserControl
    {
        private bool flowing;

        public LinkCard()
        {
            InitializeComponent();
            Show(LinkLook.Idle);
        }

        public UIElement Actions
        {
            get => ActionsSlot.Content as UIElement;
            set => ActionsSlot.Content = value;
        }

        /// <summary>For a tab where the two sides only show something: no hover, and the d-pad passes them by.</summary>
        public void ShowOnly()
        {
            foreach (Button side in new[] { LeftButton, RightButton })
            {
                side.IsHitTestVisible = false;
                side.IsTabStop = false;
            }
        }

        public void SetLeft(string name, string state, string color, ImageSource logo = null, string glyph = null) =>
            Set(LeftButton, LeftName, LeftState, LeftDot, LeftLogo, LeftGlyph, name, state, color, logo, glyph);

        public void SetRight(string name, string state, string color, ImageSource logo = null, string glyph = null) =>
            Set(RightButton, RightName, RightState, RightDot, RightLogo, RightGlyph, name, state, color, logo, glyph);

        private static void Set(Button side, TextBlock nameText, TextBlock stateText, Windows.UI.Xaml.Shapes.Ellipse dot, Image image, FontIcon icon, string name, string state, string color, ImageSource logo, string glyph)
        {
            nameText.Text = name;
            stateText.Text = state;
            dot.Fill = Palette.Get(color);

            if (image.Source != logo)
            {
                image.Source = logo;
            }

            icon.Visibility = logo == null ? Visibility.Visible : Visibility.Collapsed;

            if (glyph != null)
            {
                icon.Glyph = glyph;
            }

            AutomationProperties.SetName(side, name + ", " + state);
        }

        public void Show(LinkLook link)
        {
            bool flow = link == LinkLook.Flowing || link == LinkLook.Trying;

            LinkLine.Fill = Palette.Get(link == LinkLook.On || link == LinkLook.Flowing ? "Accent" : "Outline");
            LinkLine.Opacity = link == LinkLook.Flowing ? 0.35 : 1;
            LinkBreak.Visibility = link == LinkLook.Broken || link == LinkLook.Waiting ? Visibility.Visible : Visibility.Collapsed;
            LinkSign.Glyph = link == LinkLook.Waiting ? "\uE72C" : "\uE711";

            if (flow != flowing)
            {
                flowing = flow;

                var dots = (Storyboard)Resources["Flow"];

                if (flow)
                {
                    dots.Begin();
                }
                else
                {
                    dots.Stop();
                }
            }
        }
    }
}
