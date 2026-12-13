using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using TaskWidget.Agent;

namespace LibraryManager.Stream
{
    /// <summary>
    /// Covers in the Xbox app start a copy of this helper that lives outside the package: the package's own folder has
    /// the version in its name, so a cover pointing there would break with every update.
    /// </summary>
    internal static class Places
    {
        public const string PlayerName = "StreamPlay.exe";

        public static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XboxLibraryManager");
        public static string Player { get { return Path.Combine(Root, PlayerName); } }
        public static string SettingsFile { get { return Path.Combine(Root, "streaming.json"); } }
        public static string SessionFile { get { return Path.Combine(Root, "session.json"); } }      // exists only while a stream we started is open
        public static string AgainFile { get { return Path.Combine(Root, "again"); } }               // asks the player to connect once more

        /// <summary>Puts the current version of the player in place. Left alone while a stream is using the old one.</summary>
        public static void InstallPlayer()
        {
            Directory.CreateDirectory(Root);
            var self = typeof(Places).Assembly.Location;
            if (string.Equals(self, Player, StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                if (File.Exists(Player) && new FileInfo(Player).Length == new FileInfo(self).Length && File.ReadAllBytes(Player).SequenceEqual(File.ReadAllBytes(self))) return;
                File.Copy(self, Player, true);
                Log.Write("player " + typeof(Places).Assembly.GetName().Version.ToString(3) + " in place");
            }
            catch (IOException ex) { Log.Write("player not replaced: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { Log.Write("player not replaced: " + ex.Message); }
        }

        public static Settings Load()
        {
            Settings s = null;
            try { if (File.Exists(SettingsFile)) s = Json.Read<Settings>(File.ReadAllText(SettingsFile)); } catch (IOException) { }
            if (s == null) s = new Settings();
            if (s.Quality == null) s.Quality = new Quality();
            if (s.Macs == null) s.Macs = new Dictionary<string, string>();
            return s;
        }

        public static void Save(Settings s) { Directory.CreateDirectory(Root); Json.Save(SettingsFile, s); }

        /// <summary>The stream a cover or the widget started, or null.</summary>
        public static Session ReadSession()
        {
            try
            {
                if (!File.Exists(SessionFile)) return null;
                using (var f = new FileStream(SessionFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f)) return Json.Read<Session>(r.ReadToEnd());
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
