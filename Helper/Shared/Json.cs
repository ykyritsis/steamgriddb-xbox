using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;

namespace LibraryManager
{
    /// <summary>The files the widget and its helpers talk through.</summary>
    internal static class Json
    {
        private static class Of<T>   // making one is slow, using one is not
        {
            public static readonly DataContractJsonSerializer Serializer = new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
        }

        public static string Write<T>(T value)
        {
            using (var ms = new MemoryStream())
            {
                Of<T>.Serializer.WriteObject(ms, value);
                return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }

        /// <summary>Null when the text is not what it should be. A file can be empty or full of zeros after a power cut.</summary>
        public static T Read<T>(string text) where T : class
        {
            try { using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(text))) return Of<T>.Serializer.ReadObject(ms) as T; }
            catch (Exception ex) when (ex is SerializationException || ex is System.Xml.XmlException || ex is FormatException || ex is OverflowException || ex is ArgumentException || ex is InvalidCastException) { return null; }
        }

        /// <summary>Null when the file is not there or cannot be read.</summary>
        public static T Load<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f)) return Read<T>(r.ReadToEnd());
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static void Save<T>(string path, T value) { SaveText(path, Write(value)); }

        /// <summary>Writes through a temporary file, so a reader never sees half of it. False when it could not be put in place.</summary>
        public static bool SaveText(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            // The widget may be reading the old file at this very moment: try again rather than lose it
            for (var i = 0; ; i++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                    return true;
                }
                catch (IOException) { if (i == 5) return false; }
                catch (UnauthorizedAccessException) { if (i == 5) return false; }
                Thread.Sleep(15);
            }
        }

        public static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
    }
}
