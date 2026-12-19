using System;
using System.Linq;

namespace LibraryManager
{
    /// <summary>
    /// The widget's one full-trust helper. Windows allows a package a single helper program, so it does separate
    /// jobs, each in a process of its own (see the parameter groups in Package.appxmanifest):
    ///   library  swaps in a changed Xbox app library while the Xbox app is closed, then exits;
    ///   opti     OptiHelper: borderless, OptiScaler and Lossless Scaling for the game being played;
    ///   gamebar  closes Game Bar, which starts again by itself when it is next opened, then exits;
    ///   tasks    the Task Manager tab: reads processes and hardware load while the tab is on screen;
    ///   stream   the Streaming tab: Moonlight, the PC and its games, while the tab is on screen;
    ///   pads     the Controllers tab: which controllers are connected, while the tab is on screen;
    ///   steam    keeps the games of Steam and Ubisoft where the Xbox app reads them (see Library\SteamDetails.cs);
    ///   undo     takes back what the widget changed, for uninstall.ps1 (see Library\Undo.cs);
    ///   play     what a streamed game's cover starts, from a copy outside the package (see Stream\Places.cs).
    /// </summary>
    internal static class Entry
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // First: a game's name on the player's command line may hold any of the words below
            if (args.Length > 0 && args[0] == "play") return Stream.Player.Start(args);
            if (args.Length > 0 && args[0] == "undo") return XboxLibraryHelper.StartUndo(args);
            // Windows puts its own arguments next to ours ("/InvokerPRAID: ..."), so look for the word anywhere.
            Func<string, bool> has = job => args.Any(a => a.Equals(job, StringComparison.OrdinalIgnoreCase));
            // These stay for as long as somebody looks. The others are done in a moment and must not be cut off
            if (new[] { "opti", "pads", "stream", "tasks" }.Any(has)) Closing.Listen();
            if (has("opti")) return Opti.Program.Start(args.Where(a => !a.Equals("opti", StringComparison.OrdinalIgnoreCase)).ToArray());
            if (has("gamebar")) return RestartGameBar();
            if (has("pads")) return Pads.Program.Start(args);
            if (has("stream")) return Stream.Program.Start(args);
            if (has("tasks")) return Tasks.Program.Start(args);
            // Windows starts it at sign-in; older versions of Windows do that without the word
            if (has("steam") || args.Length == 0) return SteamDetails.Start(args);
            return XboxLibraryHelper.Start(args.Where(a => !a.Equals("library", StringComparison.OrdinalIgnoreCase)).ToArray());
        }

        private static int RestartGameBar()
        {
            foreach (var name in new[] { "GameBar", "XboxGameBarWidgets", "GameBarFTServer" })
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
                    using (p) try { p.Kill(); } catch { }
            return 0;
        }
    }
}
