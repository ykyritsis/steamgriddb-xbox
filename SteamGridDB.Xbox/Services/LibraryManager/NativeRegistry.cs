using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// Reads HKEY_LOCAL_MACHINE. Windows lets packaged apps read it, but UWP has no registry classes of its own.
    /// </summary>
    public static class NativeRegistry
    {
        private const uint KEY_READ = 0x20019;
        private const uint KEY_WOW64_64KEY = 0x100;
        private const uint RRF_RT_REG_SZ = 2;
        private static readonly IntPtr localMachine = new IntPtr(unchecked((int)0x80000002));

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegOpenKeyExW(IntPtr key, string path, uint options, uint access, out IntPtr result);

        [DllImport("advapi32.dll")]
        private static extern int RegCloseKey(IntPtr key);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegEnumKeyExW(IntPtr key, uint index, StringBuilder name, ref uint nameLength, IntPtr reserved, IntPtr className, IntPtr classLength, IntPtr lastWrite);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegGetValueW(IntPtr key, string path, string name, uint flags, IntPtr type, byte[] data, ref uint size);

        /// <summary>Names of the keys directly below a key; empty when it does not exist.</summary>
        public static List<string> GetSubKeys(string path)
        {
            var names = new List<string>();

            if (RegOpenKeyExW(localMachine, path, 0, KEY_READ | KEY_WOW64_64KEY, out IntPtr key) != 0)
            {
                return names;
            }

            try
            {
                for (uint index = 0; ; index++)
                {
                    // Key names have at most 255 characters
                    var name = new StringBuilder(256);
                    uint length = 256;

                    if (RegEnumKeyExW(key, index, name, ref length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0)
                    {
                        return names;
                    }

                    names.Add(name.ToString());
                }
            }
            finally
            {
                RegCloseKey(key);
            }
        }

        /// <summary>A text value; empty when it does not exist.</summary>
        public static string GetText(string path, string name)
        {
            if (RegOpenKeyExW(localMachine, path, 0, KEY_READ | KEY_WOW64_64KEY, out IntPtr key) != 0)
            {
                return string.Empty;
            }

            try
            {
                uint size = 0;

                if (RegGetValueW(key, null, name, RRF_RT_REG_SZ, IntPtr.Zero, null, ref size) != 0 || size == 0)
                {
                    return string.Empty;
                }

                var data = new byte[size];

                return RegGetValueW(key, null, name, RRF_RT_REG_SZ, IntPtr.Zero, data, ref size) == 0
                    ? Encoding.Unicode.GetString(data, 0, (int)size).TrimEnd('\0')
                    : string.Empty;
            }
            finally
            {
                RegCloseKey(key);
            }
        }
    }
}
