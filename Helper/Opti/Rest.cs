using System;
using System.Diagnostics;
using System.IO;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Threading;

namespace OptiHelper.Companion
{
    /// <summary>
    /// Keeps the helper out of a game's way. While the OptiHelper tab is on screen the widget touches a file called
    /// "watch"; without that, the main loop sleeps until something happens: a request, the tab opening, or another window
    /// coming to the front. Windows reports those, so nothing has to be checked over and over.
    /// </summary>
    internal static class Rest
    {
        private static AutoResetEvent _wake;
        private static FileSystemWatcher _files;
        private static WinEventProc _onFront;   // kept here so it is not collected while Windows still calls it
        private static string _watch;
        private static bool _quiet;

        /// <summary>False when Windows would not report window changes: the main loop then looks by itself.</summary>
        public static bool Reports { get; private set; }

        public static void Start(string work, AutoResetEvent wake)
        {
            _wake = wake;
            _watch = Path.Combine(work, "watch");
            _files = new FileSystemWatcher(work) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
            FileSystemEventHandler seen = (s, e) => Seen(e.Name);
            _files.Created += seen;
            _files.Changed += seen;
            _files.Renamed += (s, e) => Seen(e.Name);
            _files.Error += (s, e) => wake.Set();
            _files.EnableRaisingEvents = true;

            var ready = new ManualResetEvent(false);
            new Thread(() =>
            {
                _onFront = (h, ev, hwnd, obj, child, thread, time) => wake.Set();
                // Out of context: Windows posts the change to this thread. Nothing is loaded into any other program.
                Reports = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _onFront, 0, 0, WINEVENT_OUTOFCONTEXT) != IntPtr.Zero;
                ready.Set();
                MSG m;
                while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) DispatchMessage(ref m);
            }, 256 * 1024) { IsBackground = true, Name = "front window" }.Start();
            ready.WaitOne(2000);
        }

        private static void Seen(string name)
        {
            if (name == "watch" || name.StartsWith("req-", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)) _wake.Set();
        }

        /// <summary>Whether the widget showed OptiHelper in the last few seconds.</summary>
        public static bool Watched() { return Math.Abs((DateTime.UtcNow - File.GetLastWriteTimeUtc(_watch)).TotalSeconds) < 4; }

        /// <summary>Quiet: efficient cores and low priority, and the memory of the last look handed back to Windows.
        /// Not quiet: normal again, so the tab answers at once.</summary>
        public static void Quiet(bool on)
        {
            if (on == _quiet) return;
            _quiet = on;
            try
            {
                using (var me = Process.GetCurrentProcess())
                {
                    var state = new POWER { Version = 1, ControlMask = 5, StateMask = on ? 5u : 0u };   // 1 execution speed, 4 timer resolution
                    SetProcessInformation(me.Handle, 4, ref state, Marshal.SizeOf(typeof(POWER)));
                    me.PriorityClass = on ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal;
                    if (!on) return;
                    GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(2, GCCollectionMode.Forced, true, true);
                    GC.WaitForPendingFinalizers();
                    SetProcessWorkingSetSize(me.Handle, new IntPtr(-1), new IntPtr(-1));
                }
            }
            catch (Exception ex) { Log.Write("rest: " + ex.Message); }
        }

        private const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0;
        private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr w, l; public uint time; public int x, y; }
        [StructLayout(LayoutKind.Sequential)] private struct POWER { public uint Version, ControlMask, StateMask; }
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG m, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(IntPtr process, int kind, ref POWER state, int size);
        [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);
    }
}
