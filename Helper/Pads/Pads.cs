using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Threading;

using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace LibraryManager.Pads
{
    [DataContract]
    internal sealed class Pad
    {
        [DataMember(Name = "key")] public string Key;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "art")] public string Art;              // a picture in the widget's Assets\Pads
        [DataMember(Name = "link")] public string Link;            // Bluetooth, Wireless, USB, Built in, Virtual
        [DataMember(Name = "player")] public int Player;           // 1 to 4; 0 when games do not number the controller
        [DataMember(Name = "battery")] public int Battery = -1;    // percent
        [DataMember(Name = "level")] public int Level = -1;        // 0 empty to 3 full, when that is all the controller tells
        [DataMember(Name = "charging")] public bool Charging;
        [DataMember(Name = "xbox")] public bool Xbox;              // games see an Xbox controller: it has a number and shakes on request

        // Not sent
        public string Path;
        public uint Node, Bluetooth;
        public byte Index;
        [DataMember(Name = "vendor")] public int Vendor;
        [DataMember(Name = "product")] public int Product;
        public int ReportSize;
        public DateTime Read = DateTime.MinValue;
        public int Reading, Shaking;
    }

    /// <summary>
    /// The connected controllers. Controllers games see as Xbox ones are asked the way XInput asks them, through their
    /// driver: a controller keeps its player number in its own light, and XInput reads it from there whenever a game
    /// starts. Changing the light is therefore all it takes to change the order; no reconnecting, no administrator.
    /// </summary>
    internal sealed class PadList
    {
        private readonly Dictionary<string, Pad> _known = new Dictionary<string, Pad>();
        private readonly HashSet<string> _others = new HashSet<string>();
        private static string HandheldArt = "";
        private static readonly string Handheld = Model();

        private const uint Information = 0x80006000, Light = 0x8000E008, BatteryState = 0x8000E018, SetState = 0x8000A010;

        internal List<Pad> Look()
        {
            var now = new List<Pad>();
            var present = new HashSet<string>();

            foreach (var i in Native.Connected(Native.Xusb))
            {
                present.Add(i.Path);
                using (var h = Native.Open(i.Path, true))
                {
                    if (h.IsInvalid) continue;
                    var facts = Native.Ask(h, Information, new byte[0], 12);
                    // A wireless receiver speaks for up to four controllers
                    var count = facts == null ? 1 : Math.Max(1, Math.Min(4, (int)facts[2]));
                    for (byte n = 0; n < count; n++)
                    {
                        var light = Native.Ask(h, Light, new byte[] { 1, 1, n }, 3);
                        if (light == null) continue;   // nothing at this place of the receiver
                        var key = i.Path + "|" + n;
                        Pad p;
                        if (!_known.TryGetValue(key, out p))
                        {
                            p = new Pad { Key = key, Path = i.Path, Node = i.Node, Index = n, Xbox = true };
                            if (facts != null) { p.Vendor = BitConverter.ToUInt16(facts, 8); p.Product = BitConverter.ToUInt16(facts, 10); }
                            Describe(p);
                            _known[key] = p;
                        }
                        p.Player = light[2] >= 2 && light[2] <= 5 ? light[2] - 1 : light[2] >= 6 && light[2] <= 9 ? light[2] - 5 : 0;
                        ReadBattery(p, h);
                        now.Add(p);
                    }
                }
            }

            foreach (var i in Native.Connected(Native.Hid))
            {
                present.Add(i.Path);
                if (_others.Contains(i.Path) || Regex.IsMatch(i.Path, "[&_]ig_", RegexOptions.IgnoreCase)) continue;   // the second face of an Xbox controller
                Pad p;
                if (!_known.TryGetValue(i.Path, out p))
                {
                    var f = Native.Facts(i.Path);
                    if (!f.IsPad) { _others.Add(i.Path); continue; }
                    p = new Pad { Key = i.Path, Path = i.Path, Node = i.Node, Vendor = f.Vendor, Product = f.Product, ReportSize = f.ReportSize, Name = f.Name };
                    Describe(p);
                    _known[i.Path] = p;
                }
                ReadBattery(p, null);
                now.Add(p);
            }

            foreach (var gone in _known.Where(k => !present.Contains(k.Value.Path)).Select(k => k.Key).ToList()) _known.Remove(gone);
            _others.IntersectWith(present);
            return now.OrderBy(p => p.Player == 0 ? 9 : p.Player).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // ------------------------------------------------------------------ name and connection

        private static void Describe(Pad p)
        {
            string reported = "", link = "USB";
            var inside = false;
            uint n = p.Node;
            for (var up = 0; n != 0 && up < 8; n = Native.Parent(n), up++)
            {
                var id = Native.Id(n);
                if (id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase))
                {
                    // Its services hang below the device (low energy) or next to it (classic); the device has the battery
                    link = "Bluetooth";
                    if (id.IndexOf("\\DEV_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    p.Bluetooth = n;
                    reported = Native.Text(n, Native.Name);
                    break;
                }
                if (link == "Bluetooth") break;
                if (up == 0) { var c = Native.Property(n, Native.Container); inside = c != null && c.Length == 16 && new Guid(c) == new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF"); }
                if (Native.Text(n, Native.Service).StartsWith("ViGEm", StringComparison.OrdinalIgnoreCase)) { link = "Virtual"; break; }
                if (reported.Length == 0) reported = Native.Text(n, Native.BusName);
            }
            if (p.Vendor == 0)
            {
                var m = Regex.Match(p.Path, @"vid[_&](?:0[12])?([0-9a-f]{4})[_&]pid[_&]([0-9a-f]{4})", RegexOptions.IgnoreCase);
                if (m.Success) { p.Vendor = Convert.ToInt32(m.Groups[1].Value, 16); p.Product = Convert.ToInt32(m.Groups[2].Value, 16); }
            }
            if (link == "USB" && p.Vendor == 0x045E && (p.Product == 0x0719 || p.Product == 0x0291 || p.Product == 0x02E6 || p.Product == 0x02FE)) link = "Wireless";
            // A handheld's own controls are wired inside, and say they are an Xbox 360 controller. So do many others when
            // plugged in, but those still tell their maker
            if (link == "USB" && Handheld != null && (inside || p.Vendor == 0x0B05 && !Models.Knows(p.Vendor, p.Product) || p.Vendor == 0x17EF || p.Vendor == 0x0DB0 || p.Vendor == 0x28DE && !Models.Knows(p.Vendor, p.Product) || p.Vendor == 0x045E && p.Product == 0x028E && !Models.SaysOther(reported)))
            {
                p.Link = "Built in";
                p.Name = Handheld + " controls";
                p.Art = HandheldArt;
                return;
            }
            p.Link = link;
            if (reported.Length == 0 || reported == "Controller") reported = p.Name;   // what the controller itself says
            p.Name = Models.Name(p.Vendor, p.Product, reported, link == "Bluetooth");
            p.Art = Models.Picture(p.Name, p.Vendor, p.Product);
            if (link == "Virtual" && (p.Vendor == 0x045E || p.Vendor == 0x054C)) p.Name = "Virtual " + (p.Vendor == 0x054C ? "PlayStation" : "Xbox") + " controller";
        }

        /// <summary>The handheld's name, or null on other PCs.</summary>
        private static string Model()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
                {
                    var text = k == null ? "" : k.GetValue("SystemManufacturer") + " " + k.GetValue("SystemProductName") + " " + k.GetValue("SystemFamily") + " " + k.GetValue("SystemVersion");
                    HandheldArt = Models.Handheld(text);
                    foreach (var known in new[] { "Ally", "Legion Go", "Claw", "Steam Deck" }) if (Regex.IsMatch(text, @"\b" + known + @"\b", RegexOptions.IgnoreCase)) return known;
                    return Regex.IsMatch(text, @"\b(Jupiter|Galileo)\b", RegexOptions.IgnoreCase) ? "Steam Deck" : null;
                }
            }
            catch (Exception) { return null; }
        }

        // ------------------------------------------------------------------ battery

        private static void ReadBattery(Pad p, SafeFileHandle h)
        {
            if (DateTime.UtcNow - p.Read < TimeSpan.FromSeconds(p.Battery < 0 && p.Level < 0 ? 4 : 15)) return;
            p.Read = DateTime.UtcNow;
            if (p.Link == "Virtual") return;
            if (p.Link == "Built in")
            {
                // They have none of their own: the handheld's
                var power = System.Windows.Forms.SystemInformation.PowerStatus;
                p.Battery = power.BatteryLifePercent > 1 ? -1 : (int)Math.Round(power.BatteryLifePercent * 100);
                p.Charging = power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
                return;
            }
            if (p.Bluetooth != 0)
            {
                var percent = Native.Property(p.Bluetooth, Native.Battery);
                if (percent != null && percent.Length == 1 && percent[0] <= 100) { p.Battery = percent[0]; return; }
            }
            if (p.Xbox)
            {
                var b = Native.Ask(h, BatteryState, new byte[] { 2, 1, p.Index, 0 }, 4);   // version 1.2, gamepad
                if (b != null && (b[2] == 2 || b[2] == 3)) p.Level = Math.Min((int)b[3], 3);
                return;
            }
            if (p.Vendor == 0x054C && Interlocked.Exchange(ref p.Reading, 1) == 0) ThreadPool.QueueUserWorkItem(_ => { try { ReadSony(p); } catch (Exception) { } finally { p.Reading = 0; } });
        }

        /// <summary>PlayStation controllers tell their battery in every report. One is read along with whatever else reads them.</summary>
        private static void ReadSony(Pad p)
        {
            if (p.ReportSize < 10) return;
            using (var h = Native.Open(p.Path, true, true))
            {
                if (h.IsInvalid) return;
                using (var s = new FileStream(h, FileAccess.ReadWrite, 1, true))
                {
                    var r = new byte[p.ReportSize];
                    if (!s.ReadAsync(r, 0, r.Length).Wait(1500)) return;
                    bool dual = p.Product == 0x0CE6 || p.Product == 0x0DF2, cable = p.Link != "Bluetooth";
                    var at = r[0] == 1 && cable ? (dual ? 53 : 30) : r[0] == 0x31 && dual ? 54 : r[0] == 0x11 && !dual ? 32 : -1;
                    if (at < 0 || at >= r.Length) return;   // the short report, which says nothing about it
                    var level = r[at] & 15;
                    if (dual) { var state = r[at] >> 4; p.Charging = state == 1; p.Battery = state == 2 ? 100 : Math.Min(level * 10 + 5, 100); }
                    else { p.Charging = (r[at] & 16) != 0 && level < 11; p.Battery = level >= 10 ? 100 : level * 10 + 5; }
                }
            }
        }

        // ------------------------------------------------------------------ what the tab can do

        /// <summary>Two strong shakes, so the player finds out which controller this is. False when its driver refused.</summary>
        internal static bool Buzz(Pad p)
        {
            if (Interlocked.Exchange(ref p.Shaking, 1) == 1) return true;   // still at it
            try
            {
                using (var h = Native.Open(p.Path, true))
                {
                    if (h.IsInvalid) return false;
                    var ok = true;
                    for (var shake = 0; shake < 2; shake++)
                    {
                        // Told again and again: whatever else talks to the controller may set it to nothing in between
                        for (var i = 0; i < 10; i++) { ok &= Native.Ask(h, SetState, new byte[] { p.Index, 0, 255, 255, 2 }, 0) != null; Thread.Sleep(40); }
                        Native.Ask(h, SetState, new byte[] { p.Index, 0, 0, 0, 2 }, 0);
                        if (shake == 0) Thread.Sleep(200);
                    }
                    return ok;
                }
            }
            finally { p.Shaking = 0; }
        }

        /// <summary>Gives a controller a player number. Whoever had it gets this one's, so no number is used twice.</summary>
        internal static bool SetPlayer(Pad p, int player, IEnumerable<Pad> all)
        {
            var other = all.FirstOrDefault(x => x != p && x.Xbox && x.Player == player);
            var from = p.Player;
            if (!SetLight(p, player)) return false;
            if (other == null || from == 0 || SetLight(other, from)) return true;
            SetLight(p, from);   // the other one refused: back to how it was
            return false;
        }

        private static bool SetLight(Pad p, int player)
        {
            using (var h = Native.Open(p.Path, true))
            {
                if (h.IsInvalid || Native.Ask(h, SetState, new byte[] { p.Index, (byte)(player + 5), 0, 0, 1 }, 0) == null) return false;
                var light = Native.Ask(h, Light, new byte[] { 1, 1, p.Index }, 3);
                return light != null && (light[2] == player + 5 || light[2] == player + 1);
            }
        }
    }
}
