using System;
using System.Collections.Generic;
using System.Linq;

namespace OptiHelper.Companion
{
    /// <summary>Rolling frame-time statistics for the game in front, built from the frame times the live plugin reports
    /// (one sample each time the plugin's value changes, about once a second). Kept per game folder, so a new game
    /// starts empty.</summary>
    internal static class FrameStats
    {
        private const int Keep = 300;                         // about five minutes of samples
        private static string _folder;
        private static double _last = -1;
        private static readonly Queue<double> _ms = new Queue<double>();

        /// <summary>Adds the latest frame time (ms) for this game folder. Ignores zero and repeated values.</summary>
        public static void Sample(string folder, double frameMs)
        {
            if (folder != _folder) { _folder = folder; _ms.Clear(); _last = -1; }
            if (frameMs <= 0 || frameMs == _last) return;
            _last = frameMs;
            _ms.Enqueue(frameMs);
            while (_ms.Count > Keep) _ms.Dequeue();
        }

        /// <summary>Average FPS over the window, and the 1% low (the FPS of the slowest 1% of frames), or 0 when there are
        /// too few samples yet.</summary>
        public static void Get(out double avgFps, out double low1Fps, out double jitterMs)
        {
            avgFps = 0; low1Fps = 0; jitterMs = 0;
            var all = _ms.ToList();
            if (all.Count < 10) return;
            var mean = all.Average();
            avgFps = 1000.0 / mean;
            var sorted = all.OrderByDescending(x => x).ToList();
            var n = Math.Max(1, (int)Math.Ceiling(sorted.Count * 0.01));
            low1Fps = 1000.0 / sorted.Take(n).Average();
            jitterMs = Math.Sqrt(all.Average(x => (x - mean) * (x - mean)));
        }
    }
}
