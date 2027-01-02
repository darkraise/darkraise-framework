// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_allstates.cpp, cpdf_colorstate.cpp, cpdf_color.cpp, cpdf_clippath.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Pdf.Color;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Content;

/// <summary>How paths, texts and pictures are drawn. It never changes.</summary>
internal sealed record DrawingState
{
    internal static readonly DrawingState Default = new();

    /// <summary>Where it can be seen; null for everywhere.</summary>
    internal ContentClip? Clip { get; init; }

    internal ContentColor Fill { get; init; } = ContentColor.Black;

    internal ContentColor Stroke { get; init; } = ContentColor.Black;

    internal float FillAlpha { get; init; } = 1;

    internal float StrokeAlpha { get; init; } = 1;

    internal PaintBlend Blend { get; init; }

    internal LineCap Cap { get; init; }

    internal LineJoin Join { get; init; }

    internal float MiterLimit { get; init; } = 10;

    internal float[] Dashes { get; init; } = [];

    internal float DashStart { get; init; }

    /// <summary>What says through which mask it is seen, or null.</summary>
    internal PdfDictionary? SoftMask { get; init; }

    /// <summary>From the mask's space to the space of what shows the content.</summary>
    internal Matrix3x2 SoftMaskMatrix { get; init; }

    /// <summary>The function or functions that colours go through, or null.</summary>
    internal PdfObject? Transfer { get; init; }

    internal bool OverprintsFill { get; init; }

    internal int OverprintMode { get; init; }

    /// <summary>The state with what a graphics state dictionary sets.</summary>
    /// <param name="settings">The dictionary.</param>
    /// <param name="matrix">From the content's space to the space of what shows it.</param>
    /// <param name="work">What keeping it counts for.</param>
    internal DrawingState With(PdfDictionary settings, in Matrix3x2 matrix, PdfWork work)
    {
        DrawingState state = this;
        if (settings["LC"] is PdfNumber cap)
            state = state with { Cap = ToCap(cap.ToInt32()) };
        if (settings["LJ"] is PdfNumber join)
            state = state with { Join = ToJoin(join.ToInt32()) };
        if (settings["ML"] is PdfNumber limit)
            state = state with { MiterLimit = (float)limit.Value };
        if (settings.GetArray("D") is { } dash && dash[0] is PdfArray dashes)
            state = state.WithDashes(dashes, GetNumber(dash[1]), work);
        PdfObject transfer = settings["TR2"] is PdfNull ? settings["TR"] : settings["TR2"];
        if (transfer is not PdfNull)
            state = state with { Transfer = transfer is PdfName ? null : transfer };
        PdfObject blend = settings["BM"] is PdfArray { Count: > 0 } blends ? blends[0] : settings["BM"];
        if (blend is not PdfNull)
            state = state with { Blend = ToBlend((blend as PdfName)?.Value) };
        if (settings["SMask"] is not PdfNull and var mask)
            state = state with { SoftMask = mask as PdfDictionary, SoftMaskMatrix = matrix };
        if (settings["CA"] is PdfNumber stroke)
            state = state with { StrokeAlpha = Math.Clamp((float)stroke.Value, 0, 1) };
        if (settings["ca"] is PdfNumber fill)
            state = state with { FillAlpha = Math.Clamp((float)fill.Value, 0, 1) };
        if ((settings["op"] is PdfNull ? settings["OP"] : settings["op"]) is PdfBoolean overprints)
            state = state with { OverprintsFill = overprints.Value };
        if (settings["OPM"] is PdfNumber mode)
            state = state with { OverprintMode = mode.ToInt32() };
        return state;
    }

    /// <summary>The state with other dashes, of which each state has its own copy.</summary>
    internal DrawingState WithDashes(PdfArray dashes, float start, PdfWork work)
    {
        work.Charge((long)dashes.Count * sizeof(float));
        return this with { Dashes = GetNumbers(dashes), DashStart = start };
    }

    internal static LineCap ToCap(int number) =>
        number switch
        {
            1 => LineCap.Round,
            2 => LineCap.Square,
            _ => LineCap.Butt,
        };

    internal static LineJoin ToJoin(int number) =>
        number switch
        {
            1 => LineJoin.Round,
            2 => LineJoin.Bevel,
            _ => LineJoin.Miter,
        };

    /// <summary>The numbers of an array, or the first of them.</summary>
    internal static float[] GetNumbers(PdfArray array, int most = int.MaxValue)
    {
        float[] numbers = new float[Math.Min(array.Count, most)];
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = GetNumber(array[i]);
        return numbers;
    }

    private static float GetNumber(PdfObject value) => (float)((value as PdfNumber)?.Value ?? 0);

    private static PaintBlend ToBlend(string? name) =>
        name switch
        {
            "Multiply" => PaintBlend.Multiply,
            "Screen" => PaintBlend.Screen,
            "Overlay" => PaintBlend.Overlay,
            "Darken" => PaintBlend.Darken,
            "Lighten" => PaintBlend.Lighten,
            "ColorDodge" => PaintBlend.ColorDodge,
            "ColorBurn" => PaintBlend.ColorBurn,
            "HardLight" => PaintBlend.HardLight,
            "SoftLight" => PaintBlend.SoftLight,
            "Difference" => PaintBlend.Difference,
            "Exclusion" => PaintBlend.Exclusion,
            "Hue" => PaintBlend.Hue,
            "Saturation" => PaintBlend.Saturation,
            "Color" => PaintBlend.Color,
            "Luminosity" => PaintBlend.Luminosity,
            _ => PaintBlend.Normal,
        };
}

/// <summary>A colour that is set, or a pattern.</summary>
internal sealed class ContentColor
{
    internal static readonly ContentColor Black = new(DeviceColorSpace.Gray, [0]);

    private readonly float[] _values;

    private ContentColor(PdfColorSpace space, float[] values)
    {
        Space = space;
        _values = values;
        // A pattern space has no colour until a pattern is chosen.
        Rgb = space.Family != PdfColorFamily.Pattern && space.TryGetRgb(values, out Vector3 rgb) ? Round(rgb) : null;
    }

    private ContentColor(PatternColorSpace space, float[] values, PdfObject pattern, in Matrix3x2 around)
    {
        Space = space;
        _values = values;
        Pattern = pattern;
        PatternMatrix = around;
        Rgb = space.Colors is not null && space.TryGetRgb(values, out Vector3 rgb) ? Round(rgb) : null;
    }

    internal PdfColorSpace Space { get; }

    /// <summary>What a screen shows for it; null for nothing at all.</summary>
    internal Vector3? Rgb { get; }

    /// <summary>The pattern, a dictionary or a stream, or null.</summary>
    internal PdfObject? Pattern { get; }

    /// <summary>From the space of the content the pattern was set in to the space of what shows that.</summary>
    internal Matrix3x2 PatternMatrix { get; }

    /// <summary>The colour a space begins with.</summary>
    internal static ContentColor GetInitial(PdfColorSpace space)
    {
        float[] values = new float[space.Components];
        for (int i = 0; i < values.Length; i++)
            values[i] = space.GetComponent(i).Initial;
        return new ContentColor(space, values);
    }

    internal static ContentColor Create(PdfColorSpace space, float[] values) => new(space, values);

    /// <summary>The same values in another space.</summary>
    internal ContentColor In(PdfColorSpace space) => new(space, _values);

    /// <summary>Another colour of the same space; this one when values are missing.</summary>
    internal ContentColor With(float[] values) => values.Length < Space.Components ? this : new ContentColor(Space, values);

    /// <summary>A pattern, whose own colour, if it takes one, is of this space.</summary>
    internal ContentColor With(PdfObject pattern, float[] values, in Matrix3x2 around)
    {
        PatternColorSpace space = Space as PatternColorSpace ?? PatternColorSpace.Default;
        if (values.Length < (space.Colors?.Components ?? 0))
            space = PatternColorSpace.Default;
        return new ContentColor(space, values, pattern, around);
    }

    private static Vector3 Round(Vector3 rgb) =>
        Vector3.Round(Vector3.Clamp(rgb, Vector3.Zero, Vector3.One) * 255, MidpointRounding.AwayFromZero) / 255;
}

/// <summary>Paths and texts that hide all outside of them, each with those before it.</summary>
internal sealed class ContentClip
{
    internal ContentClip(ContentClip? before, ContentPath path, FillRule rule)
    {
        Before = before;
        Path = path;
        Rule = rule;
        Box = before is null ? path.Box : before.Box.Intersect(path.Box);
    }

    internal ContentClip(ContentClip? before, IReadOnlyList<TextObject> texts)
    {
        Before = before;
        Texts = texts;
        ContentBox box = texts[0].Box;
        for (int i = 1; i < texts.Count; i++)
            box = box.Union(texts[i].Box);
        Box = before is null ? box : before.Box.Intersect(box);
    }

    internal ContentClip? Before { get; }

    internal ContentPath? Path { get; }

    internal FillRule Rule { get; }

    /// <summary>The texts that hide what is outside of all of them, when there is no path.</summary>
    internal IReadOnlyList<TextObject> Texts { get; } = [];

    /// <summary>The box of what can be seen.</summary>
    internal ContentBox Box { get; }

    /// <summary>Adds a path to a clip.</summary>
    internal static ContentClip Add(ContentClip? before, ContentPath path, FillRule rule)
    {
        // A rectangle around the new path hides nothing more.
        if (
            before?.Path?.GetRectangle(Matrix3x2.Identity) is { } around
            && path.Box is var box
            && box.Left >= around.Left
            && box.Bottom >= around.Bottom
            && box.Right <= around.Right
            && box.Top <= around.Top
        )
        {
            before = before.Before;
        }

        return new ContentClip(before, path, rule);
    }
}
