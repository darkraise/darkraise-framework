// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttgload.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Sfnt;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.TrueType.Hinting;

// A glyph in pixels, its origin at x = 0. Ends holds the index of each contour's last point.
internal sealed record HintedGlyph(float Advance, TrueTypePoint[] Points, int[] Ends)
{
    public static HintedGlyph None { get; } = new(0, [], []);

    public void Send(IGlyphOutlineSink sink)
    {
        int start = 0;
        foreach (int last in Ends)
        {
            TrueTypeOutline.SendContour(Points.AsSpan(start, last + 1 - start), 0, sink);
            start = last + 1;
        }
    }
}

// The glyphs of a face for one size, each scaled to 64ths of a pixel and then moved by its program, as FreeType loads them
// for smooth text. One thread uses it at a time.
internal sealed class HintedGlyphs
{
    // The font asks for a whole number of pixels for each em.
    private const int WholeSizes = 0x0008;

    private readonly SfntFace _face;
    private readonly TrueTypeGlyphs _glyphs;
    private readonly ReadOnlyMemory<float> _location;
    private readonly MetricsVariations.AtLocation? _horizontal;
    private readonly MetricsVariations.AtLocation? _vertical;
    private readonly HintInterpreter _interpreter;
    private readonly bool _needsHinting;
    private readonly int _scale;

    private readonly Stack<int> _open = new();
    private readonly HintZone _zone = new();
    private byte[] _code = [];
    private int[] _x = [];
    private int[] _y = [];
    private byte[] _tags = [];
    private int[] _ends = [];
    private int _pointCount;
    private int _contourCount;
    private GlyphWork _work;

    private HintedGlyphs(
        SfntFace face,
        ReadOnlyMemory<float> location,
        MetricsVariations.AtLocation? horizontal,
        MetricsVariations.AtLocation? vertical,
        HintInterpreter interpreter,
        bool needsHinting,
        int size,
        int scale,
        GlyphWork work
    )
    {
        _face = face;
        _glyphs = face.TrueType!;
        _location = location;
        _horizontal = horizontal;
        _vertical = vertical;
        _interpreter = interpreter;
        _needsHinting = needsHinting;
        Size = size;
        _scale = scale;
        _work = work;
    }

    // How many 64ths of a pixel an em takes, which is a whole pixel for a font that asks for it.
    public int Size { get; }

    // Where a glyph's origin, its advance and the ends of its vertical advance lie, in 64ths of a pixel.
    private readonly record struct Phantoms(Place Origin, Place Advance, Place Top, Place Bottom);

    private readonly record struct Place(int X, int Y);

    // The programs are read once for all sizes. Null when they are damaged, or ask at this size for the glyphs to be left as they are.
    public static HintedGlyphs? Create(
        SfntFace face,
        ReadOnlyMemory<float> location,
        MetricsVariations.AtLocation? horizontal,
        MetricsVariations.AtLocation? vertical,
        int size,
        ref HintPrograms? programs,
        CancellationToken cancellationToken
    )
    {
        int pixels = (size + 32) >> 6;
        if ((face.Description.Head.Flags & WholeSizes) != 0)
        {
            size = pixels << 6;
        }

        int scale = HintMath.DivFix(size, face.UnitsPerEm);
        var work = new GlyphWork(face.TrueType!.Limits, cancellationToken);
        programs ??= HintPrograms.Read(face, location, work);
        return HintInterpreter.Create(programs, pixels, scale, work) is { IsSwitchedOff: false } interpreter
            ? new HintedGlyphs(face, location, horizontal, vertical, interpreter, programs.NeedsHinting, size, scale, work)
            : null;
    }

    public HintedGlyph Load(int glyphId, CancellationToken cancellationToken)
    {
        if (glyphId >= _face.GlyphCount)
        {
            return HintedGlyph.None;
        }

        _work = new GlyphWork(_glyphs.Limits, cancellationToken);
        _pointCount = 0;
        _contourCount = 0;
        _open.Clear();
        _interpreter.Begin(_work);
        Phantoms phantoms;
        try
        {
            phantoms = Add(glyphId);
        }
        catch (MalformedFileException e)
        {
            throw GlyphWork.Damaged(glyphId, e);
        }

        int origin = phantoms.Origin.X;
        TrueTypePoint[] points = AllocationHook.Allocate<TrueTypePoint>(_pointCount);
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = new TrueTypePoint((_x[i] - origin) / 64f, _y[i] / 64f, (_tags[i] & HintZone.OnCurve) != 0);
        }

        return new HintedGlyph((phantoms.Advance.X - origin) / 64f, points, _ends[.._contourCount]);
    }

    private Phantoms Add(int glyphId)
    {
        if (_open.Contains(glyphId))
        {
            throw new MalformedFileException($"Glyph {glyphId} is a component of itself.");
        }

        if (_open.Count > _work.Limits.MaxCompositeDepth)
        {
            throw new ImageLimitExceededException(
                $"The glyph nests components more than {_work.Limits.MaxCompositeDepth} levels deep."
            );
        }

        TrueTypeGlyph glyph = _glyphs.Read(glyphId, _work);
        ReadOnlySpan<PointDelta> deltas = _glyphs.GetDeltas(glyphId, glyph, _location.Span, _work);
        Phantoms unscaled = GetPhantoms(glyphId, glyph);
        if (glyph.Points.Length > 0)
        {
            return AddContours(glyph, deltas, unscaled);
        }

        ReadOnlySpan<PointDelta> own = deltas.IsEmpty ? default : deltas[^PhantomPoints.Count..];
        Phantoms phantoms = Scale(
            new Phantoms(
                MoveWhole(unscaled.Origin, GetDelta(own, 0, _horizontal is not null)),
                MoveWhole(unscaled.Advance, GetDelta(own, 1, _horizontal is not null)),
                MoveWhole(unscaled.Top, GetDelta(own, 2, _vertical is not null)),
                MoveWhole(unscaled.Bottom, GetDelta(own, 3, _vertical is not null))
            )
        );
        return glyph.Components.Length > 0 ? AddComponents(glyphId, glyph, deltas, phantoms) : phantoms;
    }

    // In font units. Without vertical metrics a glyph stands between the font's own ascender and descender.
    private Phantoms GetPhantoms(int glyphId, TrueTypeGlyph glyph)
    {
        FontBounds? box = glyph.Points.Length > 0 || glyph.Components.Length > 0 ? glyph.Bounds : null;
        _work.Charge(((_horizontal?.GetAdvanceWork(glyphId) ?? 0) + (_vertical?.GetAdvanceWork(glyphId) ?? 0)) / 8);
        int left = (int)(box?.XMin ?? 0) - (int)_face.GetLeftSideBearing(glyphId);
        int width = (int)_face.GetAdvanceWidth(glyphId) + Whole(_horizontal?.GetAdvanceDelta(glyphId) ?? 0);
        int top;
        int height;
        if (_face.GetTopSideBearing(glyphId) is { } bearing)
        {
            top = (int)(box?.YMax ?? 0) + (int)bearing;
            height = (int)(_face.GetAdvanceHeight(glyphId) ?? 0) + Whole(_vertical?.GetAdvanceDelta(glyphId) ?? 0);
        }
        else
        {
            Os2Table? os2 = _face.Description.Os2;
            top = os2?.TypographicAscender ?? _face.Header.Ascender;
            height = Math.Abs(top - (os2?.TypographicDescender ?? _face.Header.Descender));
        }

        return new Phantoms(
            new Place(left, 0),
            new Place(left + width, 0),
            new Place(width / 2, top),
            new Place(width / 2, top - height)
        );
    }

    // A place whose advance the metric tables vary is not moved again by the glyph's own variations.
    private static PointDelta GetDelta(ReadOnlySpan<PointDelta> phantoms, int index, bool isVaried) =>
        phantoms.IsEmpty || isVaried ? default : phantoms[index];

    private static Place MoveWhole(Place place, PointDelta delta) => new(place.X + Whole(delta.X), place.Y + Whole(delta.Y));

    private Phantoms Scale(Phantoms places) =>
        new(Scale(places.Origin), Scale(places.Advance), Scale(places.Top), Scale(places.Bottom));

    private Place Scale(Place place) => new(HintMath.MulFix(place.X, _scale), HintMath.MulFix(place.Y, _scale));

    private Phantoms AddContours(TrueTypeGlyph glyph, ReadOnlySpan<PointDelta> deltas, Phantoms unscaled)
    {
        int count = glyph.Points.Length;
        _work.CheckPoints((long)_pointCount + count);
        _work.Charge(count);
        _zone.Reserve(count + PhantomPoints.Count, glyph.ContourEnds.Length);
        for (int i = 0; i < count; i++)
        {
            TrueTypePoint point = glyph.Points[i];
            PutPoint(i, (int)point.X, (int)point.Y, deltas.IsEmpty ? default : deltas[i]);
            _zone.Tags[i] = point.IsOnCurve ? HintZone.OnCurve : (byte)0;
        }

        ReadOnlySpan<PointDelta> own = deltas.IsEmpty ? default : deltas[^PhantomPoints.Count..];
        PutPoint(count, unscaled.Origin.X, unscaled.Origin.Y, GetDelta(own, 0, _horizontal is not null));
        PutPoint(count + 1, unscaled.Advance.X, unscaled.Advance.Y, GetDelta(own, 1, _horizontal is not null));
        PutPoint(count + 2, unscaled.Top.X, unscaled.Top.Y, GetDelta(own, 2, _vertical is not null));
        PutPoint(count + 3, unscaled.Bottom.X, unscaled.Bottom.Y, GetDelta(own, 3, _vertical is not null));
        _zone.Tags.AsSpan(count, PhantomPoints.Count).Clear();
        for (int i = 0; i < glyph.ContourEnds.Length; i++)
        {
            _zone.ContourEnds[i] = glyph.ContourEnds[i];
        }

        Phantoms phantoms = Hint(glyph.Instructions.Span, isComposite: false, ReadPhantoms());
        GlyphWork.Reserve(ref _x, _pointCount, count);
        GlyphWork.Reserve(ref _y, _pointCount, count);
        GlyphWork.Reserve(ref _tags, _pointCount, count);
        GlyphWork.Reserve(ref _ends, _contourCount, glyph.ContourEnds.Length);
        foreach (ushort end in glyph.ContourEnds)
        {
            _ends[_contourCount++] = _pointCount + end;
        }

        _pointCount += count;
        KeepPoints(_pointCount - count);
        return phantoms;
    }

    // A varied point is rounded in font units for the program, and once more, finer, for where it is scaled to.
    private void PutPoint(int index, int x, int y, PointDelta delta)
    {
        _zone.UnitX[index] = x + Whole(delta.X);
        _zone.UnitY[index] = y + Whole(delta.Y);
        if (_location.IsEmpty)
        {
            _zone.X[index] = HintMath.MulFix(x, _scale);
            _zone.Y[index] = HintMath.MulFix(y, _scale);
            return;
        }

        _zone.X[index] = (HintMath.MulFix((x * 64) + Fine(delta.X), _scale) + 32) >> 6;
        _zone.Y[index] = (HintMath.MulFix((y * 64) + Fine(delta.Y), _scale) + 32) >> 6;
    }

    private static int Whole(float delta) => (int)Math.Floor((double)delta + 0.5);

    private static int Fine(float delta) => (int)Math.Floor(((double)delta * 64) + 0.5);

    private Phantoms ReadPhantoms()
    {
        int first = _zone.Count - PhantomPoints.Count;
        return new Phantoms(At(first), At(first + 1), At(first + 2), At(first + 3));

        Place At(int index) => new(_zone.X[index], _zone.Y[index]);
    }

    // Runs a program over the zone. The glyph keeps the places it had for its phantom points when it keeps its width.
    private Phantoms Hint(ReadOnlySpan<byte> code, bool isComposite, Phantoms phantoms)
    {
        int count = _zone.Count;
        _zone.X.AsSpan(0, count).CopyTo(_zone.ScaledX);
        _zone.Y.AsSpan(0, count).CopyTo(_zone.ScaledY);
        _zone.X[count - 4] = HintMath.Round(_zone.X[count - 4]);
        _zone.X[count - 3] = HintMath.Round(_zone.X[count - 3]);
        _zone.Y[count - 2] = HintMath.Round(_zone.Y[count - 2]);
        _zone.Y[count - 1] = HintMath.Round(_zone.Y[count - 1]);
        if (!code.IsEmpty)
        {
            _work.Charge(code.Length / 64);
            GlyphWork.Reserve(ref _code, 0, code.Length);
            code.CopyTo(_code);
            _interpreter.Hint(_zone, _code, code.Length, isComposite);
        }

        return _interpreter.KeepsWidth ? phantoms : ReadPhantoms();
    }

    private void KeepPoints(int start)
    {
        int count = _pointCount - start;
        _zone.X.AsSpan(0, count).CopyTo(_x.AsSpan(start));
        _zone.Y.AsSpan(0, count).CopyTo(_y.AsSpan(start));
        _zone.Tags.AsSpan(0, count).CopyTo(_tags.AsSpan(start));
    }

    private Phantoms AddComponents(int glyphId, TrueTypeGlyph glyph, ReadOnlySpan<PointDelta> deltas, Phantoms phantoms)
    {
        _open.Push(glyphId);
        int first = _pointCount;
        int firstContour = _contourCount;
        for (int i = 0; i < glyph.Components.Length; i++)
        {
            TrueTypeComponent component = glyph.Components[i];
            int start = _pointCount;
            Phantoms own = Add(component.GlyphId);
            if (component.GivesMetrics)
            {
                phantoms = own;
            }

            if (_pointCount > start)
            {
                PlaceComponent(component, deltas.IsEmpty ? default : deltas[i], first, start);
            }
        }

        _open.Pop();
        return glyph.RunsInstructions && !glyph.Instructions.IsEmpty && _pointCount > first
            ? HintComposite(glyph.Instructions.Span, first, firstContour, phantoms)
            : phantoms;
    }

    // For the program of a composite glyph its components, hinted and in place, are the outline.
    private Phantoms HintComposite(ReadOnlySpan<byte> code, int first, int firstContour, Phantoms phantoms)
    {
        int count = _pointCount - first;
        _work.Charge(count);
        _zone.Reserve(count + PhantomPoints.Count, _contourCount - firstContour);
        _x.AsSpan(first, count).CopyTo(_zone.X);
        _y.AsSpan(first, count).CopyTo(_zone.Y);
        for (int i = 0; i < count; i++)
        {
            _zone.Tags[i] = (byte)(_tags[first + i] & HintZone.OnCurve);
        }

        for (int i = 0; i < _zone.ContourCount; i++)
        {
            _zone.ContourEnds[i] = _ends[firstContour + i] - first;
        }

        ReadOnlySpan<Place> places = [phantoms.Origin, phantoms.Advance, phantoms.Top, phantoms.Bottom];
        for (int i = 0; i < places.Length; i++)
        {
            (_zone.X[count + i], _zone.Y[count + i]) = (places[i].X, places[i].Y);
            _zone.Tags[count + i] = 0;
        }

        _zone.X.AsSpan(0, _zone.Count).CopyTo(_zone.UnitX);
        _zone.Y.AsSpan(0, _zone.Count).CopyTo(_zone.UnitY);
        phantoms = Hint(code, isComposite: true, phantoms);
        KeepPoints(first);
        return phantoms;
    }

    private void PlaceComponent(in TrueTypeComponent component, PointDelta delta, int first, int start)
    {
        int count = _pointCount - start;
        _work.Charge(count);
        Span<int> xs = _x.AsSpan(start, count);
        Span<int> ys = _y.AsSpan(start, count);
        (int xx, int xy) = (Fixed(component.XX), Fixed(component.XY));
        (int yx, int yy) = (Fixed(component.YX), Fixed(component.YY));
        for (int i = 0; i < count; i++)
        {
            (xs[i], ys[i]) = Transform(xs[i], ys[i]);
        }

        (int x, int y) = (0, 0);
        if (component.MatchesPoints)
        {
            if (component.ParentPoint >= start - first || component.ChildPoint >= count)
            {
                throw new MalformedFileException(
                    $"A component matches point {component.ChildPoint} of {count} to point {component.ParentPoint} of "
                        + $"{start - first}."
                );
            }

            x = _x[first + component.ParentPoint] - xs[component.ChildPoint];
            y = _y[first + component.ParentPoint] - ys[component.ChildPoint];
        }
        else
        {
            x = (int)component.OffsetX + Whole(delta.X);
            y = (int)component.OffsetY + Whole(delta.Y);

            // FreeType takes the lengths of the matrix's rows here; the outline unhinted is placed by the matrix itself.
            (x, y) = component.ScalesOffset ? Transform(x, y) : (x, y);
            (x, y) = (HintMath.MulFix(x, _scale), HintMath.MulFix(y, _scale));
            if (component.RoundsOffset)
            {
                x = _needsHinting ? HintMath.Round(x) : x;
                y = HintMath.Round(y);
            }
        }

        for (int i = 0; i < count; i++)
        {
            xs[i] += x;
            ys[i] += y;
        }

        (int X, int Y) Transform(int px, int py) =>
            (HintMath.MulFix(px, xx) + HintMath.MulFix(py, yx), HintMath.MulFix(px, xy) + HintMath.MulFix(py, yy));

        static int Fixed(float value) => (int)(value * 65_536);
    }
}
