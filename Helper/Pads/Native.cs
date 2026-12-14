using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

using Microsoft.Win32.SafeHandles;

namespace LibraryManager.Pads
{
    /// <summary>Windows' device list, and the requests XInput itself sends to a controller's driver.</summary>
    internal static class Native
    {
        internal static readonly Guid Xusb = new Guid("EC87F1E3-C13B-4100-B5F7-8B84D54260CB"), Hid = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");

        // ------------------------------------------------------------------ the device list

        internal sealed class Interface { public string Path; public uint Node; }

        /// <summary>What is connected now and offers the interface.</summary>
        internal static List<Interface> Connected(Guid kind)
        {
            var found = new List<Interface>();
            var set = SetupDiGetClassDevsW(ref kind, null, IntPtr.Zero, 0x12);   // present, with this interface
            if (set == new IntPtr(-1)) return found;
            try
            {
                var one = new SP_DEVICE_INTERFACE_DATA { Size = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                for (var i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref kind, i, ref one); i++)
                {
                    int size;
                    SetupDiGetDeviceInterfaceDetailW(set, ref one, IntPtr.Zero, 0, out size, IntPtr.Zero);
                    if (size <= 4) continue;
                    var text = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.WriteInt32(text, IntPtr.Size == 8 ? 8 : 6);
                        var node = new SP_DEVINFO_DATA { Size = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                        if (SetupDiGetDeviceInterfaceDetailW(set, ref one, text, size, out size, ref node)) found.Add(new Interface { Path = Marshal.PtrToStringUni(text + 4), Node = node.Node });
                    }
                    finally { Marshal.FreeHGlobal(text); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return found;
        }

        internal static uint Parent(uint node) { uint up; return CM_Get_Parent(out up, node, 0) == 0 ? up : 0; }

        internal static string Id(uint node)
        {
            var sb = new StringBuilder(400);
            return CM_Get_Device_IDW(node, sb, sb.Capacity, 0) == 0 ? sb.ToString() : "";
        }

        internal static readonly PropertyKey
            Name = new PropertyKey("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14),
            Service = new PropertyKey("A45C254E-DF1C-4EFD-8020-67D146A850E0", 6),
            BusName = new PropertyKey("540B947E-8B40-45BC-A8A2-6A0B894CBDA2", 4),
            Container = new PropertyKey("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C", 2),
            Battery = new PropertyKey("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);   // what Windows' own Bluetooth page shows

        internal static byte[] Property(uint node, PropertyKey key)
        {
            int type, size = 0;
            CM_Get_DevNode_PropertyW(node, ref key, out type, null, ref size, 0);
            if (size <= 0) return null;
            var value = new byte[size];
            return CM_Get_DevNode_PropertyW(node, ref key, out type, value, ref size, 0) == 0 ? value : null;
        }

        internal static string Text(uint node, PropertyKey key)
        {
            var value = Property(node, key);
            return value == null ? "" : Encoding.Unicode.GetString(value).TrimEnd('\0').Trim();
        }

        // ------------------------------------------------------------------ devices

        internal static SafeFileHandle Open(string path, bool talk, bool overlapped = false)
        {
            return CreateFileW(path, talk ? 0xC0000000 : 0, 3, IntPtr.Zero, 3, overlapped ? 0x40000000 : 0x80, IntPtr.Zero);
        }

        /// <summary>One request to an Xbox controller's driver. Null when it was refused.</summary>
        internal static byte[] Ask(SafeFileHandle pad, uint code, byte[] send, int answer)
        {
            var back = new byte[Math.Max(answer, 1)];
            int got;
            return DeviceIoControl(pad, code, send, send.Length, answer == 0 ? null : back, answer, out got, IntPtr.Zero) ? back : null;
        }

        internal struct HidFacts { public bool IsPad; public int Vendor, Product, ReportSize; public string Name; }

        internal static HidFacts Facts(string path)
        {
            var facts = new HidFacts();
            using (var h = Open(path, false))
            {
                if (h.IsInvalid) return facts;
                IntPtr data;
                if (!HidD_GetPreparsedData(h, out data)) return facts;
                var caps = new short[32];   // usage, usage page, input report length, ...
                HidP_GetCaps(data, caps);
                HidD_FreePreparsedData(data);
                facts.IsPad = caps[1] == 1 && (caps[0] == 4 || caps[0] == 5);
                if (!facts.IsPad) return facts;
                facts.ReportSize = (ushort)caps[2];
                var id = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                if (HidD_GetAttributes(h, ref id)) { facts.Vendor = id.Vendor; facts.Product = id.Product; }
                var name = new byte[252];
                if (HidD_GetProductString(h, name, name.Length)) facts.Name = Encoding.Unicode.GetString(name).Split('\0')[0].Trim();
            }
            return facts;
        }

        [StructLayout(LayoutKind.Sequential)] private struct SP_DEVICE_INTERFACE_DATA { public int Size; public Guid Kind; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] private struct SP_DEVINFO_DATA { public int Size; public Guid Class; public uint Node; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] private struct HIDD_ATTRIBUTES { public int Size; public ushort Vendor, Product, Version; }
        [StructLayout(LayoutKind.Sequential)] internal struct PropertyKey { public Guid Set; public int Number; public PropertyKey(string set, int number) { Set = new Guid(set); Number = number; } }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SetupDiGetClassDevsW(ref Guid kind, string enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr node, ref Guid kind, int index, ref SP_DEVICE_INTERFACE_DATA one);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA one, IntPtr text, int size, out int needed, IntPtr node);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA one, IntPtr text, int size, out int needed, ref SP_DEVINFO_DATA node);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Parent(out uint parent, uint node, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_IDW(uint node, StringBuilder id, int size, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out int type, byte[] value, ref int size, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string path, uint access, int share, IntPtr security, int how, int flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] send, int sendSize, byte[] back, int backSize, out int got, IntPtr overlapped);
        [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);
        [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, [Out] short[] caps);
        [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(SafeFileHandle device, ref HIDD_ATTRIBUTES id);
        [DllImport("hid.dll")] private static extern bool HidD_GetProductString(SafeFileHandle device, byte[] text, int size);
    }
}
