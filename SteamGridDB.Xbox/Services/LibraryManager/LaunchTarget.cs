using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// Turns the file a game starts with into what the Xbox app stores (a program and its arguments), and back.
    /// The Xbox app starts programs, so scripts go through cmd.exe and links through explorer.exe.
    /// </summary>
    public static class LaunchTarget
    {
        private const string commandPrompt = @"C:\Windows\System32\cmd.exe";

        // Opens links of other launchers (heroic://..., com.epicgames.launcher://...)
        public const string LinkOpener = @"C:\Windows\explorer.exe";


        /// <summary>
        /// Fills in the entry's program, folder and arguments.
        /// </summary>
        /// <returns>False when the file cannot be used (a shortcut without a usable link).</returns>
        public static bool Apply(CustomGameEntry entry, string path, string arguments = "")
        {
            string program = path;

            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".bat":
                case ".cmd":
                    // Scripts expect to run in their own folder; the outer quotes are removed by cmd itself
                    program = commandPrompt;
                    arguments = $"/d /c \"cd /d \"{Path.GetDirectoryName(path)}\" && \"{path}\"{(string.IsNullOrEmpty(arguments) ? string.Empty : " " + arguments)}\"";
                    break;
                case ".url":
                    string link = ReadLink(NativeFiles.ReadText(path));

                    if (link == null)
                    {
                        return false;
                    }

                    ScannedGame shortcut = GameFolderScanner.ReadShortcut(path, "URL=" + link);
                    program = shortcut?.LauncherPath ?? LinkOpener;
                    arguments = shortcut?.LauncherArguments ?? $"\"{link}\"";
                    break;
            }

            entry.InstallLocation = Path.GetDirectoryName(program).TrimEnd('\\') + "\\";
            entry.ExecutableName = Path.GetFileName(program);
            entry.ExecutableCommandArgs = arguments ?? string.Empty;

            return true;
        }

        /// <summary>
        /// The link in an internet shortcut; null when there is none, or when it does not open a game or page.
        /// </summary>
        public static string ReadLink(string content)
        {
            string link = Regex.Match(content ?? string.Empty, @"^\s*URL\s*=\s*(\S+)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline).Groups[1].Value;

            return link.Length > 0 && !link.Contains("\"") && Uri.TryCreate(link, UriKind.Absolute, out Uri uri) &&
                   !Regex.IsMatch(uri.Scheme, "^(file|ftp|shell|mailto|javascript|data|search|search-ms|ms-.*)$", RegexOptions.IgnoreCase) ? link : null;
        }

        /// <summary>
        /// The program or script an entry starts. Null when it only opens a link in a launcher.
        /// </summary>
        public static string GetFile(CustomGameEntry entry)
        {
            string arguments = entry.ExecutableCommandArgs ?? string.Empty;

            if (string.Equals(entry.ExecutableName, "cmd.exe", StringComparison.OrdinalIgnoreCase))
            {
                Match script = Regex.Match(arguments, "&& \"([^\"]+\\.(?:bat|cmd))\"", RegexOptions.IgnoreCase);

                if (script.Success)
                {
                    return script.Groups[1].Value;
                }
            }

            return arguments.Contains("://") || IsRecompLauncher(entry) ? null : Path.Combine(entry.InstallLocation, entry.ExecutableName);
        }

        /// <summary>
        /// Arguments to keep when the game gets another program: its own when the new program brings none.
        /// </summary>
        public static string KeepArguments(CustomGameEntry entry, string newArguments)
        {
            bool isPlainProgram = GetFile(entry) == Path.Combine(entry.InstallLocation, entry.ExecutableName);

            return string.IsNullOrEmpty(newArguments) && isPlainProgram ? entry.ExecutableCommandArgs : newArguments;
        }

        /// <summary>RecompLauncher's ID of the game; empty for other entries.</summary>
        public static string GetRecompId(CustomGameEntry entry) => IsRecompLauncher(entry) ? Regex.Match(entry.ExecutableCommandArgs, @"^--play\s+(\S+)").Groups[1].Value : string.Empty;

        private static bool IsRecompLauncher(CustomGameEntry entry) =>
            string.Equals(entry.ExecutableName, "recomplauncher.exe", StringComparison.OrdinalIgnoreCase) && entry.ExecutableCommandArgs.StartsWith("--play ", StringComparison.OrdinalIgnoreCase);
    }
}
