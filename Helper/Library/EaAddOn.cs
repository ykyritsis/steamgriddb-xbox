using System;
using System.IO;

using Microsoft.Win32;

namespace LibraryManager
{
    /// <summary>
    /// EA's part of the Xbox app has two switches: "Connect to EA app" and "Connect at startup". With only the first on, the
    /// Xbox app starts without EA's games and gets them once something asks for EA, such as the page of an EA game.
    /// </summary>
    internal static class EaAddOn
    {
        private const string Connected = @"SOFTWARE\Microsoft\Xbox\GamingApp\Extensions\Data\XPFC0VB7MLFWLC", AtStart = "GameCatalogExtensionAutoStart-EA";

        /// <summary>Connected, but only once something asks for it. False when that cannot be told.</summary>
        public static bool IsLate()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Connected))
                {
                    // 0 is connected, 1 is not
                    if (!(key?.GetValue("State") is int) || (int)key.GetValue("State") != 0) return false;
                }
                var values = Settings();
                object on;
                return !values.TryGetValue(AtStart, out on) || !(on is bool) || !(bool)on;
            }
            catch (Exception ex) { Log.Write("EA: " + ex.Message); return false; }   // Windows' own errors have no common type
        }

        /// <summary>The same as pressing "Connect at startup" in the Xbox app. While it is closed, or it would not notice.</summary>
        public static bool ConnectAtStart()
        {
            try { Settings()[AtStart] = true; return true; }
            catch (Exception ex) { Log.Write("EA: " + ex.Message); return false; }
        }

        private static System.Collections.Generic.IDictionary<string, object> Settings()
        {
            var type = Type.GetType("Windows.Management.Core.ApplicationDataManager, Windows.Management.Core, ContentType=WindowsRuntime", true);
            object data = type.GetMethod("CreateForPackageFamily").Invoke(null, new object[] { "Microsoft.GamingApp_8wekyb3d8bbwe" });
            object local = data.GetType().GetProperty("LocalSettings").GetValue(data);
            return (System.Collections.Generic.IDictionary<string, object>)local.GetType().GetProperty("Values").GetValue(local);
        }

        /// <summary>For the widget, which cannot see either of the two itself.</summary>
        public static void Report(string folder)
        {
            try { File.WriteAllText(Path.Combine(folder, "ea.txt"), IsLate() ? "late" : "ok"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
