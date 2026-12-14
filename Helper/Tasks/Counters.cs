using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LibraryManager.Tasks
{
    /// <summary>Whole-PC numbers, plus GPU and video memory per process, from Windows' own performance counters.</summary>
    internal sealed class Counters
    {
        private readonly IntPtr _query;
        private readonly IntPtr _gpuEngine, _gpuProcMem, _gpuMem, _perf, _diskIdle, _diskBytes, _net;
        private long _idle, _kernel, _user;
        private readonly double _baseMhz;
        private readonly string _luid;       // the main graphics card, as the counters spell it

        public string CpuName, GpuName;
        public double Cpu, Gpu, Ram, RamUsed, RamTotal, Vram, VramUsed, VramTotal, Ghz, Disk, DiskBps, Net;
        public readonly Dictionary<int, double> GpuByPid = new Dictionary<int, double>();
        public readonly Dictionary<int, double> VramByPid = new Dictionary<int, double>();

        public Counters()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
            {
                CpuName = ((k?.GetValue("ProcessorNameString") as string) ?? "Processor").Trim();
                _baseMhz = Convert.ToDouble(k?.GetValue("~MHz") ?? 0);
            }
            _luid = MainAdapter();
            Native.PdhOpenQuery(null, IntPtr.Zero, out _query);
            _gpuEngine = Add(@"\GPU Engine(*)\Utilization Percentage");
            _gpuProcMem = Add(@"\GPU Process Memory(*)\Dedicated Usage");
            _gpuMem = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
            _perf = Add(@"\Processor Information(_Total)\% Processor Performance");
            _diskIdle = Add(@"\PhysicalDisk(_Total)\% Idle Time");
            _diskBytes = Add(@"\PhysicalDisk(_Total)\Disk Bytes/sec");
            _net = Add(@"\Network Interface(*)\Bytes Total/sec");
            Native.PdhCollectQueryData(_query);
            Native.GetSystemTimes(out _idle, out _kernel, out _user);
        }

        private IntPtr Add(string path)
        {
            IntPtr c;
            return Native.PdhAddEnglishCounter(_query, path, IntPtr.Zero, out c) == 0 ? c : IntPtr.Zero;
        }

        /// <summary>The real graphics card with the most memory of its own (virtual displays report the card behind them).</summary>
        private string MainAdapter()
        {
            string luid = null; double best = -1;
            try
            {
                Native.IDXGIFactory1 f;
                Native.CreateDXGIFactory1(typeof(Native.IDXGIFactory1).GUID, out f);
                Native.IDXGIAdapter1 a;
                for (uint i = 0; f.EnumAdapters1(i, out a) == 0; i++)
                {
                    Native.DXGI_ADAPTER_DESC1 d;
                    a.GetDesc1(out d);
                    Marshal.ReleaseComObject(a);
                    var mb = d.DedicatedVideo.ToUInt64() / 1048576.0;
                    if ((d.Flags & 2) != 0 || mb <= best) continue;   // 2 = software renderer
                    best = mb; VramTotal = mb; GpuName = System.Text.RegularExpressions.Regex.Replace(d.Description.Trim(), "\\s+", " ");
                    luid = string.Format(CultureInfo.InvariantCulture, "luid_0x{0:x8}_0x{1:x8}", d.LuidHigh, d.LuidLow);
                }
                Marshal.ReleaseComObject(f);
            }
            catch (Exception ex) { Log.Write("graphics card not read: " + ex.Message); }
            return luid;
        }

        public void Sample()
        {
            long idle, kernel, user;
            if (Native.GetSystemTimes(out idle, out kernel, out user))
            {
                var total = (kernel - _kernel) + (user - _user);   // kernel time includes idle time
                if (total > 0) Cpu = Clamp(100.0 * (total - (idle - _idle)) / total);
                _idle = idle; _kernel = kernel; _user = user;
            }
            var m = new Native.MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX)) };
            if (Native.GlobalMemoryStatusEx(ref m))
            {
                RamTotal = m.TotalPhys / 1048576.0;
                RamUsed = (m.TotalPhys - m.AvailPhys) / 1048576.0;
                Ram = 100.0 * RamUsed / RamTotal;
            }

            Native.PdhCollectQueryData(_query);

            // Like Windows' Task Manager: a card has several engines (3D, copy, video); its load is the busiest one's.
            GpuByPid.Clear();
            var engines = new Dictionary<string, double>();
            foreach (var x in Values(_gpuEngine))
            {
                int pid; string rest; double v;
                if (!SplitPid(x.Key, out pid, out rest)) continue;
                if (_luid == null || rest.StartsWith(_luid, StringComparison.OrdinalIgnoreCase)) { engines.TryGetValue(rest, out v); engines[rest] = v + x.Value; }
                if (x.Value <= 0) continue;
                if (!GpuByPid.TryGetValue(pid, out v) || x.Value > v) GpuByPid[pid] = x.Value;
            }
            Gpu = engines.Count == 0 ? 0 : Clamp(engines.Values.Max());

            VramByPid.Clear();
            foreach (var x in Values(_gpuProcMem))
            {
                int pid; string rest; double v;
                if (!SplitPid(x.Key, out pid, out rest)) continue;
                VramByPid.TryGetValue(pid, out v);
                VramByPid[pid] = v + x.Value / 1048576.0;
            }
            VramUsed = Values(_gpuMem).Where(x => _luid == null || x.Key.StartsWith(_luid, StringComparison.OrdinalIgnoreCase)).Sum(x => x.Value) / 1048576.0;
            Vram = VramTotal > 0 ? Clamp(100.0 * VramUsed / VramTotal) : 0;

            Ghz = _baseMhz * First(_perf) / 100000.0;
            var idlePct = Values(_diskIdle);
            Disk = idlePct.Count == 0 ? 0 : Clamp(100 - idlePct[0].Value);
            DiskBps = First(_diskBytes);
            var nets = Values(_net);
            Net = nets.Count == 0 ? 0 : nets.Max(x => x.Value);   // virtual adapters repeat the real one's traffic
        }

        private static double Clamp(double v) { return double.IsNaN(v) || v < 0 ? 0 : v > 100 ? 100 : v; }
        private static double First(IntPtr counter) { var a = Values(counter); return a.Count == 0 ? 0 : a[0].Value; }

        /// <summary>"pid_1234_luid_0x..._0x..._phys_0_eng_0_engtype_3D" into 1234 and the rest.</summary>
        private static bool SplitPid(string name, out int pid, out string rest)
        {
            pid = 0; rest = null;
            if (!name.StartsWith("pid_", StringComparison.Ordinal)) return false;
            var at = name.IndexOf('_', 4);
            if (at < 0 || !int.TryParse(name.Substring(4, at - 4), out pid)) return false;
            rest = name.Substring(at + 1);
            return true;
        }

        private static List<KeyValuePair<string, double>> Values(IntPtr counter)
        {
            var list = new List<KeyValuePair<string, double>>();
            if (counter == IntPtr.Zero) return list;
            const uint AsDouble = 0x200, NoCap = 0x8000, MoreData = 0x800007D2;
            int size = 0, count;
            if (Native.PdhGetFormattedCounterArray(counter, AsDouble | NoCap, ref size, out count, IntPtr.Zero) != MoreData) return list;
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                if (Native.PdhGetFormattedCounterArray(counter, AsDouble | NoCap, ref size, out count, buf) != 0) return list;
                for (var i = 0; i < count; i++)
                {
                    var item = buf + i * 24;                        // name pointer, status, value
                    if ((uint)Marshal.ReadInt32(item, 8) > 1) continue;   // not valid data yet
                    list.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)),
                        BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16))));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return list;
        }
    }
}
