using System;

namespace OcrCad.Worker.Render
{
    /// <summary>
    /// Pixel grid of one rasterized region. Geometry mapping used by every stage:
    ///   px = u / UnitsPerPixel,  py = Height - v / UnitsPerPixel,
    /// with pixel (col,row) covering [col,col+1) x [row,row+1) in continuous canvas coordinates.
    /// The grid is uniform (square pixels), has no padding and covers the full region.
    /// </summary>
    public sealed class RasterLayout
    {
        public const int MaxPixels = 24 * 1024 * 1024;

        public RasterLayout(int width, int height, double unitsPerPixel)
        {
            Width = width;
            Height = height;
            UnitsPerPixel = unitsPerPixel;
        }

        public int Width { get; private set; }
        public int Height { get; private set; }
        public double UnitsPerPixel { get; private set; }

        public double UcsWidth { get { return Width * UnitsPerPixel; } }
        public double UcsHeight { get { return Height * UnitsPerPixel; } }

        /// <summary>Builds the pixel grid for a region: long side maps to targetLongSidePx, capped at 24 MP.</summary>
        public static RasterLayout Create(double widthUcs, double heightUcs, int targetLongSidePx)
        {
            int longSide = targetLongSidePx < RenderOptions.MinLongSidePx ? RenderOptions.MinLongSidePx
                : (targetLongSidePx > RenderOptions.MaxLongSidePx ? RenderOptions.MaxLongSidePx : targetLongSidePx);
            return CreateForLongSide(widthUcs, heightUcs, longSide);
        }

        /// <summary>
        /// Builds the pixel grid for an explicit long-side pixel count without the configurable 6000 px ceiling.
        /// Used by adaptive density re-render, which is bounded only by the 24 MP pixel budget.
        /// </summary>
        public static RasterLayout CreateForLongSide(double widthUcs, double heightUcs, int longSidePx)
        {
            if (!(widthUcs > 0) || double.IsInfinity(widthUcs) || !(heightUcs > 0) || double.IsInfinity(heightUcs))
            {
                throw new ArgumentException("Region width and height must be positive finite numbers.");
            }

            int longSide = Math.Max(1, longSidePx);
            double longUnits = Math.Max(widthUcs, heightUcs);
            double idealUpp = longUnits / longSide;

            // Ceiling keeps the grid covering the whole region; the epsilon absorbs floating-point noise.
            int width = Math.Max(1, (int)Math.Ceiling(widthUcs / idealUpp - 1e-9));
            int height = Math.Max(1, (int)Math.Ceiling(heightUcs / idealUpp - 1e-9));

            double area = (double)width * height;
            if (area > MaxPixels)
            {
                double factor = Math.Sqrt(MaxPixels / area);
                width = Math.Max(1, (int)Math.Floor(width * factor));
                height = Math.Max(1, (int)Math.Floor(height * factor));
            }

            // One scale for both axes; the larger of the two guarantees the grid covers the whole region.
            double unitsPerPixel = Math.Max(widthUcs / width, heightUcs / height);
            return new RasterLayout(width, height, unitsPerPixel);
        }

        public double PixelToU(double px)
        {
            return px * UnitsPerPixel;
        }

        public double PixelToV(double py)
        {
            return (Height - py) * UnitsPerPixel;
        }

        public double ToPx(double u)
        {
            return u / UnitsPerPixel;
        }

        public double ToPy(double v)
        {
            return Height - v / UnitsPerPixel;
        }

        public float ToCanvasX(double u)
        {
            return (float)(u / UnitsPerPixel);
        }

        public float ToCanvasY(double v)
        {
            return (float)(Height - v / UnitsPerPixel);
        }
    }
}
