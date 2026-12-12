using System;
using System.Linq;

namespace LibraryManager
{
    /// <summary>
    /// The widget's one full-trust helper. Windows allows a package a single helper program, so it does three separate
    /// jobs, each in a process of its own (see the parameter groups in Package.appxmanifest):
    ///   library  swaps in a changed Xbox app library while the Xbox app is closed, then exits;
    ///   opti     OptiHelper: borderless, OptiScaler and Lossless Scaling for the game being played;
    ///   tasks    the Task Manager tab: reads processes and hardware load while the tab is on screen.
    /// </summary>
    internal static class Entry
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // Windows puts its own arguments next to ours ("/InvokerPRAID: ..."), so look for the word anywhere.
            Func<string, bool> has = job => args.Any(a => a.Equals(job, StringComparison.OrdinalIgnoreCase));
            if (has("opti")) return OptiHelper.Companion.Program.Start(args.Where(a => !a.Equals("opti", StringComparison.OrdinalIgnoreCase)).ToArray());
            if (has("tasks")) return TaskWidget.Agent.Program.Start(args);
            return XboxLibraryHelper.Start(args.Where(a => !a.Equals("library", StringComparison.OrdinalIgnoreCase)).ToArray());
        }
    }
}
