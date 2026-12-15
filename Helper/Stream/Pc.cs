using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Xml;

namespace LibraryManager.Stream
{
    /// <summary>The PC that streams: is it there, what runs on it, and waking it.</summary>
    internal static class Pc
    {
        /// <summary>Asks the PC about itself, as every Moonlight does before signing in. Fills in what it answered.</summary>
        public static bool Ask(Host h, int timeout)
        {
            // The address that worked last time is nearly always right; the rest only when it is not, all at once
            var last = h.Address != null && h.Addresses.Contains(h.Address) ? h.Address : null;
            h.Online = last != null && Try(h, last, timeout) || h.Addresses.Where(a => a != last).Select(a => Task.Run(() => Try(h, a, timeout))).ToArray().Count(t => t.Result) > 0;
            if (!h.Online) h.Current = 0; else h.Seen = DateTime.UtcNow;
            h.Asked = true;
            return h.Online;
        }

        private static bool Try(Host h, string address, int timeout)
        {
            var clock = Stopwatch.StartNew();
            var info = Read(address, h.Port, timeout);
            // An address can belong to another PC by now
            if (info == null || !string.Equals(Value(info, "uniqueid"), h.Id, StringComparison.OrdinalIgnoreCase)) return false;
            long current;
            long.TryParse(Value(info, "currentgame"), out current);
            lock (h)
            {
                h.Address = address;
                h.Ms = (int)clock.ElapsedMilliseconds;
                h.Name = Value(info, "hostname") ?? h.Name;
                h.Kind = Kind(info);
                h.Current = current;
            }
            return true;
        }

        /// <summary>Looking up a name that is not there takes Windows far longer than any timeout of the request itself.</summary>
        private static string Resolve(string address, int timeout)
        {
            IPAddress ip;
            if (IPAddress.TryParse(address, out ip)) return address;
            var look = Dns.GetHostAddressesAsync(address);
            try { if (!look.Wait(timeout)) return null; } catch (AggregateException) { return null; }
            var found = look.Result.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            return found == null ? null : found.ToString();
        }

        private static XmlDocument Read(string address, int port, int timeout)
        {
            address = Resolve(address, timeout);
            if (address == null) return null;
            try
            {
                var r = (HttpWebRequest)WebRequest.Create(new UriBuilder("http", address, port, "serverinfo").Uri);
                r.Timeout = timeout;
                r.ReadWriteTimeout = timeout;
                r.Proxy = null;
                r.AllowAutoRedirect = false;
                r.KeepAlive = false;
                using (var a = r.GetResponse())
                using (var s = a.GetResponseStream())
                using (var x = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 100000 }))
                {
                    var d = new XmlDocument { XmlResolver = null };
                    d.Load(x);
                    return d;
                }
            }
            catch (WebException) { return null; }
            catch (IOException) { return null; }
            catch (XmlException) { return null; }
            catch (UriFormatException) { return null; }
        }

        private static string Value(XmlDocument d, string name)
        {
            var n = d.DocumentElement == null ? null : d.DocumentElement.SelectSingleNode(name);
            return n == null || n.InnerText.Length == 0 ? null : n.InnerText;
        }

        private static string Kind(XmlDocument d)
        {
            var state = Value(d, "state") ?? "";
            if (!state.StartsWith("SUNSHINE", StringComparison.OrdinalIgnoreCase)) return "GeForce Experience";
            return Value(d, "FrameLimiterSupported") != null ? "Vibeshine" : Value(d, "Permission") != null ? "Apollo" : "Sunshine";
        }

        // ------------------------------------------------------------------ waking

        [DllImport("iphlpapi.dll")] private static extern int SendARP(uint target, uint source, byte[] mac, ref int length);

        /// <summary>The network card's own address, which only a PC in the same home network tells.</summary>
        public static byte[] MacOf(string address)
        {
            try
            {
                var ip = Dns.GetHostAddresses(address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (ip == null) return null;
                var mac = new byte[6];
                var n = 6;
                return SendARP(BitConverter.ToUInt32(ip.GetAddressBytes(), 0), 0, mac, ref n) == 0 && n == 6 && mac.Any(b => b != 0) ? mac : null;
            }
            catch (SocketException) { return null; }
        }

        public static void Wake(byte[] mac)
        {
            if (mac == null || mac.Length != 6) return;
            var packet = Enumerable.Repeat((byte)255, 6).Concat(Enumerable.Range(0, 16).SelectMany(i => mac)).ToArray();
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces().Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback))
                foreach (var ip in card.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.IPv4Mask != null))
                    try
                    {
                        byte[] own = ip.Address.GetAddressBytes(), mask = ip.IPv4Mask.GetAddressBytes();
                        var all = new IPAddress(own.Select((b, i) => (byte)(b | ~mask[i])).ToArray());
                        using (var u = new UdpClient(new IPEndPoint(ip.Address, 0)))
                        {
                            u.EnableBroadcast = true;
                            foreach (var port in new[] { 9, 47009 })
                            {
                                u.Send(packet, packet.Length, new IPEndPoint(all, port));
                                u.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, port));
                            }
                        }
                    }
                    catch (SocketException) { }
        }

        public static string Text(byte[] mac) { return mac == null ? null : BitConverter.ToString(mac).Replace("-", ""); }

        public static byte[] Parse(string mac)
        {
            if (mac == null || mac.Length != 12) return null;
            try { return Enumerable.Range(0, 6).Select(i => Convert.ToByte(mac.Substring(i * 2, 2), 16)).ToArray(); }
            catch (FormatException) { return null; }
        }
    }
}
