using System;
using System.Collections.Generic;
using OcrCad.Core.Geometry;

namespace OcrCad.HostBridge
{
    /// <summary>
    /// Per-host differences that cannot be expressed with the shared alias-based bridge code.
    /// Implemented once per adapter (e.g. ZwQuirks for ZWCAD 2026).
    /// </summary>
    public interface IHostQuirks
    {
        string HostId { get; }
        string HostVersion { get; }

        /// <summary>True when GeometricExtents is accurate without an explicit regen after commit.</summary>
        bool HasReliableExtentsBeforeRegen { get; }

        /// <summary>Called before reading extents when the host needs a regen first.</summary>
        void OnBeforeExtentsRead(AcSv.Document doc);

        /// <summary>Walks hatch loops. Returns false when the host cannot provide loops (generic path warns instead).</summary>
        bool TryReadHatchLoops(AcDb.Hatch hatch, AcGe.Matrix3d xform, Func<AcGe.Point3d, Pt2> map, double toleranceUnits, List<List<Pt2>> loops);

        /// <summary>Samples a spline. Returns false when the host cannot provide points.</summary>
        bool TryGetSplinePoints(AcDb.Spline spline, AcGe.Matrix3d xform, Func<AcGe.Point3d, Pt2> map, double toleranceUnits, List<Pt2> points);

        /// <summary>Reads ellipse parameter bounds (StartParameter/EndParameter vs StartParam/EndParam).</summary>
        void GetEllipseParameters(AcDb.Ellipse ellipse, out double start, out double end);
    }
}
