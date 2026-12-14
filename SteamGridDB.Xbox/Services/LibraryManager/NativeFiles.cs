using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    public class FileItem
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public bool IsFolder { get; set; }
        public long Size { get; set; }
        public DateTime Created { get; set; }
        public DateTime Modified { get; set; }

        // Shown as is by the folder browser's list
        public override string ToString() => Name;
    }

    /// <summary>
    /// Fast folder listings and file reads outside the package. These are the Win32 functions that apps with
    /// broadFileSystemAccess may call; listing a large game folder this way takes milliseconds, not seconds.
    /// </summary>
    public static class NativeFiles
    {
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
        private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
        private const int FIND_FIRST_EX_LARGE_FETCH = 2;
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_ALL = 7;
        private const uint OPEN_EXISTING = 3;
        private static readonly IntPtr invalidHandle = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FindData
        {
            public uint Attributes;
            public uint CreationLow;
            public uint CreationHigh;
            public uint AccessLow;
            public uint AccessHigh;
            public uint WriteLow;
            public uint WriteHigh;
            public uint SizeHigh;
            public uint SizeLow;
            public uint Reserved0;
            public uint Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string FileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string AlternateName;
        }

        [DllImport("api-ms-win-core-file-fromapp-l1-1-0.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileExFromAppW(string fileName, int infoLevel, out FindData data, int searchOp, IntPtr searchFilter, int flags);

        [DllImport("api-ms-win-core-file-l1-1-0.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool FindNextFileW(IntPtr handle, out FindData data);

        [DllImport("api-ms-win-core-file-l1-1-0.dll", SetLastError = true)]
        private static extern bool FindClose(IntPtr handle);

        [DllImport("api-ms-win-core-file-fromapp-l1-1-0.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileFromAppW(string fileName, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        /// <summary>
        /// Files and folders directly inside a folder. Null when the folder does not exist or cannot be read.
        /// Links to other folders are left out, so a scan can never go round in circles.
        /// </summary>
        public static List<FileItem> List(string folder)
        {
            string root = folder.TrimEnd('\\');
            IntPtr handle = FindFirstFileExFromAppW(root + "\\*", 1, out FindData data, 0, IntPtr.Zero, FIND_FIRST_EX_LARGE_FETCH);

            if (handle == invalidHandle)
            {
                return null;
            }

            var items = new List<FileItem>();

            try
            {
                do
                {
                    bool isFolder = (data.Attributes & FILE_ATTRIBUTE_DIRECTORY) != 0;

                    if (data.FileName == "." || data.FileName == ".." || (isFolder && (data.Attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0))
                    {
                        continue;
                    }

                    items.Add(CreateItem(data, root + "\\" + data.FileName));
                }
                while (FindNextFileW(handle, out data));
            }
            finally
            {
                FindClose(handle);
            }

            return items;
        }

        /// <summary>
        /// Details of one file or folder. Null when it does not exist or cannot be read.
        /// </summary>
        public static FileItem Find(string path)
        {
            IntPtr handle = FindFirstFileExFromAppW(path.TrimEnd('\\'), 1, out FindData data, 0, IntPtr.Zero, 0);

            if (handle == invalidHandle)
            {
                return null;
            }

            FindClose(handle);

            return CreateItem(data, path);
        }

        private static FileItem CreateItem(FindData data, string path) => new FileItem
        {
            Name = data.FileName,
            Path = path,
            IsFolder = (data.Attributes & FILE_ATTRIBUTE_DIRECTORY) != 0,
            Size = ((long)data.SizeHigh << 32) | data.SizeLow,
            Created = DateTime.FromFileTimeUtc(((long)data.CreationHigh << 32) | data.CreationLow),
            Modified = DateTime.FromFileTimeUtc(((long)data.WriteHigh << 32) | data.WriteLow)
        };

        public static List<string> GetDrives() => Enumerable.Range('C', 'Z' - 'C' + 1).Select(c => (char)c + ":\\").Where(FolderExists).ToList();

        /// <summary>Whether a folder is there and can be opened. Looks at its first entry only: a game folder can hold thousands.</summary>
        public static bool FolderExists(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                return false;
            }

            IntPtr handle = FindFirstFileExFromAppW(folder.TrimEnd('\\') + "\\*", 1, out FindData _, 0, IntPtr.Zero, 0);

            if (handle == invalidHandle)
            {
                return false;
            }

            FindClose(handle);

            return true;
        }

        public static bool FileExists(string path)
        {
            using (SafeFileHandle handle = Open(path))
            {
                return !handle.IsInvalid;
            }
        }

        /// <summary>
        /// Opens a file for reading without blocking programs that are writing it. Null when it cannot be opened.
        /// </summary>
        public static Stream OpenRead(string path)
        {
            SafeFileHandle handle = Open(path);

            if (handle.IsInvalid)
            {
                handle.Dispose();

                return null;
            }

            return new FileStream(handle, FileAccess.Read);
        }

        public static string ReadText(string path)
        {
            using (Stream stream = OpenRead(path))
            {
                if (stream == null)
                {
                    return null;
                }

                using (var reader = new StreamReader(stream))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        private static SafeFileHandle Open(string path) => CreateFileFromAppW(path, GENERIC_READ, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
    }
}
