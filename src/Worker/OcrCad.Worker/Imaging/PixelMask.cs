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

        /// <summary>Removes components matching a predicate; returns the number removed. Pixels of removed components are recorded into <paramref name="recordRemoved"/> when given.</summary>
        public int RemoveComponents(Predicate<Component> predicate, PixelMask recordRemoved = null)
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
                        for (int i = 0; i < pixels.Count; i++)
                        {
                            Ink[pixels[i]] = false;
                            if (recordRemoved != null) recordRemoved.Ink[pixels[i]] = true;
                        }

                        removed++;
                    }
                }
            }

            return removed;
        }

        /// <summary>
        /// True when the component is a closed outline whose enclosed hole is triangular (leader
        /// arrowhead drawn as three strokes). Glyph holes such as o/e/a fail the linear width ramp test.
        /// </summary>
        public bool IsTriangularOutline(Component c, int gapClosePx = 1)
        {
            if (c == null || c.Width < 4 || c.Height < 4) return false;
            int w = c.Width;
            int h = c.Height;
            int radius = gapClosePx < 0 ? 0 : gapClosePx;
            int pad = radius + 1;
            int pw = w + pad * 2;
            int ph = h + pad * 2;
            int total = pw * ph;

            // Morphological closing (dilate then erode) closes stroke-width slits cut by a removed
            // leader line without shrinking the enclosed hole.
            var dilated = new bool[total];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (!IsInk(c, x, y)) continue;
                    int cy = y + pad;
                    int cx = x + pad;
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        int yy = cy + dy;
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            dilated[yy * pw + (cx + dx)] = true;
                        }
                    }
                }
            }

            var closed = new bool[total];
            for (int y = 0; y < ph; y++)
            {
                for (int x = 0; x < pw; x++)
                {
                    if (!dilated[y * pw + x]) continue;
                    bool all = true;
                    for (int dy = -radius; dy <= radius && all; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= ph)
                        {
                            all = false;
                            break;
                        }

                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            int xx = x + dx;
                            if (xx < 0 || xx >= pw || !dilated[yy * pw + xx])
                            {
                                all = false;
                                break;
                            }
                        }
                    }

                    closed[y * pw + x] = all;
                }
            }

            var outside = new bool[total];
            var queue = new int[total];
            int head = 0;
            int tail = 0;
            for (int x = 0; x < pw; x++)
            {
                EnqueueOutside(x, 0, pw, closed, outside, queue, ref tail);
                EnqueueOutside(x, ph - 1, pw, closed, outside, queue, ref tail);
            }

            for (int y = 0; y < ph; y++)
            {
                EnqueueOutside(0, y, pw, closed, outside, queue, ref tail);
                EnqueueOutside(pw - 1, y, pw, closed, outside, queue, ref tail);
            }

            while (head < tail)
            {
                int i = queue[head++];
                int x = i % pw;
                int y = i / pw;
                if (x > 0) EnqueueOutside(x - 1, y, pw, closed, outside, queue, ref tail);
                if (x < pw - 1) EnqueueOutside(x + 1, y, pw, closed, outside, queue, ref tail);
                if (y > 0) EnqueueOutside(x, y - 1, pw, closed, outside, queue, ref tail);
                if (y < ph - 1) EnqueueOutside(x, y + 1, pw, closed, outside, queue, ref tail);
            }

            int hx0 = int.MaxValue, hx1 = -1, hy0 = int.MaxValue, hy1 = -1;
            int hole = 0;
            for (int y = 0; y < ph; y++)
            {
                for (int x = 0; x < pw; x++)
                {
                    int i = y * pw + x;
                    if (outside[i] || closed[i]) continue;
                    hole++;
                    if (x < hx0) hx0 = x;
                    if (x > hx1) hx1 = x;
                    if (y < hy0) hy0 = y;
                    if (y > hy1) hy1 = y;
                }
            }

            if (hole < 16 || hole < 0.15 * w * h) return false;
            int holeW = hx1 - hx0 + 1;
            int holeH = hy1 - hy0 + 1;
            if (holeW < 0.4 * w || holeH < 0.4 * h || holeH < 4) return false;

            int rows = holeH;
            var widths = new int[rows];
            for (int y = hy0; y <= hy1; y++)
            {
                int rowW = 0;
                for (int x = hx0; x <= hx1; x++)
                {
                    int i = y * pw + x;
                    if (!outside[i] && !closed[i]) rowW++;
                }

                widths[y - hy0] = rowW;
            }

            double upError = RampError(widths, false);
            double downError = RampError(widths, true);
            // Closed triangle holes stay near a linear ramp (~0.17 after 4 px gap closing);
            // glyph holes (o, e, a, A, ...) are far from linear (>= 0.77 in calibration).
            return Math.Min(upError, downError) <= 0.35;
        }

        private bool IsInk(Component c, int x, int y)
        {
            int px = c.MinX + x;
            int py = c.MinY + y;
            if (px < 0 || py < 0 || px >= Width || py >= Height) return false;
            return Ink[py * Width + px];
        }

        private static void EnqueueOutside(int x, int y, int w, bool[] barrier, bool[] outside, int[] queue, ref int tail)
        {
            int i = y * w + x;
            if (outside[i] || barrier[i]) return;
            outside[i] = true;
            queue[tail++] = i;
        }

        /// <summary>Normalized mean deviation of hole row widths from a linear triangle ramp.</summary>
        private static double RampError(int[] widths, bool apexDown)
        {
            int rows = widths.Length;
            double max = apexDown ? widths[0] : widths[rows - 1];
            if (max < 1) return 1.0;
            double error = 0;
            for (int r = 0; r < rows; r++)
            {
                double expected = apexDown ? max * (rows - r) / rows : max * (r + 1.0) / rows;
                error += Math.Abs(widths[r] - expected);
            }

            return error / (max * rows);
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
