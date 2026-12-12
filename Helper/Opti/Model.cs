using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace OptiHelper.Companion
{
    // What the companion tells the widget (state.json) and remembers (settings.json, installs\*.json).
    // Plain data contracts: the widget reads them with Windows.Data.Json, so names here are the protocol.

    [DataContract]
    public sealed class State
    {
        [DataMember(Name = "library")] public List<LibraryGame> Library;
        [DataMember(Name = "libraryScanning")] public bool LibraryScanning;
        [DataMember(Name = "losslessIcon")] public string LosslessIcon;
        [DataMember(Name = "busyExe")] public string BusyExe;       // the game an install or removal is running for
        [DataMember(Name = "beat")] public long Beat;               // unix ms, written every second: the widget's "companion alive" test
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "game")] public GameState Game;          // null when no game has been in front yet
        [DataMember(Name = "optiscaler")] public ReleaseState OptiScaler;
        [DataMember(Name = "gpu")] public string Gpu;               // "amd", "nvidia", "intel" or ""
        [DataMember(Name = "gpuName")] public string GpuName;       // the card's name, shown in the footer
        [DataMember(Name = "message")] public string Message;       // last result, shown once by the widget
        [DataMember(Name = "messageId")] public long MessageId;
    }

    [DataContract]
    public sealed class GameState
    {
        [DataMember(Name = "exe")] public string Exe;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "folder")] public string Folder;         // folder of the running executable (where OptiScaler goes)
        [DataMember(Name = "root")] public string Root;             // install root (what is scanned)
        [DataMember(Name = "running")] public bool Running;
        [DataMember(Name = "window")] public string Window;         // "windowed", "borderless", "fullscreen", "none"
        [DataMember(Name = "borderless")] public bool Borderless;   // the player's choice for this game
        [DataMember(Name = "borderlessNote")] public string BorderlessNote;
        [DataMember(Name = "tech")] public List<string> Tech = new List<string>();
        [DataMember(Name = "antiCheat")] public List<string> AntiCheat = new List<string>();
        [DataMember(Name = "canUpscale")] public bool CanUpscale;   // ships an upscaler OptiScaler can take over
        [DataMember(Name = "canFrameGen")] public bool CanFrameGen;
        [DataMember(Name = "nativeXeFg")] public bool NativeXeFg;
        [DataMember(Name = "installed")] public bool Installed;
        [DataMember(Name = "installedVersion")] public string InstalledVersion;
        [DataMember(Name = "proxy")] public string Proxy;
        [DataMember(Name = "upscaler")] public string Upscaler;     // auto, ffx, xess, dlss
        [DataMember(Name = "frameGen")] public string FrameGen;     // off, fsrfg, xefg
        [DataMember(Name = "live")] public string Live;             // "active", "restart", "notloaded", "pending", ""
        [DataMember(Name = "pending")] public string Pending;       // "install", "remove" or "" (waiting for the game to close)
        [DataMember(Name = "lossless")] public LosslessState Lossless;
        [DataMember(Name = "busy")] public string Busy;             // "install" or "remove" while files are being copied, else ""
        [DataMember(Name = "otherOpti")] public string OtherOpti;   // an OptiScaler another tool put here (file name), else null
        [DataMember(Name = "stats")] public string Stats;           // off, fps, simple, detailed
        [DataMember(Name = "liveStats")] public string LiveStats; // what the game reports now: off, fps, simple, detailed, or null
        [DataMember(Name = "overlay")] public string Overlay;
        [DataMember(Name = "latency")] public string Latency;
        [DataMember(Name = "liveLatency")] public string LiveLatency; // the method running in the game: antilag2, xell, latencyflex, "" (the game has not asked for one) or null
        [DataMember(Name = "fgMulti")] public int FgMulti;            // 2, 3 or 4
        [DataMember(Name = "needsRestart")] public List<string> NeedsRestart; // settings the running game has not got yet
        [DataMember(Name = "fgMultiMax")] public int FgMultiMax;      // what XeSS frame gen said this card can do, 0 when unknown
        [DataMember(Name = "fgInput")] public string FgInput;       // upscaler (OptiFG), dlssg, fsrfg
        [DataMember(Name = "hudFix")] public string HudFix;         // on, off
        [DataMember(Name = "liveAvgFps")] public double LiveAvgFps;   // average FPS over the last few minutes
        [DataMember(Name = "liveLow1Fps")] public double LiveLow1Fps; // 1% low: FPS of the slowest 1% of frames
        [DataMember(Name = "liveJitterMs")] public double LiveJitterMs; // how much the frame time swings, in ms
        [DataMember(Name = "liveFps")] public double LiveFps;           // frames per second the game reports now (0 when unknown)
        [DataMember(Name = "liveFrameMs")] public double LiveFrameMs;   // frame time in ms the game reports now
        [DataMember(Name = "liveUpscalerPending")] public bool LiveUpscalerPending; // the chosen upscaler is not in use yet
        [DataMember(Name = "liveLink")] public bool LiveLink;       // the live plugin answered from inside the game
        [DataMember(Name = "art")] public string Art;               // banner art, file name under Companion\art
        [DataMember(Name = "icon")] public string Icon;             // square icon, file name under Companion\art
        [DataMember(Name = "cover")] public string Cover;           // the cover the Xbox app shows, file name under Companion\art
        [DataMember(Name = "known")] public bool Known;             // surely a game: in a launcher's library, added by the player, or it ships an upscaler
        [DataMember(Name = "crash")] public CrashNote Crash;        // the game closed soon after a change, else null
        [DataMember(Name = "damaged")] public bool Damaged;         // a game update removed or replaced OptiScaler's files
    }

    /// <summary>Why the widget offers to undo something.</summary>
    [DataContract]
    public sealed class CrashNote
    {
        [DataMember(Name = "kind")] public string Kind;             // "settings" or "install"
        [DataMember(Name = "changed")] public List<string> Changed = new List<string>(); // setting names as in needsRestart
        [DataMember(Name = "at")] public long At;                   // unix ms
    }

    /// <summary>The player's own Lossless Scaling, driven through a per-game profile in its settings.</summary>
    [DataContract]
    public sealed class LosslessState
    {
        [DataMember(Name = "installed")] public bool Installed;
        [DataMember(Name = "enabled")] public bool Enabled;         // this game's profile scales automatically
        [DataMember(Name = "frameGen")] public string FrameGen;     // off, x2, x3, x4, adaptive
        [DataMember(Name = "flow")] public int Flow;                // flow scale 25..100
        [DataMember(Name = "scaling")] public string Scaling;       // Off, LS1, FSR
        [DataMember(Name = "busy")] public bool Busy;               // a change is being applied (Lossless Scaling restarts)
        [DataMember(Name = "running")] public bool Running;         // Lossless Scaling is open (often in the tray)
        [DataMember(Name = "starting")] public bool Starting;       // it was started a moment ago and is still loading
        [DataMember(Name = "active")] public bool Active;           // it is scaling the game right now
        [DataMember(Name = "sharpness")] public int Sharpness;
        [DataMember(Name = "fit")] public string Fit;               // AspectRatio or Fullscreen
        [DataMember(Name = "target")] public int Target;            // adaptive frame gen target fps
        [DataMember(Name = "perf")] public bool Perf;               // frame gen performance mode
        [DataMember(Name = "fps")] public bool Fps;                 // its own FPS counter
        [DataMember(Name = "sync")] public string Sync;             // OFF, DEFAULT, VSYNC1
        [DataMember(Name = "capture")] public string Capture;       // DXGI or WGC
    }

    [DataContract]
    public sealed class ReleaseState
    {
        [DataMember(Name = "cached")] public string Cached;         // newest downloaded version, or null
        [DataMember(Name = "latest")] public string Latest;         // newest on GitHub, or null when unknown
        [DataMember(Name = "phase")] public string Phase;           // "", "downloading", "unpacking", "failed"
        [DataMember(Name = "progress")] public double Progress;     // 0..1
    }

    [DataContract]
    public sealed class Request
    {
        [DataMember(Name = "id")] public long Id;
        [DataMember(Name = "cmd")] public string Cmd;               // borderless, install, remove, repair, putback, keep, set, download, lossless, lsset, refresh, quit
        [DataMember(Name = "on")] public bool On;
        [DataMember(Name = "upscaler")] public string Upscaler;
        [DataMember(Name = "frameGen")] public string FrameGen;
        [DataMember(Name = "lsFrameGen")] public string LsFrameGen;
        [DataMember(Name = "lsFlow")] public int LsFlow;
        [DataMember(Name = "lsScaling")] public string LsScaling;
        [DataMember(Name = "stats")] public string Stats;
        [DataMember(Name = "lsKey")] public string LsKey;
        [DataMember(Name = "overlay")] public string Overlay;   // overlay size: 1, 1.5, 2
        [DataMember(Name = "latency")] public string Latency;   // game, antilag2, xell, latencyflex, reflexoff
        [DataMember(Name = "fgMulti")] public int FgMulti;      // 2, 3 or 4
        [DataMember(Name = "fgInput")] public string FgInput;   // upscaler, dlssg, fsrfg
        [DataMember(Name = "hudFix")] public string HudFix;     // on, off
        [DataMember(Name = "lsValue")] public string LsValue;
        [DataMember(Name = "exe")] public string Exe;               // install/remove for a library game instead of the one in front
    }

    [DataContract]
    public sealed class Settings
    {
        [DataMember(Name = "borderless")] public List<string> Borderless = new List<string>();  // exe paths, lower case
    }

    [DataContract]
    public sealed class PlacedFile
    {
        [DataMember(Name = "path")] public string Path;             // relative to the game folder
        [DataMember(Name = "sha256")] public string Sha256;
        [DataMember(Name = "backup")] public string Backup;         // relative to the game folder, or null
    }

    [DataContract]
    public sealed class InstallRecord
    {
        [DataMember(Name = "folder")] public string Folder;
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "proxy")] public string Proxy;
        [DataMember(Name = "files")] public List<PlacedFile> Files = new List<PlacedFile>();
        [DataMember(Name = "installed")] public long Installed;     // unix ms
        [DataMember(Name = "upscaler")] public string Upscaler = "auto";
        [DataMember(Name = "frameGen")] public string FrameGen = "off";
        [DataMember(Name = "changed")] public long Changed;         // unix ms of the last settings change
        [DataMember(Name = "stats")] public string Stats = "off";    // off, fps, simple, detailed (OptiScaler's overlay)
        [DataMember(Name = "overlay")] public string Overlay = "2";  // FpsScale: 1, 1.5 or 2
        [DataMember(Name = "latency")] public string Latency = "game"; // game, antilag2, xell, latencyflex, reflexoff
        [DataMember(Name = "fgMulti")] public int FgMulti;           // frames shown per rendered frame with XeSS frame gen (0 and 2 = 2x)
        [DataMember(Name = "fgMultiMax")] public int FgMultiMax;     // the most this card offered last time
        [DataMember(Name = "fgInput")] public string FgInput = "upscaler"; // OptiScaler's FG input: upscaler (OptiFG), dlssg, fsrfg
        [DataMember(Name = "hudFix")] public string HudFix = "on";        // [OptiFG] HUDFix: stops HUD ghosting in frame gen
        [DataMember(Name = "fgType")] public string FgType;         // fsrfg or xefg once frame generation was used here
        [DataMember(Name = "liveSeq")] public long LiveSeq;         // last command sent to the live plugin
        [DataMember(Name = "launchedAt")] public long LaunchedAt;   // start time of the run LaunchFg belongs to
        [DataMember(Name = "launchFg")] public string LaunchFg;     // frame generation the game was started with
        [DataMember(Name = "inUse")] public UsedSettings InUse;     // what the running game really uses
        [DataMember(Name = "liveChanged")] public long LiveChanged; // unix ms of the last change that reached the running game
        [DataMember(Name = "lastGood")] public UsedSettings LastGood; // settings the game ran with for a while
        [DataMember(Name = "watched")] public bool Watched;         // false for installs from before LastGood was kept
        [DataMember(Name = "crash")] public CrashNote Crash;
    }

    /// <summary>The settings a running game was started with, kept up to date as changes reach it while it runs.</summary>
    [DataContract]
    public sealed class UsedSettings
    {
        [DataMember(Name = "upscaler")] public string Upscaler;
        [DataMember(Name = "frameGen")] public string FrameGen;
        [DataMember(Name = "fgMulti")] public int FgMulti;
        [DataMember(Name = "fgInput")] public string FgInput;
        [DataMember(Name = "hudFix")] public string HudFix;
        [DataMember(Name = "latency")] public string Latency;
        [DataMember(Name = "stats")] public string Stats;
        [DataMember(Name = "overlay")] public string Overlay;
        [DataMember(Name = "fgType")] public string FgType;

        public UsedSettings Copy() { return (UsedSettings)MemberwiseClone(); }
    }

    internal static class Json
    {
        public static string Write<T>(T value)
        {
            var ser = new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, value);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static T Read<T>(string text) where T : class
        {
            try
            {
                var ser = new DataContractJsonSerializer(typeof(T));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(text))) return (T)ser.ReadObject(ms);
            }
            catch { return null; }
        }

        public static T Load<T>(string path) where T : class
        {
            try { return File.Exists(path) ? Read<T>(File.ReadAllText(path)) : null; }
            catch { return null; }
        }

        /// <summary>Writes through a temporary file so a reader never sees half a file.</summary>
        public static void Save<T>(string path, T value)
        {
            SaveText(path, Write(value));
        }

        /// <summary>Writes already-serialized JSON through a temporary file.</summary>
        public static void SaveText(string path, string text)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
    }
}
