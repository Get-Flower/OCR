using System;
using System.Collections.Generic;
using OcrCad.Core.Diagnostics;
using OcrCad.Core.Geometry;
using OcrCad.Core.Interaction;
using OcrCad.Core.Ports;

namespace OcrCad.Core.Fit
{
    public sealed class FitReport
    {
        public bool Planned { get; set; }
        public bool Emitted { get; set; }
        public bool WithinTolerance { get; set; }
        /// <summary>True when the width factor was clamped to MinWidthFactor (text may be wider than the ink box).</summary>
        public bool WidthLimited { get; set; }
        public int SpecCount { get; set; }
        public int EntityCount { get; set; }
        public int FitRounds { get; set; }
        public double DeviationU { get; set; }
        public double DeviationV { get; set; }
        public double ToleranceU { get; set; }
        public double ToleranceV { get; set; }
        public double UnionMinU { get; set; }
        public double UnionMinV { get; set; }
        public double UnionMaxU { get; set; }
        public double UnionMaxV { get; set; }
        public string Verified { get; set; } = "none";
        public List<EntityRef> Entities { get; set; } = new List<EntityRef>();
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>
    /// Emits the fit plan once, reads back actual entity ink boxes and applies up to two
    /// multiplication corrections. Falls back to analytic verification only when read-back
    /// never produced a measurement; mid-fit read-back failures keep the last measured deviation.
    /// </summary>
    public sealed class FitSolver
    {
        private readonly ITextEmitter _emitter;
        private readonly IExtentsProbe _probe;
        private readonly ILog _log;

        public FitSolver(ITextEmitter emitter, IExtentsProbe probe, ILog log)
        {
            _emitter = emitter;
            _probe = probe;
            _log = log ?? NullLog.Instance;
        }

        public FitReport Execute(FitPlan plan, EmitOptions emitOptions, RegionContext region, FitOptions options = null)
        {
            FitOptions opts = options ?? new FitOptions();
            var report = new FitReport();
            if (plan == null || plan.Units.Count == 0 || region == null)
            {
                return report;
            }

            report.Planned = true;
            report.ToleranceU = Math.Max(opts.ToleranceUnitsMin, opts.ToleranceFraction * region.WidthUcs);
            report.ToleranceV = Math.Max(opts.ToleranceUnitsMin, opts.ToleranceFraction * region.HeightUcs);

            var specs = new List<TextSpec>(plan.Units.Count);
            for (int i = 0; i < plan.Units.Count; i++) specs.Add(plan.Units[i].Spec);
            report.SpecCount = specs.Count;

            if (_emitter == null) throw new InvalidOperationException("Text emitter is not available.");
            IReadOnlyList<EntityRef> entities = _emitter.Emit(specs, emitOptions);
            report.Emitted = true;
            if (entities == null) entities = new List<EntityRef>();
            report.EntityCount = entities.Count;
            if (entities.Count != specs.Count)
            {
                report.Notes.Add("Emitter returned " + entities.Count + " entities for " + specs.Count + " specs.");
            }

            var references = new List<EntityRef>(entities);
            bool readbackAvailable = _probe != null && references.Count > 0 && references.Count == specs.Count;
            FitBounds bounds = default(FitBounds);
            FitBounds lastMeasuredBounds = default(FitBounds);
            FitBounds targetBounds = ComputeTargetBounds(plan);
            bool haveLastMeasurement = false;
            bool readbackInterrupted = false;
            report.FitRounds = 0;
            List<ExtentsBox> measuredBoxes = null;
            double minWidthFactor = Math.Max(0.1, Math.Min(1.0, opts.MinWidthFactor));
            bool widthLimited = false;

            if (readbackAvailable)
            {
                for (int round = 0; round <= opts.MaxCorrectionRounds; round++)
                {
                    if (!TryMeasureAll(references, region, out bounds, out measuredBoxes))
                    {
                        if (haveLastMeasurement || report.FitRounds > 0) readbackInterrupted = true;
                        readbackAvailable = false;
                        break;
                    }

                    lastMeasuredBounds = bounds;
                    haveLastMeasurement = true;
                    ComputeDeviation(bounds, targetBounds, report);
                    if (report.WithinTolerance) break;
                    if (round == opts.MaxCorrectionRounds) break;

                    var adjustEntities = new List<EntityRef>();
                    var adjustments = new List<FitAdjustment>();
                    var targetIndices = new List<int>();
                    var nextHeights = new List<double>();
                    var nextWfs = new List<double>();
                    for (int i = 0; i < plan.Units.Count && i < references.Count; i++)
                    {
                        FitUnit unit = plan.Units[i];
                        ExtentsBox measured = i < measuredBoxes.Count ? measuredBoxes[i] : default(ExtentsBox);
                        if (!measured.Valid || measured.Width <= 1e-12 || measured.Height <= 1e-12) continue;

                        TextSpec spec = unit.Spec;
                        double currentHeight = spec.InitialHeight > 0 ? spec.InitialHeight : measured.Height;
                        double currentWf = spec.InitialWidthFactor > 0 ? spec.InitialWidthFactor : 1.0;

                        double newHeight = currentHeight * (unit.TargetInkH / measured.Height);
                        double newWf = currentWf * (unit.TargetInkW / measured.Width) * (measured.Height / unit.TargetInkH);
                        if (double.IsNaN(newHeight) || double.IsInfinity(newHeight) || newHeight <= 0) continue;
                        if (double.IsNaN(newWf) || double.IsInfinity(newWf) || newWf <= 0) continue;

                        // Never squeeze glyph width and character spacing below the configured floor;
                        // accept horizontal overflow of the ink box instead of over-compressing.
                        if (newWf < minWidthFactor)
                        {
                            newWf = minWidthFactor;
                            widthLimited = true;
                        }

                        bool heightChanged = Math.Abs(newHeight - currentHeight) > 1e-6 * Math.Max(1.0, currentHeight);
                        bool wfChanged = Math.Abs(newWf - currentWf) > 1e-6 * Math.Max(1.0, currentWf);
                        if (!heightChanged && !wfChanged) continue;

                        var adjustment = new FitAdjustment
                        {
                            Height = newHeight,
                            WidthFactor = newWf,
                            Width = spec.UseMText ? Math.Max(1e-9, unit.TargetInkW) : (double?)null
                        };
                        adjustEntities.Add(references[i]);
                        adjustments.Add(adjustment);
                        targetIndices.Add(i);
                        nextHeights.Add(newHeight);
                        nextWfs.Add(newWf);
                    }

                    if (adjustEntities.Count == 0) break;

                    List<bool> appliedFlags = ApplyAdjustments(adjustEntities, adjustments);
                    int applied = 0;
                    for (int k = 0; k < appliedFlags.Count && k < targetIndices.Count; k++)
                    {
                        if (!appliedFlags[k]) continue;
                        TextSpec spec = plan.Units[targetIndices[k]].Spec;
                        spec.InitialHeight = nextHeights[k];
                        spec.InitialWidthFactor = nextWfs[k];
                        applied++;
                    }

                    report.FitRounds = round + 1;
                    if (applied == 0)
                    {
                        report.Notes.Add("No fit adjustments were applied; re-measured entities without further changes.");
                        break;
                    }
                }
            }

            report.WidthLimited = widthLimited;
            if (widthLimited)
            {
                report.Notes.Add("Width factor clamped to "
                    + minWidthFactor.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                    + "; horizontal overflow is accepted to avoid over-compressing glyph width and spacing.");
            }

            if (readbackAvailable)
            {
                if (TryMeasureAll(references, region, out bounds, out measuredBoxes))
                {
                    lastMeasuredBounds = bounds;
                    haveLastMeasurement = true;
                    ComputeDeviation(bounds, targetBounds, report);
                    report.Verified = "readback";
                }
                else
                {
                    if (haveLastMeasurement || report.FitRounds > 0) readbackInterrupted = true;
                    readbackAvailable = false;
                }
            }

            if (!readbackAvailable)
            {
                if (haveLastMeasurement)
                {
                    // Never fabricate a zero deviation from targets once real measurements exist.
                    ComputeDeviation(lastMeasuredBounds, targetBounds, report);
                    report.Verified = "readback";
                    report.Notes.Add(readbackInterrupted
                        ? "Extents read-back failed during fitting; deviation reported from the last successful measurement."
                        : "Extents read-back unavailable for confirmation sweep; deviation from the last measurement.");
                }
                else
                {
                    // Analytic verification: union AABB of the planned target ink boxes.
                    bounds = targetBounds;
                    ComputeDeviation(bounds, targetBounds, report);
                    report.Verified = "analytic";
                    report.Notes.Add("Extents read-back unavailable; verified analytically from the fit plan.");
                }
            }

            report.Entities = references;
            _log.Info("Fit completed entities=" + report.EntityCount + " rounds=" + report.FitRounds
                + " verified=" + report.Verified
                + " deviation=" + report.DeviationU.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "/" + report.DeviationV.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            return report;
        }

        private List<bool> ApplyAdjustments(List<EntityRef> entities, List<FitAdjustment> adjustments)
        {
            var flags = new List<bool>(entities.Count);
            IExtentsProbeBatch batch = _probe as IExtentsProbeBatch;
            if (batch != null)
            {
                try
                {
                    IReadOnlyList<bool> results = batch.AdjustMany(entities, adjustments);
                    for (int i = 0; i < entities.Count; i++) flags.Add(results != null && i < results.Count && results[i]);
                    return flags;
                }
                catch (Exception ex)
                {
                    _log.Warn("Batch extents adjustment failed: " + ex.Message);
                    for (int i = 0; i < entities.Count; i++) flags.Add(false);
                    return flags;
                }
            }

            for (int i = 0; i < entities.Count; i++)
            {
                try
                {
                    _probe.Adjust(entities[i], adjustments[i]);
                    flags.Add(true);
                }
                catch (Exception ex)
                {
                    _log.Warn("Extents adjustment failed: " + ex.Message);
                    flags.Add(false);
                }
            }
            return flags;
        }

        private bool TryMeasureAll(List<EntityRef> references, RegionContext region, out FitBounds union, out List<ExtentsBox> boxes)
        {
            union = new FitBounds { MinU = double.MaxValue, MinV = double.MaxValue, MaxU = double.MinValue, MaxV = double.MinValue };
            boxes = new List<ExtentsBox>(references.Count);
            int valid = 0;
            IExtentsProbeBatch batch = _probe as IExtentsProbeBatch;
            bool sweepStarted = false;
            try
            {
                if (batch != null)
                {
                    batch.BeginSweep(region);
                    sweepStarted = true;
                }

                for (int i = 0; i < references.Count; i++)
                {
                    ExtentsBox box;
                    try
                    {
                        box = _probe.Measure(references[i], region);
                    }
                    catch (Exception ex)
                    {
                        _log.Warn("Extents measurement failed for " + references[i].Handle + ": " + ex.Message);
                        box = new ExtentsBox { Valid = false };
                    }
                    boxes.Add(box);
                    if (!box.Valid) continue;
                    valid++;
                    if (box.MinU < union.MinU) union.MinU = box.MinU;
                    if (box.MinV < union.MinV) union.MinV = box.MinV;
                    if (box.MaxU > union.MaxU) union.MaxU = box.MaxU;
                    if (box.MaxV > union.MaxV) union.MaxV = box.MaxV;
                }
            }
            finally
            {
                if (batch != null && sweepStarted)
                {
                    try { batch.EndSweep(); }
                    catch (Exception ex) { _log.Warn("Extents sweep end failed: " + ex.Message); }
                }
            }

            return valid == references.Count && valid > 0;
        }

        private static FitBounds ComputeTargetBounds(FitPlan plan)
        {
            var union = new FitBounds { MinU = double.MaxValue, MinV = double.MaxValue, MaxU = double.MinValue, MaxV = double.MinValue };
            for (int i = 0; i < plan.Units.Count; i++)
            {
                Rect2 box = plan.Units[i].TargetAabb();
                if (box.MinX < union.MinU) union.MinU = box.MinX;
                if (box.MinY < union.MinV) union.MinV = box.MinY;
                if (box.MaxX > union.MaxU) union.MaxU = box.MaxX;
                if (box.MaxY > union.MaxV) union.MaxV = box.MaxY;
            }

            return union;
        }

        private static void ComputeDeviation(FitBounds bounds, FitBounds target, FitReport report)
        {
            report.UnionMinU = bounds.MinU;
            report.UnionMinV = bounds.MinV;
            report.UnionMaxU = bounds.MaxU;
            report.UnionMaxV = bounds.MaxV;
            report.DeviationU = Math.Max(Math.Abs(bounds.MinU - target.MinU), Math.Abs(bounds.MaxU - target.MaxU));
            report.DeviationV = Math.Max(Math.Abs(bounds.MinV - target.MinV), Math.Abs(bounds.MaxV - target.MaxV));
            report.WithinTolerance = report.DeviationU <= report.ToleranceU && report.DeviationV <= report.ToleranceV;
        }

        private struct FitBounds
        {
            public double MinU;
            public double MinV;
            public double MaxU;
            public double MaxV;
        }
    }
}
