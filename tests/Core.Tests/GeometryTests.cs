using OcrCad.Core.Geometry;
using Xunit;

namespace OcrCad.Core.Tests
{
    public class GeometryTests
    {
        [Fact]
        public void OrientedRect_FromAxisAlignedQuad_GivesExpectedAabb()
        {
            var quad = new[] { new Pt2(1, 2), new Pt2(5, 2), new Pt2(5, 4), new Pt2(1, 4) };
            OrientedRect rect = OrientedRect.FromQuad(quad);
            Rect2 aabb = rect.Aabb();

            Assert.Equal(4.0, rect.Width, 6);
            Assert.Equal(2.0, rect.Height, 6);
            Assert.Equal(0.0, rect.AngleRad, 6);
            Assert.Equal(1.0, aabb.MinX, 6);
            Assert.Equal(2.0, aabb.MinY, 6);
            Assert.Equal(5.0, aabb.MaxX, 6);
            Assert.Equal(4.0, aabb.MaxY, 6);
        }

        [Fact]
        public void OrientedRect_RotatedQuad_AabbCoversRotatedCorners()
        {
            // 2 x 1 rectangle rotated 45 degrees around the origin.
            double c = 0.7071067811865476;
            var quad = new[]
            {
                new Pt2(0, 0),
                new Pt2(2 * c, 2 * c),
                new Pt2(c, 3 * c),
                new Pt2(-c, c)
            };

            OrientedRect rect = OrientedRect.FromQuad(quad);
            Rect2 aabb = rect.Aabb();

            Assert.Equal(2.0, rect.Width, 4);
            Assert.Equal(1.0, rect.Height, 4);
            Assert.Equal(0.785398, rect.AngleRad, 4);
            Assert.Equal(-c, aabb.MinX, 4);
            Assert.Equal(3 * c, aabb.MaxY, 4);
        }

        [Fact]
        public void Rect2_UnionAndIntersect_BehaveAsExpected()
        {
            var a = new Rect2(0, 0, 10, 10);
            var b = new Rect2(5, -5, 20, 5);

            Rect2 union = a.Union(b);
            Assert.Equal(20.0, union.MaxX, 9);
            Assert.Equal(-5.0, union.MinY, 9);

            Rect2 intersection = a.Intersect(b);
            Assert.Equal(5.0, intersection.MinX, 9);
            Assert.Equal(10.0, intersection.MaxX, 9);
            Assert.Equal(0.0, intersection.MinY, 9);
            Assert.Equal(5.0, intersection.MaxY, 9);

            Assert.True(a.ContainsRect(new Rect2(1, 1, 9, 9)));
            Assert.False(a.ContainsRect(b));
            Assert.True(a.Intersects(b));
            Assert.True(a.Intersect(new Rect2(50, 50, 60, 60)).IsEmpty);
        }
    }
}
