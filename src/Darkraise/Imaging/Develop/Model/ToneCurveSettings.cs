using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// One point curve of Develop's tone curve. Not the editor's <c>CurveDefinition</c>: that record wraps an
/// <see cref="ImmutableArray{T}"/>, whose equality compares the underlying array's REFERENCE, so two
/// identical curves read separately would compare unequal and defeat every parameter comparison Develop
/// makes (the plan cache, the panel's post gate, the hover preview).
///
/// <para>Every check lives in <see cref="Validate"/>, none in a constructor or setter. ReadDevelop
/// catches <see cref="DevelopParameterException"/> around Validate; an exception thrown during
/// deserialisation instead would escape that catch and fail the open with the baked pixels lost.</para>
/// </summary>
public sealed record DevelopCurve
{
    public const int MinPoints = 2;
    public const int MaxPoints = 16;

    public DevelopCurve() { }

    public DevelopCurve(ImmutableArray<PointD> points) => Points = points;

    public ImmutableArray<PointD> Points { get; init; }

    /// <summary>Exactly the two-point diagonal, matching the editor's <c>CurveModel.IsIdentity</c>. A
    /// curve with extra points on the diagonal costs a table lookup and changes no pixel.</summary>
    internal bool IsIdentity =>
        !Points.IsDefault && Points.Length == 2 && Points[0] == new PointD(0, 0) && Points[1] == new PointD(1, 1);

    public bool Equals(DevelopCurve? other)
    {
        if (other is null)
            return false;
        if (Points.IsDefault || other.Points.IsDefault)
            return Points.IsDefault && other.Points.IsDefault;
        return Points.AsSpan().SequenceEqual(other.Points.AsSpan());
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        if (!Points.IsDefault)
            foreach (var point in Points)
                hash.Add(point);
        return hash.ToHashCode();
    }

    internal void Validate()
    {
        // A default array is what "points": null deserialises to, and .Length on it throws a
        // NullReferenceException that nothing upstream catches.
        int count = Points.IsDefault ? 0 : Points.Length;
        if (count is < MinPoints or > MaxPoints)
            throw new DevelopParameterException($"A tone curve needs {MinPoints} to {MaxPoints} points; this one has {count}.");
        for (int i = 0; i < count; i++)
        {
            DevelopParameterException.Finite("curve point x", Points[i].X);
            DevelopParameterException.Finite("curve point y", Points[i].Y);
            DevelopParameterException.Range("curve point x", Points[i].X, 0, 1);
            DevelopParameterException.Range("curve point y", Points[i].Y, 0, 1);
            if (i > 0 && Points[i].X <= Points[i - 1].X)
                throw new DevelopParameterException("A tone curve's x values must be strictly increasing.");
        }
    }
}

/// <summary>
/// Develop's tone curve: a parametric curve over four regions bounded by three split points, and four
/// optional point curves. Member names follow Adobe's crs: fields (ParametricHighlights,
/// ParametricShadowSplit, ToneCurvePV2012Red, ...) so FR-DEV-05's import is a rename table.
/// </summary>
public sealed record ToneCurveSettings
{
    public const double MinSplit = 10;
    public const double MaxSplit = 90;
    public const double MinSplitGap = 5;

    /// <summary>The parametric curve's output at <paramref name="x"/> in [0, 1], before any point curve.</summary>
    public double EvaluateParametric(double x) => ParametricCurve.Evaluate(this, x);

    internal static ToneCurveSettings Default { get; } = new();

    public double Highlights { get; init; }
    public double Lights { get; init; }
    public double Darks { get; init; }
    public double Shadows { get; init; }

    public double ShadowSplit { get; init; } = 25;
    public double MidtoneSplit { get; init; } = 50;
    public double HighlightSplit { get; init; } = 75;

    public DevelopCurve? Composite { get; init; }
    public DevelopCurve? Red { get; init; }
    public DevelopCurve? Green { get; init; }
    public DevelopCurve? Blue { get; init; }

    internal bool IsParametricIdentity => Highlights == 0 && Lights == 0 && Darks == 0 && Shadows == 0;

    /// <summary>Renders as identity. Split points do not count: with every region slider at zero they
    /// move nothing. This is NOT the wire test — a moved split must still be saved.</summary>
    internal bool IsIdentity =>
        IsParametricIdentity
        && IsNullOrIdentity(Composite)
        && IsNullOrIdentity(Red)
        && IsNullOrIdentity(Green)
        && IsNullOrIdentity(Blue);

    private static bool IsNullOrIdentity(DevelopCurve? curve) => curve is null || curve.IsIdentity;

    internal void Validate()
    {
        DevelopParameterException.Range(nameof(Highlights), Highlights, -100, 100);
        DevelopParameterException.Range(nameof(Lights), Lights, -100, 100);
        DevelopParameterException.Range(nameof(Darks), Darks, -100, 100);
        DevelopParameterException.Range(nameof(Shadows), Shadows, -100, 100);
        DevelopParameterException.Range(nameof(ShadowSplit), ShadowSplit, MinSplit, MaxSplit);
        DevelopParameterException.Range(nameof(MidtoneSplit), MidtoneSplit, MinSplit, MaxSplit);
        DevelopParameterException.Range(nameof(HighlightSplit), HighlightSplit, MinSplit, MaxSplit);
        // Ordered with a gap so no region collapses: a zero-width region would make the parametric
        // curve's bump divide by zero, and a crossed pair would make it non-monotone.
        if (MidtoneSplit - ShadowSplit < MinSplitGap || HighlightSplit - MidtoneSplit < MinSplitGap)
            throw new DevelopParameterException(
                $"The split points must increase by at least {MinSplitGap}; they are "
                    + $"{ShadowSplit}, {MidtoneSplit} and {HighlightSplit}."
            );
        Composite?.Validate();
        Red?.Validate();
        Green?.Validate();
        Blue?.Validate();
    }
}
