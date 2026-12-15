using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace LibraryManager.Opti
{
    /// <summary>The game the player was last in: the last window in front that is not Windows, Game Bar or a launcher.</summary>
    internal sealed class Tracked
    {
        public IntPtr Hwnd;
        public uint Pid;
        public string Exe;
        public string Name;
        public DateTime Started;
    }

    internal static class Games
    {
        // Whatever comes to the front while the player looks at Game Bar or the desktop must not replace the game.
        private static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Moonlight", "StreamPlay",
            "explorer", "GameBar", "GameBarFTServer", "GameBarElevatedFT_Alias", "XboxGameBarWidgets", "OptiHelper", "OptiHelperCompanion", "SteamGridDB.Xbox", "GameHubHelper", "LibraryManagerHelper", "TaskManagerWidget",
            "ApplicationFrameHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "TextInputHost",
            "LockApp", "dwm", "Taskmgr", "SystemSettings", "WindowsTerminal", "OpenConsole", "conhost", "cmd", "powershell", "pwsh",
            "steam", "steamwebhelper", "EpicGamesLauncher", "EADesktop", "Battle.net", "upc", "UbisoftConnect", "GalaxyClient",
            "XboxPcApp", "XboxPcAppCE", "XboxPcAppFT", "XboxPcAppFeO", "XboxApp", "ArmouryCrate", "ArmouryCrateSE", "ArmouryCrate.UserSessionHelper",
            "WinPlusNext", "WinPlus", "LosslessScaling", "RTSS", "MSIAfterburner", "Discord", "msedge", "chrome", "firefox",
            "claude", "brave", "opera", "vivaldi", "Spotify", "ChatGPT", "slack", "ms-teams", "WhatsApp", "Photos", "recomplauncher",
            "Code", "devenv", "notepad", "CommandCenter", "HandheldCompanion", "PlayniteFullscreenApp", "PlayniteDesktopApp", "rundll32"
        };

        // A game's crash reporter must not take the game's place: the offer to undo a change belongs to the game.
        private static readonly System.Text.RegularExpressions.Regex Reporter = new System.Text.RegularExpressions.Regex(
            "crash_?(report|handler|sender|pad|dump)|bugsplat|errorreport", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>The window in front when it looks like a game, else null.</summary>
        public static Tracked Foreground(Tracked current = null)
        {
            var hwnd = Native.GetForegroundWindow();
            if (current != null && hwnd == current.Hwnd && hwnd != IntPtr.Zero)
            {
                uint same;
                Native.GetWindowThreadProcessId(hwnd, out same);
                if (same == current.Pid) { current.Name = NameOf(hwnd, current.Exe); return current; }
            }
            return Look(hwnd);
        }

        /// <summary>The frontmost window that is surely a game, whatever lies over it.</summary>
        public static Tracked Behind(Func<string, bool> surely)
        {
            Tracked found = null;
            Native.EnumWindows((h, _) =>
            {
                var t = Look(h);
                if (t == null || !surely(t.Exe)) return true;
                found = t;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        private static Tracked Look(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !Native.IsWindowVisible(hwnd) || Native.Cloaked(hwnd)) return null;
            if (Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero) return null;   // dialogs and pop-ups belong to something else
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0 || pid == (uint)Process.GetCurrentProcess().Id) return null;
            var exe = Native.ProcessPath(pid);
            if (string.IsNullOrEmpty(exe)) return null;
            var stem = Path.GetFileNameWithoutExtension(exe);
            if (NotGames.Contains(stem) || Reporter.IsMatch(stem)) return null;
            if (exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) return null;
            Native.RECT r;
            if (!Native.GetWindowRect(hwnd, out r) || r.Width < 320 || r.Height < 200) return null;
            return new Tracked { Hwnd = hwnd, Pid = pid, Exe = exe, Name = NameOf(hwnd, exe), Started = StartTime(pid) };
        }

        private static string NameOf(IntPtr hwnd, string exe)
        {
            var title = Native.Text(hwnd).Trim();
            if (title.Length > 0 && title.Length < 80) return title;
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exe);
                if (!string.IsNullOrWhiteSpace(info.ProductName)) return info.ProductName.Trim();
                if (!string.IsNullOrWhiteSpace(info.FileDescription)) return info.FileDescription.Trim();
            }
            catch { }
            return Path.GetFileNameWithoutExtension(exe);
        }

        private static DateTime StartTime(uint pid)
        {
            try { using (var p = Process.GetProcessById((int)pid)) return p.StartTime.ToUniversalTime(); }
            catch { return DateTime.UtcNow; }
        }

        public static bool Alive(uint pid)
        {
            var h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return System.Runtime.InteropServices.Marshal.GetLastWin32Error() == 5;   // there, but not ours to ask
            try { uint code; return Native.GetExitCodeProcess(h, out code) && code == Native.STILL_ACTIVE; }
            finally { Native.CloseHandle(h); }
        }

        /// <summary>
        /// The game's install root, which is what gets scanned: the Steam library folder it sits in, or the folder above
        /// engine sub-folders (Unreal's Binaries\Win64, bin\x64 and the like).
        /// </summary>
        public static string RootOf(string exe)
        {
            var dir = Path.GetDirectoryName(exe);
            var marker = "\\steamapps\\common\\";
            var at = dir.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                var rest = dir.Substring(at + marker.Length);
                var slash = rest.IndexOf('\\');
                return slash < 0 ? dir : dir.Substring(0, at + marker.Length + slash);
            }
            var engine = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bin", "bin64", "binaries", "win64", "x64", "x86_64", "retail", "shipping", "game", "release" };
            var root = dir;
            for (var i = 0; i < 4; i++)
            {
                var parent = Path.GetDirectoryName(root);
                if (parent == null || Path.GetPathRoot(parent) == parent) break;
                if (!engine.Contains(Path.GetFileName(root))) break;
                root = parent;
            }
            // Unreal: <Project>\Binaries\Win64 under a root that also holds Engine\
            var up = Path.GetDirectoryName(root);
            if (up != null && Directory.Exists(Path.Combine(up, "Engine")) && Path.GetPathRoot(up) != up) root = up;
            return root;
        }
    }

    /// <summary>
    /// Borderless for windowed games, done from outside like a window manager: the border and title bar are taken off
    /// the game's window and it is sized to its monitor. Nothing is placed in the game or run inside it.
    /// </summary>
    internal static class Borderless
    {
        private const long FrameBits = Native.WS_CAPTION | Native.WS_THICKFRAME | Native.WS_SYSMENU | Native.WS_MINIMIZEBOX | Native.WS_MAXIMIZEBOX;
        private const long FrameExBits = Native.WS_EX_DLGMODALFRAME | Native.WS_EX_CLIENTEDGE | Native.WS_EX_STATICEDGE | Native.WS_EX_WINDOWEDGE;

        private sealed class Saved { public long Style, ExStyle; public Native.RECT Rect; }
        private static readonly Dictionary<IntPtr, Saved> Originals = new Dictionary<IntPtr, Saved>();

        /// <summary>"windowed", "borderless", "fullscreen" or "none".</summary>
        public static string Kind(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd)) return "none";
            var style = Native.GetStyle(hwnd, Native.GWL_STYLE);
            Native.RECT r;
            Native.GetWindowRect(hwnd, out r);
            var mon = Native.MonitorRect(hwnd);
            var covers = r.Left <= mon.Left && r.Top <= mon.Top && r.Right >= mon.Right && r.Bottom >= mon.Bottom;
            if ((style & (Native.WS_CAPTION | Native.WS_THICKFRAME)) != 0) return "windowed";
            if (Originals.ContainsKey(hwnd)) return "borderless";
            return covers ? "fullscreen" : "windowed";
        }

        public static bool HasFrame(IntPtr hwnd)
        {
            return (Native.GetStyle(hwnd, Native.GWL_STYLE) & (Native.WS_CAPTION | Native.WS_THICKFRAME)) != 0;
        }

        /// <summary>Null when it worked, otherwise why not.</summary>
        public static string Apply(IntPtr hwnd)
        {
            if (!Native.IsWindow(hwnd)) return "The game's window is gone";
            if (Native.IsIconic(hwnd)) return "The game is minimised";
            var style = Native.GetStyle(hwnd, Native.GWL_STYLE);
            var ex = Native.GetStyle(hwnd, Native.GWL_EXSTYLE);
            if ((style & (Native.WS_CAPTION | Native.WS_THICKFRAME)) == 0 && Originals.ContainsKey(hwnd)) return null;
            Native.RECT r;
            Native.GetWindowRect(hwnd, out r);
            if (!Originals.ContainsKey(hwnd)) Originals[hwnd] = new Saved { Style = style, ExStyle = ex, Rect = r };
            var newStyle = style & ~FrameBits & ~Native.WS_MAXIMIZE;
            if (!Native.SetStyle(hwnd, Native.GWL_STYLE, newStyle))
            {
                Originals.Remove(hwnd);
                return "Windows would not let OptiHelper change this game's window (it may be running as administrator)";
            }
            Native.SetStyle(hwnd, Native.GWL_EXSTYLE, ex & ~FrameExBits);
            var mon = Native.MonitorRect(hwnd);
            Native.SetWindowPos(hwnd, IntPtr.Zero, mon.Left, mon.Top, mon.Width, mon.Height,
                Native.SWP_FRAMECHANGED | Native.SWP_NOZORDER | Native.SWP_NOOWNERZORDER | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            // Some games only resize their picture when a drag-resize ends; without this they keep the old size
            // inside the bigger window (black bars). Plain window messages, nothing goes into the game.
            Native.PostMessage(hwnd, Native.WM_ENTERSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
            Native.PostMessage(hwnd, Native.WM_EXITSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
            return null;
        }

        /// <summary>Puts the border and the window's old size back (only for windows made borderless in this session).</summary>
        public static void Restore(IntPtr hwnd)
        {
            Saved s;
            if (!Originals.TryGetValue(hwnd, out s)) return;
            Originals.Remove(hwnd);
            if (!Native.IsWindow(hwnd)) return;
            Native.SetStyle(hwnd, Native.GWL_STYLE, s.Style);
            Native.SetStyle(hwnd, Native.GWL_EXSTYLE, s.ExStyle);
            Native.SetWindowPos(hwnd, IntPtr.Zero, s.Rect.Left, s.Rect.Top, s.Rect.Width, s.Rect.Height,
                Native.SWP_FRAMECHANGED | Native.SWP_NOZORDER | Native.SWP_NOOWNERZORDER | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }

        /// <summary>Drops what is remembered about windows that no longer exist.</summary>
        public static void Prune()
        {
            foreach (var h in Originals.Keys.Where(h => !Native.IsWindow(h)).ToList()) Originals.Remove(h);
        }
    }
}
