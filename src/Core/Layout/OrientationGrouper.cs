using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;

namespace OcrCad.Core.Layout
{
    public sealed class OrientationGroup
    {
        public double AngleRad { get; set; }
        public List<OcrItem> Items { get; } = new List<OcrItem>();

        public double TotalArea
        {
            get
            {
                double sum = 0;
                for (int i = 0; i < Items.Count; i++) sum += Items[i].Area;
                return sum;
            }
        }
    }

    /// <summary>Circular clustering of quad reading-edge angles within +/- tolerance degrees.</summary>
    public static class OrientationGrouper
    {
        public static List<OrientationGroup> Group(IList<OcrItem> items, double toleranceDeg)
        {
            var groups = new List<OrientationGroup>();
            if (items == null || items.Count == 0) return groups;

            double tolerance = Math.Max(0.5, toleranceDeg) * Math.PI / 180.0;
            for (int i = 0; i < items.Count; i++)
            {
                OcrItem item = items[i];
                if (item == null) continue;
                double angle = LayoutMath.NormalizeAngle(item.AngleRad);
                OrientationGroup best = null;
                double bestDistance = double.MaxValue;
                for (int g = 0; g < groups.Count; g++)
                {
                    double distance = LayoutMath.AngularDistance(angle, groups[g].AngleRad);
                    if (distance <= tolerance && distance < bestDistance)
                    {
                        best = groups[g];
                        bestDistance = distance;
                    }
                }

                if (best == null)
                {
                    best = new OrientationGroup { AngleRad = angle };
                    groups.Add(best);
                }

                best.Items.Add(item);

                // Update the group direction with a length-weighted circular mean.
                var angles = new List<double>(best.Items.Count);
                var weights = new List<double>(best.Items.Count);
                for (int k = 0; k < best.Items.Count; k++)
                {
                    angles.Add(LayoutMath.NormalizeAngle(best.Items[k].AngleRad));
                    weights.Add(Math.Max(1.0, best.Items[k].Width));
                }

                best.AngleRad = LayoutMath.CircularMean(angles, weights);
            }

            groups.Sort(delegate(OrientationGroup a, OrientationGroup b)
            {
                int byArea = b.TotalArea.CompareTo(a.TotalArea);
                if (byArea != 0) return byArea;
                return b.Items.Count.CompareTo(a.Items.Count);
            });
            return groups;
        }
    }
}
