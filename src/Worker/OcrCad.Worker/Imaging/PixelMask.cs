using System;
using System.Collections.Generic;
using SkiaSharp;

namespace OcrCad.Worker.Imaging
{
    /// <summary>Binary ink mask (true = black) with the preprocessing operators used before OCR.</summary>
    public sealed class PixelMask
    {
        public PixelMask(int width, int height)
        {
            Width = width;
            Height = height;
            Ink = new bool[width * height];
        }

        public int Width { get; private set; }
        public int Height { get; private set; }
        public bool[] Ink { get; private set; }

        public static PixelMask FromBitmap(SKBitmap bitmap)
        {
            var mask = new PixelMask(bitmap.Width, bitmap.Height);
            byte[] bytes = bitmap.Bytes;
            int stride = bytes.Length / (bitmap.Width * bitmap.Height);
            for (int i = 0, p = 0; i < mask.Ink.Length; i++, p += stride)
            {
                // Bgra8888 opaque: channel 0 is blue; ink and white differ in all channels.
                mask.Ink[i] = bytes[p] < Binarizer.BlackThreshold;
            }

            return mask;
        }

        public SKBitmap ToBitmap()
        {
            var info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var bitmap = new SKBitmap(info);
            byte[] bytes = new byte[Width * Height * 4];
            for (int i = 0, p = 0; i < Ink.Length; i++, p += 4)
            {
                byte value = Ink[i] ? (byte)0 : (byte)255;
                bytes[p] = value;
                bytes[p + 1] = value;
                bytes[p + 2] = value;
                bytes[p + 3] = 255;
            }

            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
            return bitmap;
        }

        public PixelMask Clone()
        {
            var copy = new PixelMask(Width, Height);
            Array.Copy(Ink, copy.Ink, Ink.Length);
            return copy;
        }

        public int CountInk()
        {
            int count = 0;
            for (int i = 0; i < Ink.Length; i++)
            {
                if (Ink[i]) count++;
            }

            return count;
        }

        public PixelMask Dilate(int radius)
        {
            if (radius <= 0) return Clone();

            // Separable square dilation (Chebyshev radius): horizontal pass then vertical pass in O(W*H).
            var horizontal = new bool[Ink.Length];
            var diff = new int[Math.Max(Width, Height) + 1];
            for (int y = 0; y < Height; y++)
            {
                int row = y * Width;
                bool any = false;
                for (int x = 0; x < Width; x++)
                {
                    if (!Ink[row + x]) continue;
                    any = true;
                    int x0 = x - radius < 0 ? 0 : x - radius;
                    int x1 = x + radius >= Width ? Width - 1 : x + radius;
                    diff[x0]++;
                    diff[x1 + 1]--;
                }

                if (!any) continue;
                int running = 0;
                for (int x = 0; x < Width; x++)
                {
                    running += diff[x];
                    horizontal[row + x] = running > 0;
                }

                Array.Clear(diff, 0, Width + 1);
            }

            var result = new PixelMask(Width, Height);
            for (int x = 0; x < Width; x++)
            {
                bool any = false;
                for (int y = 0; y < Height; y++)
                {
                    if (!horizontal[y * Width + x]) continue;
                    any = true;
                    int y0 = y - radius < 0 ? 0 : y - radius;
                    int y1 = y + radius >= Height ? Height - 1 : y + radius;
                    diff[y0]++;
                    diff[y1 + 1]--;
                }

                if (!any) continue;
                int running = 0;
                for (int y = 0; y < Height; y++)
                {
                    running += diff[y];
                    if (running > 0) result.Ink[y * Width + x] = true;
                }

                Array.Clear(diff, 0, Height + 1);
            }

            return result;
        }

        /// <summary>
        /// Opening with long horizontal/vertical kernels: returns a mask of pixels belonging to runs at
        /// least <paramref name="minRunLength"/> long and removes them from this mask.
        /// </summary>
        public PixelMask RemoveLongRuns(int minRunLength)
        {
            var lines = new PixelMask(Width, Height);
            if (minRunLength < 2) return lines;
            for (int y = 0; y < Height; y++)
            {
                int runStart = -1;
                for (int x = 0; x <= Width; x++)
                {
                    bool on = x < Width && Ink[y * Width + x];
                    if (on && runStart < 0) runStart = x;
                    if (!on && runStart >= 0)
                    {
                        if (x - runStart >= minRunLength)
                        {
                            for (int k = runStart; k < x; k++) lines.Ink[y * Width + k] = true;
                        }

                        runStart = -1;
                    }
                }
            }

            for (int x = 0; x < Width; x++)
            {
                int runStart = -1;
                for (int y = 0; y <= Height; y++)
                {
                    bool on = y < Height && Ink[y * Width + x];
                    if (on && runStart < 0) runStart = y;
                    if (!on && runStart >= 0)
                    {
                        if (y - runStart >= minRunLength)
                        {
                            for (int k = runStart; k < y; k++) lines.Ink[k * Width + x] = true;
                        }

                        runStart = -1;
                    }
                }
            }

            for (int i = 0; i < Ink.Length; i++)
            {
                if (lines.Ink[i]) Ink[i] = false;
            }

            return lines;
        }

        public sealed class Component
        {
            public int MinX;
            public int MinY;
            public int MaxX;
            public int MaxY;
            public int Area;
            public int Width { get { return MaxX - MinX + 1; } }
            public int Height { get { return MaxY - MinY + 1; } }
            public double FillRatio { get { return (double)Area / Math.Max(1, Width * Height); } }
        }

        public List<Component> FindComponents()
        {
            var components = new List<Component>();
            var visited = new bool[Ink.Length];
            var stack = new int[Ink.Length];
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int start = y * Width + x;
                    if (!Ink[start] || visited[start]) continue;
                    int top = 0;
                    stack[top++] = start;
                    visited[start] = true;
                    var comp = new Component { MinX = x, MaxX = x, MinY = y, MaxY = y };
                    while (top > 0)
                    {
                        int index = stack[--top];
                        int cx = index % Width;
                        int cy = index / Width;
                        comp.Area++;
                        if (cx < comp.MinX) comp.MinX = cx;
                        if (cx > comp.MaxX) comp.MaxX = cx;
                        if (cy < comp.MinY) comp.MinY = cy;
                        if (cy > comp.MaxY) comp.MaxY = cy;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int ny = cy + dy;
                            if (ny < 0 || ny >= Height) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dy == 0) continue;
                                int nx = cx + dx;
                                if (nx < 0 || nx >= Width) continue;
                                int neighbour = ny * Width + nx;
                                if (!Ink[neighbour] || visited[neighbour]) continue;
                                visited[neighbour] = true;
                                stack[top++] = neighbour;
                            }
                        }
                    }

                    components.Add(comp);
                }
            }

            return components;
        }

        /// <summary>Removes components matching a predicate; returns the number removed.</summary>
        public int RemoveComponents(Predicate<Component> predicate)
        {
            if (predicate == null) return 0;
            int removed = 0;
            var visited = new bool[Ink.Length];
            var stack = new int[Ink.Length];
            var pixels = new List<int>();
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int start = y * Width + x;
                    if (!Ink[start] || visited[start]) continue;
                    pixels.Clear();
                    int top = 0;
                    stack[top++] = start;
                    visited[start] = true;
                    var comp = new Component { MinX = x, MaxX = x, MinY = y, MaxY = y };
                    while (top > 0)
                    {
                        int index = stack[--top];
                        pixels.Add(index);
                        int cx = index % Width;
                        int cy = index / Width;
                        comp.Area++;
                        if (cx < comp.MinX) comp.MinX = cx;
                        if (cx > comp.MaxX) comp.MaxX = cx;
                        if (cy < comp.MinY) comp.MinY = cy;
                        if (cy > comp.MaxY) comp.MaxY = cy;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int ny = cy + dy;
                            if (ny < 0 || ny >= Height) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dy == 0) continue;
                                int nx = cx + dx;
                                if (nx < 0 || nx >= Width) continue;
                                int neighbour = ny * Width + nx;
                                if (!Ink[neighbour] || visited[neighbour]) continue;
                                visited[neighbour] = true;
                                stack[top++] = neighbour;
                            }
                        }
                    }

                    if (predicate(comp))
                    {
                        for (int i = 0; i < pixels.Count; i++) Ink[pixels[i]] = false;
                        removed++;
                    }
                }
            }

            return removed;
        }

        public bool AnyNear(int minX, int minY, int maxX, int maxY, PixelMask other, int margin)
        {
            int x0 = Math.Max(0, minX - margin), y0 = Math.Max(0, minY - margin);
            int x1 = Math.Min(Width - 1, maxX + margin), y1 = Math.Min(Height - 1, maxY + margin);
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    if (other.Ink[y * Width + x]) return true;
                }
            }

            return false;
        }
    }
}
