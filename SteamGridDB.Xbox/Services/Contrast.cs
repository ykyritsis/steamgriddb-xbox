using System;
using System.Collections.Generic;

using Windows.Storage;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>
    /// Clearer colours, for people who need them and for a handheld in the sun: when Windows has a contrast theme on, or
    /// when chosen in Settings. Pages share Theme.xaml's brushes, so changing those changes everything on screen.
    /// </summary>
    public static class Contrast
    {
        private const string setting = "MoreContrast";

        // The normal colours stay in Theme.xaml only: they are read from there the first time
        private static readonly Dictionary<string, Color> clear = new Dictionary<string, Color>
        {
            ["Surface"] = Rgb(0x000000), ["Row"] = Rgb(0x161616), ["RowHover"] = Rgb(0x2A2A2A), ["Card"] = Rgb(0x161616), ["Pill"] = Rgb(0x2A2A2A),
            ["Neutral"] = Rgb(0x3A3A3A), ["Outline"] = Rgb(0xFFFFFF), ["Line"] = Rgb(0xFFFFFF), ["Muted"] = Rgb(0xFFFFFF), ["Soft"] = Rgb(0xFFFFFF),
            ["Accent"] = Rgb(0x8CFF8F), ["AccentFill"] = Rgb(0x0B6A0B), ["AccentRow"] = Rgb(0x0B3D0E), ["Amber"] = Rgb(0xFFD97A), ["AmberFill"] = Rgb(0x6B4A00),
            ["AmberRow"] = Rgb(0x332400), ["Danger"] = Rgb(0x8A1F1F), ["TextControlPlaceholderForeground"] = Rgb(0xFFFFFF),
            ["TextControlPlaceholderForegroundPointerOver"] = Rgb(0xFFFFFF), ["TextControlPlaceholderForegroundFocused"] = Rgb(0xFFFFFF),
            ["TextControlBorderBrush"] = Rgb(0xFFFFFF), ["ComboBoxBorderBrush"] = Rgb(0xFFFFFF)
        };

        // Each opened widget has a UI thread of its own, with brushes of its own
        [ThreadStatic] private static Dictionary<string, Color> normal;

        public static bool IsWanted
        {
            get => ApplicationData.Current.LocalSettings.Values[setting] is bool on && on;
            set
            {
                ApplicationData.Current.LocalSettings.Values[setting] = value;
                Apply();
            }
        }

        public static void Apply()
        {
            try
            {
                bool on = IsWanted || new AccessibilitySettings().HighContrast;

                if (normal == null)
                {
                    // Nothing was changed yet, and nothing has to be
                    if (!on)
                    {
                        return;
                    }

                    normal = new Dictionary<string, Color>();

                    foreach (string key in clear.Keys)
                    {
                        normal[key] = ((SolidColorBrush)Application.Current.Resources[key]).Color;
                    }
                }

                foreach (KeyValuePair<string, Color> color in on ? clear : normal)
                {
                    ((SolidColorBrush)Application.Current.Resources[color.Key]).Color = color.Value;
                }
            }
            catch (Exception ex)
            {
                // Colours are never worth a widget that does not open
                System.Diagnostics.Debug.WriteLine($"Could not change the contrast: {ex.Message}");
            }
        }

        private static Color Rgb(int value) => Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }
}
