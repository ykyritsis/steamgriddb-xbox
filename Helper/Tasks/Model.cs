using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace TaskWidget.Agent
{
    /// <summary>What the widget draws, rewritten about once a second. Short keys: it is written a lot.</summary>
    [DataContract]
    public sealed class State
    {
        [DataMember(Name = "beat")] public long Beat;             // unix ms: the widget's alive test
        [DataMember(Name = "cpu")] public double Cpu;             // percent
        [DataMember(Name = "gpu")] public double Gpu;
        [DataMember(Name = "ram")] public double Ram;
        [DataMember(Name = "vram")] public double Vram;
        [DataMember(Name = "disk")] public double Disk;
        [DataMember(Name = "net")] public double Net;             // bytes per second
        [DataMember(Name = "diskBps")] public double DiskBps;
        [DataMember(Name = "ramUsed")] public double RamUsed;     // MB
        [DataMember(Name = "ramTotal")] public double RamTotal;
        [DataMember(Name = "vramUsed")] public double VramUsed;
        [DataMember(Name = "vramTotal")] public double VramTotal;
        [DataMember(Name = "ghz")] public double Ghz;
        [DataMember(Name = "cpuName")] public string CpuName;
        [DataMember(Name = "gpuName")] public string GpuName;
        [DataMember(Name = "apps")] public int Apps;
        [DataMember(Name = "processes")] public int Processes;
        [DataMember(Name = "history")] public Dictionary<string, double[]> History;   // last minute, oldest first
        [DataMember(Name = "rows")] public List<Row> Rows;
        [DataMember(Name = "noteId")] public long NoteId;         // result of the last command
        [DataMember(Name = "note")] public string Note;
    }

    /// <summary>One app or background program: every process that belongs to it, added up.</summary>
    [DataContract]
    public sealed class Row
    {
        [DataMember(Name = "k")] public string Key;
        [DataMember(Name = "n")] public string Name;
        [DataMember(Name = "e")] public string Exe;               // file name, for search
        [DataMember(Name = "i")] public string Icon;              // file name under Agent\icons
        [DataMember(Name = "c")] public double Cpu;
        [DataMember(Name = "g")] public double Gpu;
        [DataMember(Name = "m")] public double Ram;               // MB
        [DataMember(Name = "v")] public double Vram;              // MB
        [DataMember(Name = "a")] public bool App;                 // has a window
        [DataMember(Name = "x")] public int Count;                // processes
        [DataMember(Name = "p")] public string Priority;          // idle, below, normal, above, high, realtime
        [DataMember(Name = "s")] public bool System;              // part of Windows: not offered for ending
    }

    [DataContract]
    public sealed class Request
    {
        [DataMember(Name = "id")] public long Id;
        [DataMember(Name = "cmd")] public string Cmd;             // end, priority, quit
        [DataMember(Name = "key")] public string Key;
        [DataMember(Name = "value")] public string Value;
    }

    internal static class Json
    {
        private static readonly DataContractJsonSerializerSettings Settings = new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true };

        public static void Save<T>(string path, T value)
        {
            var tmp = path + ".tmp";
            using (var fs = File.Create(tmp)) new DataContractJsonSerializer(typeof(T), Settings).WriteObject(fs, value);
            // The widget may be reading the old file at this very moment: try again rather than lose the tick.
            for (var i = 0; ; i++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                    return;
                }
                catch (IOException) { if (i == 5) return; }
                catch (UnauthorizedAccessException) { if (i == 5) return; }
                System.Threading.Thread.Sleep(15);
            }
        }

        public static T Read<T>(string text) where T : class
        {
            try { using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(text))) return (T)new DataContractJsonSerializer(typeof(T), Settings).ReadObject(ms); }
            catch (SerializationException) { return null; }
        }

        public static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
    }
}
