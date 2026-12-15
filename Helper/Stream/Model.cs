using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace LibraryManager.Stream
{
    /// <summary>What the Streaming tab draws, rewritten about once a second while the tab is on screen.</summary>
    [DataContract]
    internal sealed class State
    {
        [DataMember(Name = "xboxLogo")] public string XboxLogo;   // the same
        [DataMember(Name = "beat")] public long Beat;             // unix ms: the widget's alive test
        [DataMember(Name = "client")] public Client Client;
        [DataMember(Name = "hosts")] public List<Host> Hosts;
        [DataMember(Name = "host")] public string Host;           // id of the chosen PC
        [DataMember(Name = "link")] public string Link;           // none, unpaired, checking, online, offline, waking
        [DataMember(Name = "games")] public List<Game> Games;
        [DataMember(Name = "listing")] public bool Listing;       // the game list is being read right now
        [DataMember(Name = "listError")] public string ListError;
        [DataMember(Name = "stream")] public Session Stream;      // on this device, now
        [DataMember(Name = "running")] public Session Running;    // open on the PC, streamed or not
        [DataMember(Name = "busy")] public string Busy;           // starting, ending, disconnecting, reconnecting
        [DataMember(Name = "quality")] public Quality Quality;
        [DataMember(Name = "own")] public Quality Own;            // what Moonlight is set to itself
        [DataMember(Name = "screen")] public Quality Screen;      // this device's screen
        [DataMember(Name = "autoKbps")] public int AutoKbps;      // what an automatic bitrate comes to now
        [DataMember(Name = "player")] public string Player;       // the program covers in the Xbox app start
        [DataMember(Name = "noteId")] public long NoteId;
        [DataMember(Name = "note")] public string Note;
    }

    [DataContract]
    internal sealed class Client
    {
        [DataMember(Name = "logo")] public string Logo;           // file name in the art folder
        [DataMember(Name = "found")] public bool Found;
        [DataMember(Name = "path")] public string Path;
        [DataMember(Name = "version")] public string Version;
    }

    [DataContract]
    internal sealed class Host
    {
        [DataMember(Name = "id")] public string Id;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "address")] public string Address;
        [DataMember(Name = "kind")] public string Kind;           // Sunshine, Vibeshine, Apollo, GeForce Experience
        [DataMember(Name = "paired")] public bool Paired;
        [DataMember(Name = "online")] public bool Online;
        [DataMember(Name = "wake")] public bool CanWake;
        [DataMember(Name = "ms")] public int Ms;                  // how long it took to answer

        // Not for the widget
        public string[] Addresses = new string[0];
        [DataMember(Name = "port")] public int Port = 47989;
        public int Order;
        public byte[] Mac;
        public long Current;
        public bool Asked;
        public DateTime Seen;                                     // the last answer
    }

    [DataContract]
    internal sealed class Game
    {
        [DataMember(Name = "id")] public long Id;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "art")] public string Art;             // file name in the art folder
        [DataMember(Name = "hdr")] public bool Hdr;
        [DataMember(Name = "tool")] public bool Tool;             // the desktop, Steam itself: not a game
    }

    [DataContract]
    internal sealed class Session
    {
        [DataMember(Name = "id")] public long Id;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "since")] public long Since;           // unix ms
        [DataMember(Name = "host")] public string Host;
    }

    /// <summary>Zero or empty means: as set in Moonlight.</summary>
    [DataContract]
    internal sealed class Quality
    {
        [DataMember(Name = "size")] public string Size;           // "1920x1080"
        [DataMember(Name = "fps")] public int Fps;
        [DataMember(Name = "kbps")] public int Kbps;             // Automatic: goes with the size and the frame rate
        [DataMember(Name = "hdr")] public string Hdr;             // on, off
        [DataMember(Name = "stats")] public string Stats;         // on, off
        [DataMember(Name = "vrr")] public string Vrr;             // on, off

        public const int Automatic = -1;

        /// <summary>
        /// The bitrate Moonlight itself would pick (getDefaultBitrate in its streamingpreferences.cpp): so much per resolution,
        /// in step with the frame rate up to 60 and with its square root above.
        /// </summary>
        public static int Fitting(int width, int height, int fps, bool fullColour)
        {
            var steps = new[] { new[] { 640 * 360, 1 }, new[] { 854 * 480, 2 }, new[] { 1280 * 720, 5 }, new[] { 1920 * 1080, 10 }, new[] { 2560 * 1440, 20 }, new[] { 3840 * 2160, 40 } };
            var pixels = Math.Max(steps[0][0], Math.Min(steps[steps.Length - 1][0], width * height));
            var i = 1;
            while (pixels > steps[i][0]) i++;
            double size = steps[i - 1][1] + (double)(pixels - steps[i - 1][0]) / (steps[i][0] - steps[i - 1][0]) * (steps[i][1] - steps[i - 1][1]);
            var rate = (fps <= 60 ? fps : Math.Sqrt(fps / 60.0) * 60) / 30;
            return (int)Math.Round(size * (fullColour ? 2 : 1) * rate, MidpointRounding.AwayFromZero) * 1000;
        }

        /// <summary>The fitting bitrate for what is chosen here, or set in Moonlight where nothing is.</summary>
        public int Fitting()
        {
            var own = Moonlight.Own();
            var size = (string.IsNullOrEmpty(Size) ? own.Size ?? "1280x720" : Size).Split('x');
            return Fitting(int.Parse(size[0]), int.Parse(size[1]), Fps > 0 ? Fps : own.Fps > 0 ? own.Fps : 60, Moonlight.FullColour);
        }

        public string Arguments()
        {
            var a = "";
            if (!string.IsNullOrEmpty(Size)) a += " --resolution " + Size;
            if (Fps > 0) a += " --fps " + Fps;
            if (Kbps != 0) a += " --bitrate " + (Kbps == Automatic ? Fitting() : Kbps);
            if (!string.IsNullOrEmpty(Hdr)) a += Hdr == "on" ? " --hdr" : " --no-hdr";
            if (!string.IsNullOrEmpty(Stats)) a += Stats == "on" ? " --performance-overlay" : " --no-performance-overlay";
            // The normal Moonlight lets the screen follow the stream (VRR) only without V-Sync, and its frame pacing would hold frames back
            if (!string.IsNullOrEmpty(Vrr)) a += Moonlight.HasVrr ? (Vrr == "on" ? " --vrr --vsync" : " --no-vrr") : Vrr == "on" ? " --no-vsync --no-frame-pacing" : " --vsync";
            return a;
        }
    }

    /// <summary>Kept between runs, next to the program that covers start.</summary>
    [DataContract]
    internal sealed class Settings
    {
        [DataMember(Name = "host")] public string Host;
        [DataMember(Name = "client")] public string Client;       // where Moonlight was last found
        [DataMember(Name = "quality")] public Quality Quality = new Quality();
        [DataMember(Name = "macs")] public Dictionary<string, string> Macs = new Dictionary<string, string>();
    }

    [DataContract]
    internal sealed class GameList
    {
        [DataMember(Name = "at")] public long At;
        [DataMember(Name = "games")] public List<Game> Games = new List<Game>();
    }
}
