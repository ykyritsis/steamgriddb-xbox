using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using Microsoft.Win32;

namespace LibraryManager
{
    /// <summary>
    /// The list the Xbox app reads Ubisoft's games from: cache\configuration\configurations. Ubisoft Connect has moved to a
    /// file of another kind (configurations.vdat) that the Xbox app does not know, so the games installed with Ubisoft
    /// Connect are missing from it. This writes the small list the Xbox app looks for, from Windows' own records of what is
    /// installed. Ubisoft's file is not read, and where the old list is there it stays as it is.
    /// </summary>
    internal static class UbisoftList
    {
        private const string Installs = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher", Uninstall = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Uplay Install ";
        private const string Mark = "# made by Xbox Library Manager";

        private static string Cache { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Ubisoft Game Launcher\cache\configuration"); } }

        /// <summary>Never throws; the answer is for the log.</summary>
        public static string Ensure(string folder = null)
        {
            try
            {
                folder = folder ?? Cache;
                if (!File.Exists(Path.Combine(folder, "configurations.vdat"))) return "current";
                var target = Path.Combine(folder, "configurations");
                var old = File.Exists(target) ? File.ReadAllBytes(target) : null;
                if (old != null && Encoding.ASCII.GetString(old).IndexOf(Mark, StringComparison.Ordinal) < 0) return "current";   // Ubisoft's own

                var games = 0;
                byte[] made;
                using (var all = new MemoryStream())
                {
                    foreach (var game in Games()) { Field(all, 1, game); games++; }
                    made = all.ToArray();
                }
                if (games == 0 && old == null || old != null && made.SequenceEqual(old)) return "current";
                File.WriteAllBytes(target + ".xlm", made);
                if (old != null) File.Delete(target);
                File.Move(target + ".xlm", target);
                return "Ubisoft list made, " + games + " games";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is ArgumentException)
            {
                return "error: Ubisoft: " + ex.Message;
            }
        }

        private static IEnumerable<byte[]> Games()
        {
            using (var launcher = Registry.LocalMachine.OpenSubKey(Installs))
            using (var installs = launcher?.OpenSubKey("Installs"))
            {
                if (installs == null) yield break;
                foreach (var name in installs.GetSubKeyNames().OrderBy(n => n, StringComparer.Ordinal))
                {
                    uint id;
                    string folder, title, icon;
                    if (!uint.TryParse(name, out id)) continue;
                    using (var key = installs.OpenSubKey(name)) folder = ((key?.GetValue("InstallDir") as string) ?? "").Replace('/', '\\').TrimEnd('\\');
                    // Bought on Steam: the Xbox app has those from Steam already
                    if (folder.Length == 0 || !Directory.Exists(folder) || folder.IndexOf(@"\steamapps\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    using (var key = Registry.LocalMachine.OpenSubKey(Uninstall + name))
                    {
                        title = (key?.GetValue("DisplayName") as string) ?? Path.GetFileName(folder);
                        icon = Path.GetFileName(((key?.GetValue("DisplayIcon") as string) ?? "").Replace('/', '\\'));
                    }
                    var program = SteamInstalls.LargestProgram(folder, 4);
                    if (program == null) continue;

                    // The Xbox app looks for "relative:" up to ".exe" and "icon_image:" up to ".ico", and for no more
                    var text = new StringBuilder("version: 2.0\n" + Mark + "\nroot:\n  name: ").Append(title.Replace("\n", " ")).Append('\n');
                    if (icon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) text.Append("  icon_image: ").Append(icon).Append('\n');
                    text.Append("  start_game:\n    online:\n      executables:\n        - path:\n            relative: ").Append(program).Append('\n');
                    using (var game = new MemoryStream())
                    {
                        Number(game, 1 << 3); Number(game, id);
                        Number(game, 2 << 3); Number(game, id);
                        Field(game, 3, Encoding.UTF8.GetBytes(text.ToString()));
                        yield return game.ToArray();
                    }
                }
            }
        }

        private static void Field(System.IO.Stream to, uint field, byte[] value)
        {
            Number(to, field << 3 | 2);
            Number(to, (uint)value.Length);
            to.Write(value, 0, value.Length);
        }

        private static void Number(System.IO.Stream to, uint value)
        {
            while (value > 127) { to.WriteByte((byte)(value | 128)); value >>= 7; }
            to.WriteByte((byte)value);
        }
    }
}
