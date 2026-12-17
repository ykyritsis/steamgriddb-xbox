using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;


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

        private static string OpenFile { get { return Path.Combine(Root, "open.json"); } }           // what was left open on a PC

        /// <summary>
        /// What is open on a PC, from its start until it is ended. Vibeshine only tells devices that sign in, which is Moonlight's
        /// business, so it cannot simply be asked: to anyone else it says that nothing is open.
        /// </summary>
        public static Session Open
        {
            get
            {
                var s = Json.Load<Session>(OpenFile);
                return s == null || s.Host == null || Json.Now() - s.Since > TimeSpan.FromHours(12).TotalMilliseconds ? null : s;
            }
            set
            {
                try { if (value == null) File.Delete(OpenFile); else Json.Save(OpenFile, value); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Write("open.json: " + ex.Message); }
            }
        }

        private static string EndFile { get { return Path.Combine(Root, "end"); } }

        /// <summary>The PC that still has to be told to end its stream, because it did not answer when the player asked. Kept until it has, or something new is started.</summary>
        public static string EndLater
        {
            get { try { return File.Exists(EndFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(EndFile) < TimeSpan.FromHours(12) ? File.ReadAllText(EndFile) : null; } catch (IOException) { return null; } }
            set
            {
                try { if (value == null) File.Delete(EndFile); else File.WriteAllText(EndFile, value); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Write("end: " + ex.Message); }
            }
        }

        public static DateTime EndAsked { get { return File.GetLastWriteTimeUtc(EndFile); } }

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
            var s = Json.Load<Settings>(SettingsFile) ?? new Settings();
            if (s.Quality == null) s.Quality = new Quality();
            if (s.Macs == null) s.Macs = new Dictionary<string, string>();
            return s;
        }

        public static void Save(Settings s) { Json.Save(SettingsFile, s); }

        /// <summary>The stream a cover or the widget started, or null.</summary>
        public static Session ReadSession() { return Json.Load<Session>(SessionFile); }
    }
}
