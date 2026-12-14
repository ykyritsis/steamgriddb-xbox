using System;
using System.IO;

namespace LibraryManager
{
    /// <summary>One log file per helper. When it is full it becomes "name.1" and a new one starts.</summary>
    internal static class Log
    {
        private const long MaxBytes = 512 * 1024;
        private static readonly object Gate = new object();
        private static string _path;
        private static int _writes;

        public static void Init(string path) { _path = path; }

        public static void Write(string line)
        {
            if (_path == null) return;
            lock (Gate) try
            {
                // The first line and then every hundredth looks at the size
                if (_writes++ % 100 == 0 && File.Exists(_path) && new FileInfo(_path).Length > MaxBytes)
                {
                    File.Delete(_path + ".1");
                    File.Move(_path, _path + ".1");
                }
                File.AppendAllText(_path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
