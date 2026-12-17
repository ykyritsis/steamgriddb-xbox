using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace LibraryManager
{
    /// <summary>
    /// Lets Windows close the helper. It asks programs through their windows, when the widget is updated or Windows shuts
    /// down, and the helper has none: Windows then waited, called it hung and ended it by force. This window is never shown.
    /// </summary>
    internal static class Closing
    {
        private const int WM_CLOSE = 0x10, WM_QUERYENDSESSION = 0x11, WM_ENDSESSION = 0x16;

        private static WndProc _proc;   // kept, or it is collected while Windows still calls it

        public static void Listen()
        {
            new Thread(Run) { IsBackground = true, Name = "closing" }.Start();
        }

        private static void Run()
        {
            _proc = Handle;
            var c = new WindowClass { Proc = _proc, Instance = GetModuleHandle(null), Name = "LibraryManagerHelper" };
            if (RegisterClass(ref c) == 0 || CreateWindowEx(0x80, c.Name, c.Name, 0x80000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, c.Instance, IntPtr.Zero) == IntPtr.Zero) return;
            Message m;
            while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) DispatchMessage(ref m);
        }

        private static IntPtr Handle(IntPtr window, int message, IntPtr w, IntPtr l)
        {
            switch (message)
            {
                case WM_QUERYENDSESSION: return new IntPtr(1);
                case WM_ENDSESSION: if (w != IntPtr.Zero) Leave(); return IntPtr.Zero;
                case WM_CLOSE: Leave(); return IntPtr.Zero;
            }
            return DefWindowProc(window, message, w, l);
        }

        private static void Leave()
        {
            // Leaving normally waits for nothing long, but whatever happens it must be quicker than Windows' patience
            new Thread(() => { Thread.Sleep(2000); Process.GetCurrentProcess().Kill(); }) { IsBackground = true }.Start();
            Environment.Exit(0);
        }

        private delegate IntPtr WndProc(IntPtr window, int message, IntPtr w, IntPtr l);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            public uint Style;
            public WndProc Proc;
            public int ClassExtra, WindowExtra;
            public IntPtr Instance, Icon, Cursor, Background;
            public string Menu, Name;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Message { public IntPtr Window; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClass(ref WindowClass c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(uint extended, string name, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern int GetMessage(out Message m, IntPtr window, uint first, uint last);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref Message m);
    }
}
