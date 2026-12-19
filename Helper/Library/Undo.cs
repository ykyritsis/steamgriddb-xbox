using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace LibraryManager
{
    /// <summary>
    /// Takes back what the widget changed outside its own storage: covers, the files the Xbox app reads about Steam and
    /// Ubisoft, the empty folders for EA games and OptiScaler. Used by "Undo everything" in the widget's settings and by
    /// uninstall.ps1, which runs a copy of this program because the package is about to go.
    /// What the player added to the Xbox app stays: those are their games.
    /// </summary>
    internal static class Undo
    {
        private static readonly string[] Pictures = { ".png", ".jpg", ".jpeg", ".webp" };

        /// <summary>While this file is there the background part leaves the launchers' files alone. The widget deletes it.</summary>
        private static string OffFile(string state) { return Path.Combine(state, "Steam", "off"); }

        public static bool IsOff
        {
            get
            {
                var work = Work.Folder(new string[0], "Steam");
                return work != null && File.Exists(Path.Combine(work, "off"));
            }
        }

        /// <summary>One line: "ok;covers=3;steam=1;...;notes=a|b". The Xbox app has to be closed.</summary>
        public static string Run(string state, string xboxState, string steam, string ubisoft, bool ea)
        {
            var notes = new List<string>();
            Directory.CreateDirectory(Path.GetDirectoryName(OffFile(state)));
            File.WriteAllText(OffFile(state), "");

            var covers = Try(notes, "covers", () => Covers(xboxState, notes));
            var steamDone = Try(notes, "Steam", () => SteamDetails.Undo(steam, notes) ? 1 : 0);
            var ubisoftDone = Try(notes, "Ubisoft", () => UbisoftList.Undo(ubisoft) ? 1 : 0);
            var places = ea ? Try(notes, "EA", () => EaPlaces.Undo(notes)) : 0;
            var games = Try(notes, "OptiScaler", () => OptiScalers(state, notes));
            return "ok;covers=" + covers + ";steam=" + steamDone + ";ubisoft=" + ubisoftDone + ";ea=" + places + ";optiscaler=" + games +
                ";notes=" + string.Join("|", notes.Select(n => n.Replace(';', ',').Replace('|', ',').Replace('\r', ' ').Replace('\n', ' ')));
        }

        /// <summary>One part that fails never keeps the others from being taken back.</summary>
        private static int Try(List<string> notes, string what, Func<int> act)
        {
            try { return act(); }
            catch (Exception ex) { notes.Add(what + ": " + ex.Message); return 0; }
        }

        /// <summary>
        /// Next to a cover the widget keeps the original as .bak and its own as .new. A game that had no cover before has no
        /// .bak: its cover stays, but is no longer protected, so the Xbox app can replace it.
        /// </summary>
        private static int Covers(string xboxState, List<string> notes)
        {
            var done = 0;
            var failed = 0;
            foreach (var root in new[] { "ThirdPartyLibraries", "CustomLibraryManagement" }.Select(f => Path.Combine(xboxState, f)).Where(Directory.Exists))
                foreach (var ours in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories).Where(f => Is(f, ".bak") || Is(f, ".new")).OrderBy(f => Is(f, ".new")))
                    try
                    {
                        var folder = Path.GetDirectoryName(ours);
                        var name = Path.GetFileNameWithoutExtension(ours);
                        var shown = Pictures.Select(e => Path.Combine(folder, name + e)).FirstOrDefault(File.Exists);
                        // Xbox app versions differ in the name they read, and the widget gave both the cover
                        var twinName = name.EndsWith("_v2", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 3) : name + "_v2";
                        var twin = shown == null ? null : Path.Combine(folder, twinName + Path.GetExtension(shown));
                        // One that has a copy of its own is put back by itself
                        if (twin != null && (!File.Exists(twin) || File.Exists(Path.Combine(folder, twinName + ".bak")))) twin = null;

                        foreach (var picture in new[] { shown, twin }.Where(p => p != null)) File.SetAttributes(picture, FileAttributes.Normal);
                        if (Is(ours, ".bak") && shown != null)
                        {
                            if (twin != null) File.Copy(ours, twin, true);
                            File.Copy(ours, shown, true);
                            done++;
                        }
                        File.SetAttributes(ours, FileAttributes.Normal);
                        File.Delete(ours);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { failed++; }
            if (failed > 0) notes.Add(failed + " cover files could not be changed");
            return done;
        }

        private static bool Is(string file, string extension) { return Path.GetExtension(file).Equals(extension, StringComparison.OrdinalIgnoreCase); }

        private static int OptiScalers(string state, List<string> notes)
        {
            var opti = new Opti.OptiScaler(Path.Combine(state, "Companion"));
            var done = 0;
            foreach (var folder in opti.Folders())
            {
                var name = Path.GetFileName(folder.TrimEnd('\\'));
                // A drive that is not connected: the record is all that is known about it, so it stays
                if (!Directory.Exists(folder)) { notes.Add("OptiScaler is still in " + name + ": its folder is not there now"); continue; }
                var why = opti.Remove(folder, folder);
                if (why == "locked") notes.Add("OptiScaler is still in " + name + ": close the game first");
                else { done++; if (why != null) notes.Add(name + ": " + why); }
            }
            return done;
        }
    }
}
