using System;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Ports;

namespace OcrCad.HostBridge
{
    /// <summary>Two-corner region picker. The rectangle is recorded in the UCS active at pick time.</summary>
    public sealed class HostRegionPicker : IRegionPicker
    {
        public const double MaxRegionLongSideUnits = 100000000.0;

        private readonly IUserMessenger _messages;

        public HostRegionPicker(IUserMessenger messages)
        {
            _messages = messages;
        }

        public RegionContext Pick(PickOptions options)
        {
            AcSv.Document doc = HostSession.ActiveDocumentOrNull();
            if (doc == null)
            {
                _messages.Error("当前没有活动图纸。");
                return null;
            }

            AcEd.Editor editor = doc.Editor;

            AcEd.PromptPointResult first = editor.GetPoint(new AcEd.PromptPointOptions("\n请指定 OCR 区域第一个角点: "));
            if (first.Status != AcEd.PromptStatus.OK) return null;

            var cornerOptions = new AcEd.PromptCornerOptions("\n请指定对角点: ", first.Value);
            AcEd.PromptPointResult second = editor.GetCorner(cornerOptions);
            if (second.Status != AcEd.PromptStatus.OK) return null;

            AcGe.Point3d p1 = first.Value;
            AcGe.Point3d p2 = second.Value;

            AcGe.Matrix3d ucs = AcGe.Matrix3d.Identity;
            try
            {
                ucs = editor.CurrentUserCoordinateSystem;
            }
            catch
            {
                // host without UCS support: fall back to WCS
            }

            AcGe.Matrix3d inverse = ucs.Inverse();
            AcGe.Point3d u1 = p1.TransformBy(inverse);
            AcGe.Point3d u2 = p2.TransformBy(inverse);

            double minU = Math.Min(u1.X, u2.X);
            double maxU = Math.Max(u1.X, u2.X);
            double minV = Math.Min(u1.Y, u2.Y);
            double maxV = Math.Max(u1.Y, u2.Y);

            return new RegionContext
            {
                WcsCorner1 = new Pt3(p1.X, p1.Y, p1.Z),
                WcsCorner2 = new Pt3(p2.X, p2.Y, p2.Z),
                UcsToWcs = HostSession.ToRowMatrix(ucs),
                UcsMin = new Pt2(minU, minV),
                WidthUcs = maxU - minU,
                HeightUcs = maxV - minV,
                Space = HostSession.CurrentSpaceName(),
                ViewTwist = HostSession.ViewTwist()
            };
        }
    }
}
