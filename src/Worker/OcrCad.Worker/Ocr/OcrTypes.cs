using System;
using System.Collections.Generic;

namespace OcrCad.Worker.Ocr
{
    /// <summary>One OCR text box in source-image pixel coordinates (flat quad x0,y0,...).</summary>
    public sealed class OcrDetectedBox
    {
        public double[] QuadXy { get; set; } = new double[8];
        public string Text { get; set; } = "";
        public double Score { get; set; }
    }

    public sealed class OcrEngineResult
    {
        public List<OcrDetectedBox> Boxes { get; } = new List<OcrDetectedBox>();
        public List<string> Warnings { get; } = new List<string>();
        public string Engine { get; set; } = "none";
    }

    /// <summary>Orders four box corners as top-left, top-right, bottom-right, bottom-left (image y down).</summary>
    public static class OcrQuadOrder
    {
        public static double[] Normalize(double[] xy)
        {
            if (xy == null || xy.Length < 8) return new double[8];
            var points = new List<double[]>(4);
            for (int i = 0; i < 4; i++) points.Add(new[] { xy[i * 2], xy[i * 2 + 1] });

            double cx = (points[0][0] + points[1][0] + points[2][0] + points[3][0]) * 0.25;
            double cy = (points[0][1] + points[1][1] + points[2][1] + points[3][1]) * 0.25;
            points.Sort(delegate(double[] a, double[] b)
            {
                double aa = Math.Atan2(a[1] - cy, a[0] - cx);
                double ab = Math.Atan2(b[1] - cy, b[0] - cx);
                return aa.CompareTo(ab);
            });

            // Start at the corner closest to the top-left (minimum x + y).
            int start = 0;
            double best = double.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                double sum = points[i][0] + points[i][1];
                if (sum < best)
                {
                    best = sum;
                    start = i;
                }
            }

            var result = new double[8];
            for (int i = 0; i < 4; i++)
            {
                double[] p = points[(start + i) % 4];
                result[i * 2] = p[0];
                result[i * 2 + 1] = p[1];
            }

            return result;
        }

        public static double IoU(double[] a, double[] b)
        {
            if (a == null || b == null || a.Length < 8 || b.Length < 8) return 0;
            double ax1 = Math.Min(Math.Min(a[0], a[2]), Math.Min(a[4], a[6]));
            double ax2 = Math.Max(Math.Max(a[0], a[2]), Math.Max(a[4], a[6]));
            double ay1 = Math.Min(Math.Min(a[1], a[3]), Math.Min(a[5], a[7]));
            double ay2 = Math.Max(Math.Max(a[1], a[3]), Math.Max(a[5], a[7]));
            double bx1 = Math.Min(Math.Min(b[0], b[2]), Math.Min(b[4], b[6]));
            double bx2 = Math.Max(Math.Max(b[0], b[2]), Math.Max(b[4], b[6]));
            double by1 = Math.Min(Math.Min(b[1], b[3]), Math.Min(b[5], b[7]));
            double by2 = Math.Max(Math.Max(b[1], b[3]), Math.Max(b[5], b[7]));

            double ix = Math.Max(0, Math.Min(ax2, bx2) - Math.Max(ax1, bx1));
            double iy = Math.Max(0, Math.Min(ay2, by2) - Math.Max(ay1, by1));
            double inter = ix * iy;
            double areaA = Math.Max(0, ax2 - ax1) * Math.Max(0, ay2 - ay1);
            double areaB = Math.Max(0, bx2 - bx1) * Math.Max(0, by2 - by1);
            double union = areaA + areaB - inter;
            return union <= 0 ? 0 : inter / union;
        }

        public static bool TextSimilar(string a, string b)
        {
            string x = (a ?? "").Trim();
            string y = (b ?? "").Trim();
            if (x.Length == 0 || y.Length == 0) return false;
            if (string.Equals(x, y, StringComparison.Ordinal)) return true;
            int max = Math.Max(x.Length, y.Length);
            int distance = Levenshtein(x, y);
            return 1.0 - (double)distance / max >= 0.7;
        }

        private static int Levenshtein(string a, string b)
        {
            int n = a.Length, m = b.Length;
            var prev = new int[m + 1];
            var cur = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;
            for (int i = 1; i <= n; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                }

                int[] swap = prev;
                prev = cur;
                cur = swap;
            }

            return prev[m];
        }
    }
}
