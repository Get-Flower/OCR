using System;

namespace OcrCad.Worker.Imaging
{
    public sealed class OrientationScore
    {
        public int AxisRotation { get; set; }
        public double DeskewDeg { get; set; }
        public double Variance { get; set; }
    }

    /// <summary>
    /// Projection-profile variance over the 0 and 90 degree reading axes with fine deskew in [-15, +15]
    /// degrees around the winning axis (1 degree steps). Works on a downsampled mask for speed.
    /// </summary>
    public static class OrientationAnalyzer
    {
        public const int DownsampleLimit = 600;
        public const double FineRangeDeg = 15.0;

        public static OrientationScore Analyze(PixelMask mask)
        {
            var score = new OrientationScore();
            if (mask == null || mask.Width <= 0 || mask.Height <= 0) return score;

            int stride = Math.Max(1, (int)Math.Ceiling(Math.Max(mask.Width, mask.Height) / (double)DownsampleLimit));
            int w = Math.Max(1, mask.Width / stride);
            int h = Math.Max(1, mask.Height / stride);
            var small = new bool[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int sx = x * stride;
                    int sy = y * stride;
                    bool ink = false;
                    for (int oy = 0; oy < stride && sy + oy < mask.Height && !ink; oy++)
                    {
                        for (int ox = 0; ox < stride && sx + ox < mask.Width; ox++)
                        {
                            if (mask.Ink[(sy + oy) * mask.Width + sx + ox])
                            {
                                ink = true;
                                break;
                            }
                        }
                    }

                    small[y * w + x] = ink;
                }
            }

            double best = double.MinValue;
            double bestAngle = 0;
            for (int axis = 0; axis <= 1; axis++)
            {
                double baseAngle = axis * 90.0;
                for (int d = -(int)FineRangeDeg; d <= (int)FineRangeDeg; d++)
                {
                    double angle = baseAngle + d;
                    double variance = ProjectionVariance(small, w, h, angle);
                    if (variance > best)
                    {
                        best = variance;
                        bestAngle = angle;
                    }
                }
            }

            score.AxisRotation = bestAngle >= 45.0 ? 90 : 0;
            double deskew = bestAngle - score.AxisRotation;
            while (deskew > 180) deskew -= 360;
            while (deskew < -180) deskew += 360;
            score.DeskewDeg = deskew;
            score.Variance = best < 0 ? 0 : best;
            return score;
        }

        /// <summary>Variance of the histogram of ink projections onto the normal of lines at angleDeg.</summary>
        public static double ProjectionVariance(bool[] mask, int width, int height, double angleDeg)
        {
            double rad = angleDeg * Math.PI / 180.0;
            double nx = -Math.Sin(rad);
            double ny = Math.Cos(rad);
            double maxProj = Math.Sqrt((double)width * width + (double)height * height);
            int bins = Math.Max(2, (int)Math.Ceiling(2.0 * maxProj) + 2);
            var histogram = new int[bins];
            double offset = maxProj;
            int inkCount = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!mask[y * width + x]) continue;
                    double p = x * nx + y * ny + offset;
                    int bin = (int)Math.Round(p);
                    if (bin < 0) bin = 0;
                    else if (bin >= bins) bin = bins - 1;
                    histogram[bin]++;
                    inkCount++;
                }
            }

            if (inkCount == 0) return 0;
            double mean = (double)inkCount / bins;
            double sum = 0;
            for (int i = 0; i < bins; i++)
            {
                double d = histogram[i] - mean;
                sum += d * d;
            }

            return sum / bins;
        }
    }
}
