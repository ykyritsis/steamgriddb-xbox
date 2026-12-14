using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;

using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>
    /// Small copies of the covers on disk, so opening the widget does not unpack every full one again. A copy belongs to
    /// one version of a file: its name holds the file's path, time and size. Nothing here is needed; it is made again.
    /// </summary>
    internal static class ThumbnailCache
    {
        private static readonly string folder = Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "Covers");
        private static int tidied;

        public static async Task<string> PathForAsync(StorageFile file)
        {
            BasicProperties facts = await file.GetBasicPropertiesAsync();
            ulong hash = 14695981039346656037;

            foreach (char c in file.Path.ToUpperInvariant() + "|" + facts.DateModified.UtcTicks + "|" + facts.Size)
            {
                hash = unchecked((hash ^ c) * 1099511628211);
            }

            return Path.Combine(folder, hash.ToString("x16"));
        }

        public static async Task<InMemoryRandomAccessStream> ReadAsync(string path)
        {
            byte[] bytes = await Task.Run(() =>
            {
                try
                {
                    return File.Exists(path) ? File.ReadAllBytes(path) : null;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return null;
                }
            });

            if (bytes == null || bytes.Length == 0)
            {
                return null;
            }

            InMemoryRandomAccessStream stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);

            return stream;
        }

        public static async Task SaveAsync(string path, InMemoryRandomAccessStream small)
        {
            byte[] bytes = new byte[small.Size];
            small.Seek(0);
            await small.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            small.Seek(0);

            await Task.Run(() =>
            {
                string temporary = path + "." + Guid.NewGuid().ToString("n");

                try
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllBytes(temporary, bytes);
                    File.Delete(path);
                    File.Move(temporary, path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    System.Diagnostics.Debug.WriteLine(ex.Message);   // the next load tries again
                }

                if (Interlocked.Exchange(ref tidied, 1) == 0)
                {
                    Tidy();
                }
            });
        }

        /// <summary>Copies of covers that were replaced are never asked for again. Everything older than two months goes; what is still in use is made again.</summary>
        private static void Tidy()
        {
            try
            {
                foreach (string file in Directory.GetFiles(folder))
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(60))
                    {
                        File.Delete(file);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(ex.Message);
            }
        }
    }
}
