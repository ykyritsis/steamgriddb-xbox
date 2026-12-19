// Companion program for the SteamGridDB for Xbox widget.
//
// The Xbox app keeps its custom library (custom games and apps) in memory in a background process, XboxPcAppFT.exe,
// and saves that copy over the manifest files. A change to those files only survives if the Xbox app AND that
// background process are restarted around it. The widget runs in a sandbox and is not allowed to end those
// processes, so this small full-trust program does it:
//
//   1. the widget writes the new manifest(s) into <its LocalState>\XboxLibraryHelper\ (games.manifest / apps.manifest);
//   2. this program ends the Xbox app and XboxPcAppFT, copies the pending manifest(s) into place, and reopens the
//      Xbox app if it was open;
//   3. it writes result.txt there for the widget to read.
//
// It ends nothing but the Xbox app's own processes. It writes those two manifest files, takes removed games out of the app's
// saved tiles, and with "undo" takes back what the widget changed (see Undo.cs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static class XboxLibraryHelper
{
    private const string XboxPackageFamilyName = "Microsoft.GamingApp_8wekyb3d8bbwe";
    private const string XboxPackagePathMarker = "Microsoft.GamingApp_";
    private const string XboxAppUserModelId = "Microsoft.GamingApp_8wekyb3d8bbwe!Microsoft.Xbox.App";

    // The Xbox app's own process has had a new name with every rewrite: XboxPcApp, XboxPcAppCE, and XboxPcAppFeO for the one
    // in Rust (2702, with XboxPcAppCE only starting it). So every name that begins like it counts, except its two background servers.
    private static readonly string[] Servers = { "XboxPcAppFT", "XboxPcAppAdminServer" };

    /// <summary>The app itself: if one is running, the Xbox app is "open".</summary>
    private static bool IsApp(string name)
    {
        return name.StartsWith("XboxPcApp", StringComparison.OrdinalIgnoreCase) && Array.FindIndex(Servers, s => s.Equals(name, StringComparison.OrdinalIgnoreCase)) < 0;
    }

    /// <summary>Everything that has to be restarted for a library change to stick. XboxPcAppFT is restarted by Windows on demand.</summary>
    private static bool MustRestart(string name)
    {
        return IsApp(name) || name.Equals("XboxPcAppFT", StringComparison.OrdinalIgnoreCase) || name.Equals("crashpad_handler", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// "undo --state folder": for uninstall.ps1, which runs a copy outside the package. With --xbox, --steam and --ubisoft it
    /// works on other folders and leaves the Xbox app and EA's games alone, for tests.
    /// </summary>
    internal static int StartUndo(string[] args)
    {
        Func<string, string> value = name => { int at = Array.IndexOf(args, name); return at >= 0 && at + 1 < args.Length ? args[at + 1] : null; };
        string state = value("--state"), xbox = value("--xbox");

        if (state == null || !Directory.Exists(state))
        {
            return 2;
        }

        Console.WriteLine(xbox != null
            ? LibraryManager.Undo.Run(state, xbox, value("--steam"), value("--ubisoft") ?? Path.Combine(xbox, "none"), false)
            : UndoEverything(state, XboxLocalState));
        return 0;
    }

    private static string UndoEverything(string state, string xboxLocalState)
    {
        bool wasOpen = IsRunning(IsApp);
        StopProcesses(MustRestart);
        string result = LibraryManager.Undo.Run(state, xboxLocalState, LibraryManager.SteamDetails.Folder(), null, true);

        if (wasOpen && !IsRunning(IsApp))
        {
            Process.Start("explorer.exe", "shell:AppsFolder\\" + XboxAppUserModelId);
        }

        return result;
    }

    private static string XboxLocalState
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", XboxPackageFamilyName, "LocalState"); }
    }

    internal static int Start(string[] args)
    {
        string workFolder = null;

        try
        {
            // "apply <folder>" passes a folder explicitly for testing outside the package. Only that exact form counts:
            // when the widget starts this program, Windows adds its own arguments ("/InvokerPRAID: SteamGridDB.Xbox"),
            // which must not be mistaken for a folder.
            bool explicitFolder = args.Length > 1 && string.Equals(args[0], "apply", StringComparison.OrdinalIgnoreCase);
            workFolder = explicitFolder ? args[1] : LibraryManager.Work.Folder(new string[0], "XboxLibraryHelper");

            if (workFolder == null || !Directory.Exists(workFolder))
            {
                return 2;
            }

            // Fix my library: EA games the Xbox app leaves out. Windows may ask the player, so nothing else waits for this
            string eaPlaces = Path.Combine(workFolder, "ea-places");
            if (File.Exists(eaPlaces))
            {
                File.Delete(eaPlaces);
                WriteResult(workFolder, LibraryManager.EaPlaces.Make(LibraryManager.EaPlaces.Missing()) ? "ok" : "error: not allowed");
                return 0;
            }

            string xboxLocalState = XboxLocalState;

            // "Undo everything" in the settings
            string undo = Path.Combine(workFolder, "undo");
            if (File.Exists(undo))
            {
                File.Delete(undo);
                WriteResult(workFolder, UndoEverything(Path.GetDirectoryName(workFolder), xboxLocalState));
                return 0;
            }

            var pending = new List<KeyValuePair<string, string>>();
            AddPending(pending, Path.Combine(workFolder, "games.manifest"),
                Path.Combine(xboxLocalState, "ThirdPartyLibraries", "CustomLibraryManagement", "CustomLibraryManagement.manifest"));
            AddPending(pending, Path.Combine(workFolder, "apps.manifest"),
                Path.Combine(xboxLocalState, "CustomLibraryManagement", "CustomLibraryManagement.manifest"));

            // "Refresh Xbox app": closing its window leaves it running with the old covers in memory, so it has to be ended
            string refresh = Path.Combine(workFolder, "refresh");
            bool refreshing = File.Exists(refresh);

            // The Xbox app reads the launchers' games as it starts
            if (pending.Count > 0 || refreshing)
            {
                LibraryManager.UbisoftList.Ensure();
                LibraryManager.SteamDetails.Ensure(LibraryManager.SteamDetails.Folder());
            }

            if (pending.Count == 0 && refreshing)
            {
                File.Delete(refresh);
                StopProcesses(MustRestart);
                LibraryManager.SavedTiles.DropRemoved(xboxLocalState);

                // "Connect EA when the Xbox app starts" in Fix my library
                string connectEa = Path.Combine(workFolder, "ea-at-start");
                if (File.Exists(connectEa))
                {
                    File.Delete(connectEa);
                    LibraryManager.EaAddOn.ConnectAtStart();
                }

                Thread.Sleep(400);

                // In the Xbox full screen experience Windows has opened it again by now
                if (!IsRunning(IsApp))
                {
                    Process.Start("explorer.exe", "shell:AppsFolder\\" + XboxAppUserModelId);
                }

                bool back = false;

                for (int i = 0; i < 40 && !(back = IsRunning(IsApp)); i++)
                {
                    Thread.Sleep(250);
                }

                WriteResult(workFolder, "ok;reopened=" + (back ? "1" : "0"));
                return 0;
            }

            if (pending.Count == 0)
            {
                WriteResult(workFolder, "error: nothing to apply");
                return 3;
            }

            bool wasOpen = IsRunning(IsApp);

            // In Xbox full screen experience Windows reopens the Xbox app within a second of it closing, so it can
            // come back between the stop and the copy and load the old library: check and repeat if it did.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                StopProcesses(MustRestart);

                foreach (KeyValuePair<string, string> item in pending)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(item.Value));
                    File.Copy(item.Key, item.Value, true);
                }

                LibraryManager.SavedTiles.DropRemoved(xboxLocalState);

                Thread.Sleep(400);

                if (!IsRunning(IsApp))
                {
                    break;
                }

                wasOpen = true;
            }

            bool reopened = IsRunning(IsApp);

            if (wasOpen && !reopened)
            {
                Process.Start("explorer.exe", "shell:AppsFolder\\" + XboxAppUserModelId);
                reopened = true;
            }

            foreach (KeyValuePair<string, string> item in pending)
            {
                File.Delete(item.Key);
            }

            WriteResult(workFolder, "ok;reopened=" + (reopened ? "1" : "0"));
            return 0;
        }
        catch (Exception ex)
        {
            if (workFolder != null)
            {
                try { WriteResult(workFolder, "error: " + ex.Message); } catch { }
            }

            return 1;
        }
    }

    private static void AddPending(List<KeyValuePair<string, string>> pending, string source, string target)
    {
        if (File.Exists(source))
        {
            pending.Add(new KeyValuePair<string, string>(source, target));
        }
    }


    private static void WriteResult(string workFolder, string text)
    {
        File.WriteAllText(Path.Combine(workFolder, "result.txt"), text);
    }

    private static bool IsRunning(Predicate<string> wanted)
    {
        return FindProcesses(wanted).Count > 0;
    }

    private static List<Process> FindProcesses(Predicate<string> wanted)
    {
        var found = new List<Process>();

        foreach (Process process in Process.GetProcesses())
        {
            if (wanted(process.ProcessName) && BelongsToXboxApp(process, process.ProcessName))
            {
                found.Add(process);
            }
        }

        return found;
    }

    private static bool BelongsToXboxApp(Process process, string name)
    {
        try
        {
            return process.MainModule.FileName.IndexOf(XboxPackagePathMarker, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch
        {
            // Path not readable: trust the Xbox-specific names, but never a generic one like crashpad_handler
            return name.StartsWith("XboxPc", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void StopProcesses(Predicate<string> wanted)
    {
        List<Process> processes = FindProcesses(wanted);

        foreach (Process process in processes)
        {
            try { process.Kill(); } catch { }
        }

        foreach (Process process in processes)
        {
            try { process.WaitForExit(5000); } catch { }
        }
    }
}
