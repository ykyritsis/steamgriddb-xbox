using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Windows.Data.Json;
using Windows.Security.ExchangeActiveSyncProvisioning;
using Windows.Storage;
using Windows.System.Profile;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>
    /// Puts the widget's logs in one zip in the Downloads folder for a problem report. The SteamGridDB key and the
    /// Windows user name are taken out of every file.
    /// </summary>
    public static class ProblemReport
    {
        private const int maxLogCharacters = 400 * 1024;

        // Folders and files in the widget's storage that say something about a problem. Covers and caches do not.
        private static readonly string[] logs =
        {
            "crash-log.txt", @"Companion\companion.log", @"Companion\companion.log.1", @"Companion\state.json", @"Companion\settings.json",
            @"Agent\agent.log", @"Streaming\streaming.log", @"Controllers\controllers.log", @"XboxLibraryHelper\result.txt", @"Steam\steam.log", "covers.json"
        };

        public static async Task<StorageFile> CreateAsync()
        {
            string root = ApplicationData.Current.LocalFolder.Path;
            Dictionary<string, string> texts = new Dictionary<string, string> { ["about.txt"] = About() };
            List<string> files = logs.Select(l => Path.Combine(root, l)).ToList();
            string installs = Path.Combine(root, @"Companion\optiscaler\installs");

            if (Directory.Exists(installs))
            {
                files.AddRange(Directory.GetFiles(installs, "*.json"));
            }

            foreach (string path in files.Where(File.Exists))
            {
                try
                {
                    using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (StreamReader reader = new StreamReader(stream))
                    {
                        string text = await reader.ReadToEndAsync();

                        texts[path.Substring(root.Length + 1).Replace('\\', '/')] = text.Length > maxLogCharacters ? text.Substring(text.Length - maxLogCharacters) : text;
                    }
                }
                catch (Exception ex)
                {
                    texts[Path.GetFileName(path) + ".error.txt"] = ex.Message;
                }
            }

            StorageFile file = await DownloadsFolder.CreateFileAsync($"Xbox Library Manager report {DateTime.Now:yyyy-MM-dd HHmm}.zip", CreationCollisionOption.GenerateUniqueName);

            using (Stream output = await file.OpenStreamForWriteAsync())
            using (ZipArchive zip = new ZipArchive(output, ZipArchiveMode.Create))
            {
                foreach (KeyValuePair<string, string> text in texts)
                {
                    using (StreamWriter writer = new StreamWriter(zip.CreateEntry(text.Key).Open(), new UTF8Encoding(false)))
                    {
                        writer.Write(Clean(text.Value));
                    }
                }
            }

            return file;
        }

        /// <summary>The page for a new report, with the facts every report needs filled in.</summary>
        public static Uri PageLink()
        {
            JsonObject state = CompanionLink.ReadState();
            string body = "**What happened?**\n\n\n**What did you expect?**\n\n\n**Report file**\nDrag the zip from your Downloads folder in here.\n\n---\n" +
                $"Version {UpdateService.CurrentVersion.ToString(3)} · Windows {WindowsVersion()} · {Device()} · {Json.Str(state, "gpuName") ?? "graphics card unknown"}";

            return new Uri("https://github.com/ykyritsis/steamgriddb-xbox/issues/new?body=" + Uri.EscapeDataString(body));
        }

        private static string About()
        {
            JsonObject state = CompanionLink.ReadState();
            JsonObject opti = Json.Obj(state, "optiscaler");
            StringBuilder text = new StringBuilder();

            text.AppendLine($"Xbox Library Manager {UpdateService.CurrentVersion}");
            text.AppendLine($"Made {DateTimeOffset.Now:yyyy-MM-dd HH:mm zzz}");
            text.AppendLine($"Windows {WindowsVersion()}, {AnalyticsInfo.DeviceForm}");
            text.AppendLine($"Device: {Device()}");
            text.AppendLine($"Graphics card: {Json.Str(state, "gpuName") ?? "unknown"}");
            text.AppendLine($"OptiHelper's helper: {(state == null ? "never used" : (CompanionLink.IsAlive(state) ? "running " : "not running ") + Json.Str(state, "version"))}");
            text.AppendLine($"OptiScaler: downloaded {Json.Str(opti, "cached") ?? "none"}, newest {Json.Str(opti, "latest") ?? "unknown"}");
            text.AppendLine($"SteamGridDB key: {(AppSettings.SteamGridDbApiKey == null ? "no" : "yes")}");
            text.AppendLine($"Protect covers: {AppSettings.LockArtwork}, look after covers: {AppSettings.LookAfterCovers}, store covers: {AppSettings.UseStoreSources}, other launchers: {AppSettings.UseExtraLaunchers}");
            text.AppendLine($"Other launchers' games: {OtherLaunchers()}");

            return text.ToString();
        }

        /// <summary>How many installed games the widget finds per launcher, so a launcher it can't read shows.</summary>
        private static string OtherLaunchers()
        {
            if (!AppSettings.UseExtraLaunchers)
            {
                return "not looked for";
            }

            try
            {
                List<LibraryManager.ScannedGame> games = LibraryManager.ExtraLaunchers.Read(LibraryManager.RecompLauncherLibrary.UserProfile,
                    Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path);

                return games.Count == 0 ? "none found" : string.Join(", ", games.GroupBy(g => g.Key.Substring(0, g.Key.IndexOf(':') + 1) + g.Source)
                    .Select(g => $"{g.Key} {g.Count()}"));
            }
            catch (Exception ex)
            {
                return "could not be read: " + ex.Message;
            }
        }

        private static string WindowsVersion()
        {
            ulong version = ulong.TryParse(AnalyticsInfo.VersionInfo.DeviceFamilyVersion, out ulong value) ? value : 0;

            return $"10.0.{(version >> 16) & 0xFFFF}.{version & 0xFFFF}";
        }

        private static string Device()
        {
            EasClientDeviceInformation device = new EasClientDeviceInformation();

            return $"{device.SystemManufacturer} {device.SystemProductName}".Trim();
        }

        /// <summary>Takes out the key, the Windows user name (it is part of most paths) and e-mail addresses.</summary>
        internal static string Clean(string text)
        {
            string key = AppSettings.SteamGridDbApiKey;

            if (!string.IsNullOrEmpty(key))
            {
                text = text.Replace(key, "[key]");
            }

            string user = Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\'));

            if (!string.IsNullOrEmpty(user))
            {
                text = Regex.Replace(text, $@"(?<![A-Za-z0-9]){Regex.Escape(user)}(?![A-Za-z0-9])", "[user]", RegexOptions.IgnoreCase);
            }

            return Regex.Replace(text, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", "[e-mail]");
        }
    }
}
