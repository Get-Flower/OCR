using System;

namespace OcrCad.Worker.Imaging
{
    /// <summary>
    /// Fixed-threshold binary analysis of the pure vector render (white background, black ink).
    /// Used for adaptive density: glyph height is the median connected-component height.
    /// </summary>
    public static class Binarizer
    {
        public const int BlackThreshold = 128;

        /// <summary>
        /// Returns the median bounding-box height (pixels) of 8-connected black components with at least
        /// <paramref name="minArea"/> pixels. Returns 0 when no component exists.
        /// </summary>
        public static double MedianComponentHeight(int width, int height, byte[] gray, int minArea = 2)
        {
            if (width <= 0 || height <= 0 || gray == null) return 0;

            bool[] ink = new bool[width * height];
            for (int i = 0; i < ink.Length; i++) ink[i] = gray[i] < BlackThreshold;

            bool[] visited = new bool[width * height];
            int[] stackX = new int[width * height];
            int[] stackY = new int[width * height];
            int[] heights = new int[width * height];
            int count = 0;

            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int start = row + x;
                    if (!ink[start] || visited[start]) continue;

                    visited[start] = true;
                    int top = 0;
                    stackX[top] = x;
                    stackY[top] = y;
                    top++;
                    int minY = y;
                    int maxY = y;
                    int minX = x;
                    int maxX = x;
                    int area = 0;

                    while (top > 0)
                    {
                        top--;
                        int cx = stackX[top];
                        int cy = stackY[top];
                        area++;
                        if (cx < minX) minX = cx;
                        if (cx > maxX) maxX = cx;
                        if (cy < minY) minY = cy;
                        if (cy > maxY) maxY = cy;

                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int ny = cy + dy;
                            if (ny < 0 || ny >= height) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dy == 0) continue;
                                int nx = cx + dx;
                                if (nx < 0 || nx >= width) continue;
                                int index = ny * width + nx;
                                if (!ink[index] || visited[index]) continue;
                                visited[index] = true;
                                stackX[top] = nx;
                                stackY[top] = ny;
                                top++;
                            }
                        }
                    }

                    if (area >= minArea && maxX > minX && maxY > minY)
                    {
                        heights[count++] = maxY - minY + 1;
                    }
                }
            }

            if (count == 0) return 0;
            Array.Sort(heights, 0, count);
            if ((count & 1) == 1) return heights[count / 2];
            return (heights[count / 2 - 1] + heights[count / 2]) * 0.5;
        }
    }
}
