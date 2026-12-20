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
        // With the version: a newer widget may know how to make the Xbox app show them
        private const string coversNotFoundSetting = "CoversNotFound-" + News.Version;
        private const string steamGamesLeftOutSetting = "SteamGamesLeftOut-" + News.Version;

        /// <summary>Steam games the Xbox app read and did not show, because it finds nothing to start in them.</summary>
        public static System.Collections.Generic.List<string> SteamGamesLeftOut
        {
            get => new System.Collections.Generic.List<string>((ApplicationData.Current.LocalSettings.Values[steamGamesLeftOutSetting] as string ?? string.Empty).Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries));
            set => ApplicationData.Current.LocalSettings.Values[steamGamesLeftOutSetting] = string.Join(",", value);
        }

        /// <summary>Whether games of Epic, GOG, Amazon Games, Heroic and Irori are offered too. Experimental.</summary>
        public static bool UseExtraLaunchers
        {
            get => ApplicationData.Current.LocalSettings.Values["ExtraLaunchers"] is bool value && value;
            set => ApplicationData.Current.LocalSettings.Values["ExtraLaunchers"] = value;
        }

        /// <summary>Those that were added or left out, so each is asked about once.</summary>
        public static System.Collections.Generic.List<string> ExtraGamesAnswered
        {
            get => new System.Collections.Generic.List<string>((ApplicationData.Current.LocalSettings.Values["ExtraGamesAnswered"] as string ?? string.Empty).Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries));
            // Windows keeps at most 8 KB here
            set => ApplicationData.Current.LocalSettings.Values["ExtraGamesAnswered"] = string.Join(",", value.GetRange(System.Math.Max(0, value.Count - 400), System.Math.Min(400, value.Count)));
        }

        /// <summary>Added games the player keeps next to a launcher's game of the same name.</summary>
        public static System.Collections.Generic.List<string> KeptDoubles
        {
            get => new System.Collections.Generic.List<string>((ApplicationData.Current.LocalSettings.Values["KeptDoubles"] as string ?? string.Empty).Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries));
            set => ApplicationData.Current.LocalSettings.Values["KeptDoubles"] = string.Join(",", value);
        }

        /// <summary>Games no site has a cover for. Not asked again by Fix until the next version.</summary>
        public static System.Collections.Generic.List<string> CoversNotFound
        {
            get => new System.Collections.Generic.List<string>((ApplicationData.Current.LocalSettings.Values[coversNotFoundSetting] as string ?? string.Empty).Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries));
            // Windows keeps at most 8 KB here
            set => ApplicationData.Current.LocalSettings.Values[coversNotFoundSetting] = string.Join("\n", value.GetRange(System.Math.Max(0, value.Count - 60), System.Math.Min(60, value.Count)));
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

        /// <summary>Whether the player has read what Fix changes.</summary>
        public static bool FixExplained
        {
            get => ApplicationData.Current.LocalSettings.Values["FixExplained"] is bool value && value;
            set => ApplicationData.Current.LocalSettings.Values["FixExplained"] = value;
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
