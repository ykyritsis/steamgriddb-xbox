using System;

using Windows.Storage;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>
    /// User settings persisted in the app's local settings.
    /// </summary>
    public static class AppSettings
    {
        private const string apiKeySetting = "SteamGridDbApiKey";
        private const string lockArtworkSetting = "LockArtwork";
        private const string storeSourcesSetting = "UseStoreSources";
        private const string steamPathSetting = "SteamPath";
        private const string showAppsTabSetting = "ShowAppsTab";

        /// <summary>
        /// Whether the widget last showed the Apps tab rather than the Games tab.
        /// </summary>
        public static bool ShowAppsTab
        {
            get => ApplicationData.Current.LocalSettings.Values[showAppsTabSetting] is bool value && value;
            set => ApplicationData.Current.LocalSettings.Values[showAppsTabSetting] = value;
        }

        /// <summary>
        /// Sort order chosen above the game list (0 name, 1 platform, 2 missing covers first).
        /// </summary>
        public static int LibrarySort
        {
            get => ApplicationData.Current.LocalSettings.Values["LibrarySort"] is int value ? value : 0;
            set => ApplicationData.Current.LocalSettings.Values["LibrarySort"] = value;
        }

        /// <summary>
        /// Steam install folder entered in Settings, or null to look in the default locations.
        /// </summary>
        public static string SteamPath
        {
            get
            {
                string path = ApplicationData.Current.LocalSettings.Values[steamPathSetting] as string;

                return string.IsNullOrWhiteSpace(path) ? null : path.Trim();
            }
            set => ApplicationData.Current.LocalSettings.Values[steamPathSetting] = value?.Trim() ?? string.Empty;
        }

        /// <summary>
        /// SteamGridDB API key entered in the widget settings, falling back to the STEAMGRIDDB_API_KEY environment variable.
        /// </summary>
        public static string SteamGridDbApiKey
        {
            get
            {
                string key = ApplicationData.Current.LocalSettings.Values[apiKeySetting] as string;

                if (string.IsNullOrWhiteSpace(key))
                {
                    key = Environment.GetEnvironmentVariable("STEAMGRIDDB_API_KEY");
                }

                return string.IsNullOrWhiteSpace(key) ? null : key.Trim();
            }
            set => ApplicationData.Current.LocalSettings.Values[apiKeySetting] = value?.Trim() ?? string.Empty;
        }

        /// <summary>
        /// Whether customised artwork is made read-only so the Xbox app cannot overwrite it. On by default.
        /// </summary>
        public static bool LockArtwork
        {
            get => !(ApplicationData.Current.LocalSettings.Values[lockArtworkSetting] is bool value) || value;
            set => ApplicationData.Current.LocalSettings.Values[lockArtworkSetting] = value;
        }

        /// <summary>
        /// Whether covers the Xbox app reset are put back, and games without a cover get one, by themselves. On by default.
        /// </summary>
        public static bool LookAfterCovers
        {
            get => !(ApplicationData.Current.LocalSettings.Values["LookAfterCovers"] is bool value) || value;
            set => ApplicationData.Current.LocalSettings.Values["LookAfterCovers"] = value;
        }

        /// <summary>
        /// Whether Xbox Store, PlayStation Store and IGN artwork is offered alongside SteamGridDB. On by default.
        /// </summary>
        public static bool UseStoreSources
        {
            get => !(ApplicationData.Current.LocalSettings.Values[storeSourcesSetting] is bool value) || value;
            set => ApplicationData.Current.LocalSettings.Values[storeSourcesSetting] = value;
        }
    }
}
