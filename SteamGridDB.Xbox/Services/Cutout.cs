using System;
using System.Collections.Generic;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>Takes the plain background off a product photo, so a controller lies on the widget instead of in a white box.</summary>
    public static class Cutout
    {
        /// <summary>
        /// Clears the background in place and gives back the box around what is left: x, y, width, height. A photo
        /// without a plain background is left whole.
        /// </summary>
        /// <param name="p">BGRA, 8 bits, straight alpha.</param>
        public static int[] Clear(byte[] p, int width, int height)
        {
            int count = width * height;
            int[] whole = { 0, 0, width, height };
            List<int> edge = new List<int>();

            for (int x = 0; x < width; x++) { edge.Add(x); edge.Add(count - width + x); }
            for (int y = 0; y < height; y++) { edge.Add(y * width); edge.Add(y * width + width - 1); }

            int clear = 0;
            foreach (int i in edge) if (p[i * 4 + 3] < 32) clear++;

            bool[] gone = new bool[count];

            if (clear * 2 > edge.Count)
            {
                for (int i = 0; i < count; i++) gone[i] = p[i * 4 + 3] < 32;
            }
            else
            {
                // The middle value of each colour along the edge: a corner of the controller or a logo does not move it
                int[] back = new int[3];
                for (int c = 0; c < 3; c++)
                {
                    int[] values = new int[edge.Count];
                    for (int k = 0; k < values.Length; k++) values[k] = p[edge[k] * 4 + c];
                    Array.Sort(values);
                    back[c] = values[values.Length / 2];
                }

                // How even the background is decides how much may count as background: little on pure white, where the
                // controller may well be white too, more on a table top
                int[] spread = new int[edge.Count];
                for (int k = 0; k < spread.Length; k++) spread[k] = Far(p, edge[k], back);
                Array.Sort(spread);
                int near = 9 + 2 * spread[spread.Length * 3 / 4];
                if (near > 45) return whole;

                Queue<int> todo = new Queue<int>();
                int plain = 0;
                foreach (int i in edge)
                {
                    if (Far(p, i, back) >= near) continue;
                    plain++;
                    if (!gone[i]) { gone[i] = true; todo.Enqueue(i); }
                }

                if (plain * 10 < edge.Count * 7) return whole;

                while (todo.Count > 0)
                {
                    int i = todo.Dequeue(), x = i % width;
                    if (x > 0) Visit(p, i, i - 1, back, near, gone, todo);
                    if (x < width - 1) Visit(p, i, i + 1, back, near, gone, todo);
                    if (i >= width) Visit(p, i, i - width, back, near, gone, todo);
                    if (i < count - width) Visit(p, i, i + width, back, near, gone, todo);
                }

                // Pixels on the outline are part background: fade them by how much of it they hold
                for (int i = 0; i < count; i++)
                {
                    int x = i % width;
                    if (gone[i] || !((x > 0 && gone[i - 1]) || (x < width - 1 && gone[i + 1]) || (i >= width && gone[i - width]) || (i < count - width && gone[i + width]))) continue;
                    p[i * 4 + 3] = (byte)Math.Min(255, 60 + Far(p, i, back) * 2);
                }
            }

            // Keep the biggest piece only: receivers, cables and captions lie next to it
            int[] piece = new int[count];
            int best = 0, bestSize = 0, pieces = 0;
            int[] box = whole;
            Stack<int> open = new Stack<int>();

            for (int start = 0; start < count; start++)
            {
                if (gone[start] || piece[start] != 0) continue;
                int size = 0, left = width, right = 0, top = height, bottom = 0;
                piece[start] = ++pieces;
                open.Push(start);
                while (open.Count > 0)
                {
                    int i = open.Pop(), x = i % width, y = i / width;
                    size++;
                    left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    if (x > 0) Join(i - 1, gone, piece, pieces, open);
                    if (x < width - 1) Join(i + 1, gone, piece, pieces, open);
                    if (i >= width) Join(i - width, gone, piece, pieces, open);
                    if (i < count - width) Join(i + width, gone, piece, pieces, open);
                }
                if (size > bestSize) { bestSize = size; best = pieces; box = new[] { left, top, right - left + 1, bottom - top + 1 }; }
            }

            // Nearly nothing left means the controller has the colour of the background
            if (bestSize * 12 < count) return whole;

            for (int i = 0; i < count; i++)
            {
                if (piece[i] != best) { p[i * 4] = p[i * 4 + 1] = p[i * 4 + 2] = p[i * 4 + 3] = 0; }
            }

            return box;
        }

        private static void Visit(byte[] p, int from, int i, int[] back, int near, bool[] gone, Queue<int> todo)
        {
            if (gone[i]) return;
            int far = Far(p, i, back);
            // A soft shadow is the background's own colour getting darker very gradually
            if (far < near || (far < 60 && Math.Abs(p[from * 4] - p[i * 4]) < 3 && Math.Abs(p[from * 4 + 1] - p[i * 4 + 1]) < 3 && Math.Abs(p[from * 4 + 2] - p[i * 4 + 2]) < 3))
            {
                gone[i] = true;
                todo.Enqueue(i);
            }
        }

        private static void Join(int i, bool[] gone, int[] piece, int number, Stack<int> open)
        {
            if (gone[i] || piece[i] != 0) return;
            piece[i] = number;
            open.Push(i);
        }

        private static int Far(byte[] p, int i, int[] back)
        {
            return Math.Max(Math.Abs(p[i * 4] - back[0]), Math.Max(Math.Abs(p[i * 4 + 1] - back[1]), Math.Abs(p[i * 4 + 2] - back[2])));
        }
    }
}
