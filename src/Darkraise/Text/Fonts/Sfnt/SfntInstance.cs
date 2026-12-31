using Darkraise.Text.Fonts.TrueType.Hinting;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.Sfnt;

// A variable face away from its default. What HVAR and VVAR do not say comes from the glyph's varied outline. Outlines in
// a CFF table, version 1, do not vary.
internal sealed class SfntInstance : InstanceData
{
    private readonly SfntFace _face;
    private readonly MetricsVariations.AtLocation? _horizontal;
    private readonly MetricsVariations.AtLocation? _vertical;

    // How far each region of the CFF2 table's variation store applies.
    private readonly float[] _scales;

    public SfntInstance(SfntFace face, SfntVariations variations, float[] location)
    {
        _face = face;
        Location = location;
        _horizontal = variations.Horizontal?.At(location);
        _vertical = variations.Vertical?.At(location);
        _scales = face.Cff?.Variations?.GetScales(location) ?? [];
        Metrics = face.GetMetrics(variations.Metrics?.At(location) ?? default);
    }

    public override ReadOnlyMemory<float> Location { get; }

    public override FontMetrics Metrics { get; }

    public override float GetAdvanceWidth(int glyphId)
    {
        if (glyphId >= _face.GlyphCount)
        {
            return 0;
        }

        return _horizontal is null && _face.TrueType is { } glyphs
            ? glyphs.GetPhantoms(glyphId, Location).Width
            : _face.GetAdvanceWidth(glyphId) + (_horizontal?.GetAdvanceDelta(glyphId) ?? 0);
    }

    public override float GetLeftSideBearing(int glyphId)
    {
        float bearing = _face.GetLeftSideBearing(glyphId);
        if (glyphId >= _face.GlyphCount)
        {
            return bearing;
        }

        return _horizontal?.FindBearingDelta(glyphId) is { } delta ? bearing + delta
            : _face.Format == FontFormat.Cff ? bearing
            : GetBounds(glyphId)?.XMin ?? bearing;
    }

    public override float? GetAdvanceHeight(int glyphId)
    {
        if (_face.GetAdvanceHeight(glyphId) is not { } height)
        {
            return null;
        }

        return _vertical is null && _face.TrueType is { } glyphs
            ? glyphs.GetPhantoms(glyphId, Location).Height
            : height + (_vertical?.GetAdvanceDelta(glyphId) ?? 0);
    }

    public override float? GetTopSideBearing(int glyphId)
    {
        if (_face.GetTopSideBearing(glyphId) is not { } bearing)
        {
            return null;
        }

        if (_vertical?.FindBearingDelta(glyphId) is { } delta)
        {
            return bearing + delta;
        }

        if (_face.Format == FontFormat.Cff)
        {
            return bearing;
        }

        // Without VORG nothing says where a CFF2 glyph's origin goes, so the bearing stays and the origin moves.
        float? origin = _face.TrueType is { } glyphs
            ? glyphs.GetPhantoms(glyphId, Location).Top
            : GetDeclaredVerticalOrigin(glyphId);
        return origin is { } top && GetBounds(glyphId) is { } box ? top - box.YMax : bearing;
    }

    public override float? GetVerticalOrigin(int glyphId)
    {
        if (GetDeclaredVerticalOrigin(glyphId) is { } declared)
        {
            return declared;
        }

        if (_face.GetTopSideBearing(glyphId) is null)
        {
            return null;
        }

        return _face.TrueType is { } glyphs
            ? glyphs.GetPhantoms(glyphId, Location).Top
            : (GetBounds(glyphId)?.YMax ?? 0) + GetTopSideBearing(glyphId);
    }

    public override FontBounds? SendOutline(
        int glyphId,
        IGlyphOutlineSink sink,
        CancellationToken cancellationToken,
        MetricWork? work = null
    ) => glyphId < _face.GlyphCount ? Send(glyphId, sink, cancellationToken, work) : null;

    public override float GetAdvanceWidth(int glyphId, MetricWork work)
    {
        if (glyphId >= _face.GlyphCount)
        {
            return 0;
        }

        return _horizontal is null && _face.TrueType is { } glyphs
            ? glyphs.GetPhantoms(glyphId, Location, work).Width
            : _face.GetAdvanceWidth(glyphId) + (_horizontal?.GetAdvanceDelta(glyphId) ?? 0);
    }

    public override float? GetAdvanceHeight(int glyphId, MetricWork work)
    {
        if (_face.GetAdvanceHeight(glyphId) is not { } height)
        {
            return null;
        }

        return _vertical is null && _face.TrueType is { } glyphs
            ? glyphs.GetPhantoms(glyphId, Location, work).Height
            : height + (_vertical?.GetAdvanceDelta(glyphId) ?? 0);
    }

    public override float? GetPhantomTop(int glyphId, MetricWork work)
    {
        if (!_face.HasVerticalMetrics || _face.TrueType is not { } glyphs)
        {
            return null;
        }

        return glyphId < _face.GlyphCount ? glyphs.GetPhantoms(glyphId, Location, work).Top : 0;
    }

    public override bool TryGetExtentBox(int glyphId, MetricWork work, out FontBounds box)
    {
        box = default;
        if (glyphId >= _face.GlyphCount)
        {
            return false;
        }

        if (_face.TrueType is { } glyphs)
        {
            // HarfBuzz's points aggregator: an empty box on either axis is no box at all.
            FontBounds? points = glyphs.Send(glyphId, Location, null, work.CancellationToken, work);
            box = points is { } b && b.XMin < b.XMax && b.YMin < b.YMax ? b : default;
            return true;
        }

        if (_face.Cff is { } cff)
        {
            box = ExtentBox.FromControlPoints(cff.GetBounds(glyphId, _scales, work));
            return true;
        }

        return false;
    }

    public override float? GetDeclaredVerticalOrigin(int glyphId) =>
        _face.GetDeclaredVerticalOrigin(glyphId) is { } origin ? origin + (_vertical?.FindOriginDelta(glyphId) ?? 0) : null;

    private HintPrograms? _hintPrograms;

    public override HintedGlyphs? Hint(int size, CancellationToken cancellationToken) =>
        _face.TrueType is null
            ? null
            : HintedGlyphs.Create(_face, Location, _horizontal, _vertical, size, ref _hintPrograms, cancellationToken);

    // The box of the outline as it is sent, whose origin is at x = 0, so its left edge is the side bearing.
    private FontBounds? GetBounds(int glyphId) => Send(glyphId, null, CancellationToken.None);

    private FontBounds? Send(
        int glyphId,
        IGlyphOutlineSink? sink,
        CancellationToken cancellationToken,
        MetricWork? work = null
    ) =>
        _face.TrueType is { } glyphs
            ? glyphs.Send(glyphId, Location, sink, cancellationToken, work)
            : _face.Cff?.Send(glyphId, _scales, sink, cancellationToken, work);
}
