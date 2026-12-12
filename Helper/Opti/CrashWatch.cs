using System;
using System.Collections.Generic;

namespace OptiHelper.Companion
{
    /// <summary>
    /// Notices a game that closes by itself soon after its OptiScaler settings changed, so the widget can offer to put
    /// them back. It only asks Windows whether the process ended and with which code: it never opens the game's memory.
    /// </summary>
    internal sealed class CrashWatch
    {
        private static readonly TimeSpan Steady = TimeSpan.FromMinutes(2);      // settings that lasted this long work
        private static readonly TimeSpan QuickExit = TimeSpan.FromSeconds(60);  // closed this soon counts even without an error code

        private readonly OptiScaler _opti;
        private IntPtr _process;
        private uint _pid;
        private string _folder;
        private DateTime _started;

        public CrashWatch(OptiScaler opti) { _opti = opti; }

        /// <summary>Called on every turn of the main loop, after the launch was noted. Returns a message for the player
        /// when the game just closed in a way that looks like a crash.</summary>
        public string Tick(Tracked game, InstallRecord record)
        {
            string said = null;
            uint code;
            if (_process != IntPtr.Zero && (!Native.GetExitCodeProcess(_process, out code) || code != Native.STILL_ACTIVE))
            {
                Native.GetExitCodeProcess(_process, out code);
                said = Ended(code, DateTime.UtcNow);
                Forget();
            }
            if (game == null || record == null || !Games.Alive(game.Pid)) return said;
            if (game.Pid != _pid)
            {
                Forget();
                _process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, game.Pid);
                if (_process == IntPtr.Zero) return said;
                _pid = game.Pid; _folder = record.Folder; _started = game.Started;
            }
            Keep(record, DateTime.UtcNow);
            return said;
        }

        /// <summary>Remembers the settings as working once the game has run with them for a while.</summary>
        private void Keep(InstallRecord r, DateTime now)
        {
            if (r.InUse == null || now - Since(r, _started) < Steady || r.LastGood != null && Same(r.InUse, r.LastGood)) return;
            r.LastGood = r.InUse.Copy();
            _opti.SaveRecord(r);
            Log.Write("crashwatch: settings work in " + r.Folder);
        }

        private string Ended(uint code, DateTime now)
        {
            var r = _opti.Record(_folder);
            var kind = r == null ? null : Verdict(r, code, _started, now);
            if (kind == null) return null;
            r.Crash = new CrashNote { Kind = kind, Changed = kind == "settings" ? OptiScaler.Differences(r.InUse, r.LastGood, Scanner.Gpu()) : new List<string>(), At = Json.Now() };
            _opti.SaveRecord(r);
            Log.Write("crashwatch: closed after " + (int)(now - _started).TotalSeconds + " s with code 0x" + code.ToString("X8") + ": " + kind + " " + string.Join(",", r.Crash.Changed));
            return kind == "settings" ? "The game closed soon after a settings change. You can put the old settings back" : "The game closed soon after OptiScaler went in. You can take it out again";
        }

        /// <summary>"settings" when changed settings are the likely cause, "install" when OptiScaler never worked here,
        /// null when the game was simply closed.</summary>
        public static string Verdict(InstallRecord r, uint code, DateTime started, DateTime now)
        {
            if (r.InUse == null) return null;
            if (now - Since(r, started) >= Steady) return null;
            if (code == 0 && now - started >= QuickExit) return null;   // the player quit the normal way
            if (r.LastGood == null) return "install";
            return Same(r.InUse, r.LastGood) ? null : "settings";
        }

        /// <summary>When the settings in use were last changed: the launch, or a change made while playing.</summary>
        private static DateTime Since(InstallRecord r, DateTime started)
        {
            var live = DateTimeOffset.FromUnixTimeMilliseconds(r.LiveChanged).UtcDateTime;
            return live > started ? live : started;
        }

        private static bool Same(UsedSettings a, UsedSettings b) { return OptiScaler.Differences(a, b, Scanner.Gpu()).Count == 0; }

        private void Forget()
        {
            if (_process != IntPtr.Zero) Native.CloseHandle(_process);
            _process = IntPtr.Zero; _pid = 0; _folder = null;
        }
    }
}
