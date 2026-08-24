namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A database cylinder: a rectangle whose top is a full ellipse and whose bottom is the lower
/// half of one. The perimeter polygon samples both curves so an edge aimed at the top lands on
/// the cap, not on the bounding box.
/// </summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class CylinderGeometry : PolygonGeometry
{
    internal static CylinderGeometry Instance { get; } = new();

    private const int CapSamples = 12;

    public override ShapeRect DefaultSize => new(0f, 0f, 100f, 90f);

    private static float CapHeight(float h) => MathF.Min(h * 0.2f, 24f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float cap = CapHeight(h);
        var v = new List<GraphPoint>();
        // Top cap, left to right over the upper half of the ellipse.
        for (int i = 0; i <= CapSamples; i++)
        {
            float a = MathF.PI + MathF.PI * i / CapSamples;
            v.Add(new GraphPoint(w / 2f + MathF.Cos(a) * w / 2f, cap / 2f + MathF.Sin(a) * cap / 2f));
        }
        // Bottom cap, right to left over the lower half.
        for (int i = 0; i <= CapSamples; i++)
        {
            float a = MathF.PI * i / CapSamples;
            v.Add(new GraphPoint(w / 2f + MathF.Cos(a) * w / 2f, h - cap / 2f + MathF.Sin(a) * cap / 2f));
        }
        return v.ToArray();
    }

    public override void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        float cap = CapHeight(h);
        path.MoveTo(0f, cap / 2f);
        path.LineTo(0f, h - cap / 2f);
        path.ArcTo(0f, h - cap, w, cap, 180f, -180f);
        path.LineTo(w, cap / 2f);
        path.ArcTo(0f, 0f, w, cap, 0f, -180f);
        path.CloseFigure();
        // The visible rim of the top cap.
        path.StartFigure();
        path.AddArc(0f, 0f, w, cap, 0f, 180f);
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(ShapeMath.LabelPad, CapHeight(h), w - ShapeMath.LabelPad * 2f, h - CapHeight(h) * 1.5f)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A document: a rectangle whose bottom edge is a wave.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class DocumentGeometry : PolygonGeometry
{
    internal static DocumentGeometry Instance { get; } = new();

    private const int WaveSamples = 16;

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 80f);

    private static float WaveHeight(float h) => MathF.Min(h * 0.15f, 16f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float wave = WaveHeight(h);
        var v = new List<GraphPoint> { new(0f, 0f), new(w, 0f) };
        for (int i = 0; i <= WaveSamples; i++)
        {
            float t = i / (float)WaveSamples;
            v.Add(new GraphPoint(w - t * w, h - wave / 2f + MathF.Sin(t * MathF.PI * 2f) * wave / 2f));
        }
        return v.ToArray();
    }

    public override void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        float wave = WaveHeight(h);
        path.MoveTo(0f, 0f);
        path.LineTo(w, 0f);
        path.LineTo(w, h - wave / 2f);
        path.BezierTo(w * 0.75f, h - wave * 1.5f, w * 0.25f, h + wave / 2f, 0f, h - wave / 2f);
        path.CloseFigure();
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h - WaveHeight(h), ShapeMath.LabelPad, ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>
/// A cloud as a lobed closed curve: the radius around the centre is modulated by a cosine, so the
/// outline has six bumps and dips between them. One parametric form serves both the outline and
/// the perimeter, so what the edge attaches to is exactly what is painted.
/// </summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class CloudGeometry : PolygonGeometry
{
    internal static CloudGeometry Instance { get; } = new();

    private const int Samples = 72;

    private const int Lobes = 6;

    public override ShapeRect DefaultSize => new(0f, 0f, 140f, 90f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        var v = new GraphPoint[Samples];
        for (int i = 0; i < Samples; i++)
        {
            float a = MathF.PI * 2f * i / Samples;
            float bump = 0.82f + 0.18f * MathF.Abs(MathF.Cos(a * Lobes / 2f));
            v[i] = new GraphPoint(w / 2f + MathF.Cos(a) * w / 2f * bump, h / 2f + MathF.Sin(a) * h / 2f * bump);
        }
        return v;
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, w * 0.2f, h * 0.25f)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>Text-only: a rectangle geometrically; <c>ShapeContent</c> paints neither fill nor stroke for it.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class TextGeometry : PolygonGeometry
{
    internal static TextGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 32f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];
}

/// <summary>A sticky note: a rectangle with a folded bottom-right corner.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class StickyNoteGeometry : PolygonGeometry
{
    internal static StickyNoteGeometry Instance { get; } = new();

    internal const float Fold = 14f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 120f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w, 0f), new(w, h - Fold), new(w - Fold, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, ShapeMath.LabelPad * 1.5f, ShapeMath.LabelPad * 1.5f)
            : ShapeMath.LabelStrip(w, h, placement);
}
