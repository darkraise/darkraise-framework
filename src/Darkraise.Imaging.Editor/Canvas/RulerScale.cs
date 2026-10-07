using Darkraise.Imaging.Editor;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>One tick: where it sits in document pixels, whether it is labelled, and what the label says.</summary>
public readonly record struct RulerTick(double DocumentPosition, bool IsMajor, string? Label);

/// <summary>
/// The arithmetic behind <see cref="RulerControl"/>, kept as pure functions so the part that can be
/// wrong is the part that can be tested. A ruler that paints correctly and steps wrongly looks fine in
/// a screenshot and is useless to measure with.
/// </summary>
public static class RulerScale
{
    /// <summary>
    /// Minimum on-screen gap between two LABELLED ticks, in physical pixels. Below this the labels
    /// collide and the ruler is a smear; the step ladder exists to keep above it at every zoom.
    /// </summary>
    private const double MinMajorSpacingPx = 64.0;

    /// <summary>Ticks per labelled step. Four is the familiar quarter-division of a rule.</summary>
    private const int MinorPerMajor = 4;

    /// <summary>
    /// Steps in the UNIT's own terms, coarsening by roughly powers of ten with a 1-2-5 progression —
    /// the ladder every ruler and chart axis uses, because those are the intervals people divide
    /// mentally without arithmetic. Extended far enough in both directions to cover the zoom ladder's
    /// whole range at any PPI.
    /// </summary>
    private static readonly double[] Ladder =
    [
        0.001,
        0.002,
        0.005,
        0.01,
        0.02,
        0.05,
        0.1,
        0.2,
        0.5,
        1,
        2,
        5,
        10,
        20,
        50,
        100,
        200,
        500,
        1000,
        2000,
        5000,
        10000,
        20000,
        50000,
        100000,
    ];

    /// <summary>
    /// Document pixels per one unit. Inches and centimetres are PPI-DERIVED, which is the whole point
    /// of a PPI-driven ruler: an inch on a 300 PPI document is 300 document pixels and on a 72 PPI one
    /// is 72, so the same picture rules differently depending on what it says it is.
    /// </summary>
    public static double DocumentPixelsPerUnit(RulerUnit unit, double ppi) =>
        unit switch
        {
            RulerUnit.Inches => ppi,
            RulerUnit.Centimeters => ppi / 2.54,
            _ => 1.0,
        };

    /// <summary>
    /// The labelled step, in DOCUMENT pixels, for a given zoom. Picks the smallest ladder entry whose
    /// on-screen spacing clears <see cref="MinMajorSpacingPx"/>, so labels never collide however far in
    /// or out the view is — a fixed step would give a smear at 12% and three ticks at 800%.
    /// </summary>
    public static double MajorStepDocumentPx(double scale, RulerUnit unit, double ppi)
    {
        double perUnit = DocumentPixelsPerUnit(unit, ppi);
        foreach (double step in Ladder)
        {
            double documentPx = step * perUnit;
            if (documentPx * scale >= MinMajorSpacingPx)
                return documentPx;
        }
        return Ladder[^1] * perUnit;
    }

    /// <summary>
    /// Where a document coordinate lands in a ruler's own DIP space.
    /// </summary>
    /// <param name="leadDip">
    /// Where the CANVAS's leading edge sits inside the ruler's content. One of the two bands has to own
    /// the corner square where they meet, and the one that does begins a whole band before the canvas —
    /// so its zero is NOT its own leading edge. Ignoring this rules the entire edge off by a band, which
    /// is silent: every tick is in the right order at the wrong place, and the ruler reads as merely
    /// miscalibrated rather than as wrong about where the picture starts.
    /// </param>
    /// <param name="documentPosition">The document coordinate to place.</param>
    /// <param name="originDocumentPx">The document coordinate at the canvas's leading edge.</param>
    /// <param name="scale">Physical pixels per document pixel.</param>
    /// <param name="dpiScale">Physical pixels per DIP.</param>
    public static double OffsetDip(
        double documentPosition,
        double originDocumentPx,
        double scale,
        double leadDip,
        double dpiScale
    ) => leadDip + ((documentPosition - originDocumentPx) * scale / dpiScale);

    /// <summary>
    /// The inverse of <see cref="OffsetDip"/>: what document coordinate a point in the ruler's own DIP
    /// space names. The guide drag-out reads this, so the two directions have to agree or a guide lands
    /// somewhere other than where it was released.
    /// </summary>
    public static double DocumentAt(double offsetDip, double originDocumentPx, double scale, double leadDip, double dpiScale) =>
        originDocumentPx + ((offsetDip - leadDip) * dpiScale / scale);

    /// <summary>
    /// Every tick visible in a span of the ruler, in document order.
    /// </summary>
    /// <param name="originDocumentPx">The document coordinate at the ruler's leading edge.</param>
    /// <param name="lengthPhysicalPx">How far the ruler runs, in physical pixels.</param>
    /// <param name="scale">Physical pixels per document pixel.</param>
    /// <param name="unit">The unit the ticks are counted in.</param>
    /// <param name="ppi">The document's pixels per inch, which inches and centimetres are derived from.</param>
    public static IEnumerable<RulerTick> Ticks(
        double originDocumentPx,
        double lengthPhysicalPx,
        double scale,
        RulerUnit unit,
        double ppi
    )
    {
        if (scale <= 0 || lengthPhysicalPx <= 0)
            yield break;

        double major = MajorStepDocumentPx(scale, unit, ppi);
        double minor = major / MinorPerMajor;
        double perUnit = DocumentPixelsPerUnit(unit, ppi);
        double end = originDocumentPx + (lengthPhysicalPx / scale);

        // Start at the first minor tick at or before the leading edge, so a ruler scrolled to an
        // arbitrary position still lands its ticks on round numbers rather than on wherever it starts.
        double first = Math.Floor(originDocumentPx / minor) * minor;

        for (double at = first; at <= end; at += minor)
        {
            // Compared against a fraction of the MINOR step rather than an absolute epsilon: the
            // accumulation above drifts in proportion to the step, and at 0.001 inch on a 300 PPI
            // document a fixed epsilon would be either uselessly loose or never satisfied.
            double fromMajor = Math.Abs(at - (Math.Round(at / major) * major));
            bool isMajor = fromMajor < minor / 1000.0;
            yield return new RulerTick(at, isMajor, isMajor ? FormatLabel(at / perUnit, major / perUnit) : null);
        }
    }

    /// <summary>
    /// Decimals chosen from the STEP, not the value: a ruler stepping in whole units should read "2",
    /// not "2.000", and one stepping in hundredths must not round two neighbouring labels to the same
    /// text. -0 is normalised away, which a plain format leaves as "-0" just left of the origin.
    /// </summary>
    private static string FormatLabel(double value, double stepInUnits)
    {
        int decimals = stepInUnits >= 1 ? 0 : (int)Math.Ceiling(-Math.Log10(stepInUnits));
        decimals = Math.Clamp(decimals, 0, 4);
        double rounded = Math.Round(value, decimals);
        if (rounded == 0)
            rounded = 0; // collapses -0
        return rounded.ToString($"F{decimals}", System.Globalization.CultureInfo.CurrentCulture);
    }
}
