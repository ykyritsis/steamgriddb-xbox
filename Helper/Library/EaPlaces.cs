using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Microsoft.Win32;

namespace LibraryManager
{
    /// <summary>
    /// The Xbox app takes only the file name of an EA game's program and looks for it at the top of the game's folder. Many
    /// EA games have it further down, and those it leaves out. It only asks whether something by that name is there, so an
    /// empty folder of that name is enough. No file of the game is touched, and the EA app still starts it.
    /// </summary>
    internal static class EaPlaces
    {
        private const string Uninstall = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";   // the one the Xbox app reads

        /// <summary>The folders that are missing. The same rule as Launchers.HiddenEaGames in the widget.</summary>
        public static List<string> Missing() { return Places(Place); }

        /// <summary>The empty folders made here. Nothing else puts an empty folder by a program's name in a game's folder.</summary>
        private static List<string> Made() { return Places((folder, program) => { var place = Where(folder, program); return place != null && Directory.Exists(place) && !Directory.EnumerateFileSystemEntries(place).Any() ? place : null; }); }

        private static List<string> Places(Func<string, string, string> pick)
        {
            var list = new List<string>();
            using (var root = Registry.LocalMachine.OpenSubKey(Uninstall))
            {
                foreach (var name in root?.GetSubKeyNames() ?? new string[0])
                    using (var key = root.OpenSubKey(name))
                    {
                        if (key == null || !Text(key, "Publisher").StartsWith("Electronic Arts", StringComparison.OrdinalIgnoreCase) || Text(key, "UninstallString").IndexOf("EAInstaller", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var place = pick(Text(key, "InstallLocation"), Text(key, "DisplayIcon").Trim('"'));
                        if (place != null && !list.Contains(place, StringComparer.OrdinalIgnoreCase)) list.Add(place);
                    }
            }
            return list;
        }

        /// <summary>Null when there is nothing to do, or nothing to be sure of.</summary>
        public static string Place(string folder, string program)
        {
            var place = Where(folder, program);
            return place == null || Directory.Exists(place) ? null : place;
        }

        private static string Where(string folder, string program)
        {
            try
            {
                folder = folder.Replace('/', '\\').TrimEnd('\\');
                program = program.Replace('/', '\\');
                // Bought on Steam: the Xbox app has those from Steam already
                if (folder.Length < 4 || folder.IndexOf(@"\steamapps\", StringComparison.OrdinalIgnoreCase) >= 0 || folder.Contains("..") || program.Contains("..")) return null;
                if (!program.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase) || !program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(program)) return null;
                var place = Path.Combine(folder, Path.GetFileName(program));
                return File.Exists(place) ? null : place;
            }
            catch (ArgumentException) { return null; }
        }

        private static string Text(RegistryKey key, string name) { return key.GetValue(name) as string ?? ""; }

        /// <summary>Makes them, asking Windows for permission once where the game's folder needs it. True when all are there.</summary>
        public static bool Make(List<string> places)
        {
            var locked = new List<string>();
            foreach (var place in places)
            {
                try { Directory.CreateDirectory(place); }
                catch (UnauthorizedAccessException) { locked.Add(place); }
            }
            AsAdministrator("mkdir", locked);
            return places.All(Directory.Exists);
        }

        /// <summary>Takes the empty folders away again. rmdir and Delete both refuse a folder with something in it.</summary>
        public static int Undo(List<string> notes)
        {
            var places = Made();
            var locked = new List<string>();
            foreach (var place in places)
            {
                try { Directory.Delete(place); }
                catch (UnauthorizedAccessException) { locked.Add(place); }
                catch (IOException) { }
            }
            AsAdministrator("rmdir", locked);
            var left = places.Count(Directory.Exists);
            if (left > 0) notes.Add(left + " empty folders in EA games are still there: Windows did not get permission");
            return places.Count - left;
        }

        private static void AsAdministrator(string command, List<string> places)
        {
            // A command line gives these a meaning even between quotes
            places.RemoveAll(p => p.IndexOfAny(new[] { '%', '"', '^', '!' }) >= 0);
            if (places.Count == 0) return;
            var ask = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c " + command + " " + string.Join(" ", places.Select(p => "\"" + p + "\"")))
                { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            try { using (var run = Process.Start(ask)) run?.WaitForExit(20000); }
            catch (Win32Exception) { }   // the player said no
        }
    }
}
