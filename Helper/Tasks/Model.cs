using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace LibraryManager.Tasks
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
}
