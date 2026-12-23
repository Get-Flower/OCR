using System;
using System.Collections.Generic;

namespace OcrCad.Core.Geometry
{
    /// <summary>Rotated rectangle described by center, size along its own axes and rotation in radians.</summary>
    public sealed class OrientedRect
    {
        public OrientedRect(Pt2 center, double width, double height, double angleRad)
        {
            Center = center;
            Width = width;
            Height = height;
            AngleRad = angleRad;
        }

        public Pt2 Center { get; private set; }
        public double Width { get; private set; }
        public double Height { get; private set; }
        public double AngleRad { get; private set; }

        /// <summary>
        /// Builds an oriented rectangle from a 4-point quad ordered as bottom-left, bottom-right,
        /// top-right, top-left (reading direction is corner 0 to corner 1).
        /// </summary>
        public static OrientedRect FromQuad(IList<Pt2> quad)
        {
            if (quad == null || quad.Count != 4)
            {
                throw new ArgumentException("Quad must contain exactly four points.", "quad");
            }

            double cx = (quad[0].X + quad[1].X + quad[2].X + quad[3].X) * 0.25;
            double cy = (quad[0].Y + quad[1].Y + quad[2].Y + quad[3].Y) * 0.25;
            double w = (quad[0].DistanceTo(quad[1]) + quad[3].DistanceTo(quad[2])) * 0.5;
            double h = (quad[0].DistanceTo(quad[3]) + quad[1].DistanceTo(quad[2])) * 0.5;
            double angle = Math.Atan2(quad[1].Y - quad[0].Y, quad[1].X - quad[0].X);
            return new OrientedRect(new Pt2(cx, cy), w, h, angle);
        }

        public Pt2[] Corners()
        {
            double c = Math.Cos(AngleRad);
            double s = Math.Sin(AngleRad);
            double hw = Width * 0.5;
            double hh = Height * 0.5;

            Pt2 Corner(double lx, double ly)
            {
                return new Pt2(Center.X + lx * c - ly * s, Center.Y + lx * s + ly * c);
            }

            return new[]
            {
                Corner(-hw, -hh),
                Corner(hw, -hh),
                Corner(hw, hh),
                Corner(-hw, hh)
            };
        }

        public Rect2 Aabb()
        {
            return Rect2.FromPoints(Corners());
        }
    }
}
