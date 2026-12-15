using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.Sfnt;

// A variable face away from its default. What HVAR and VVAR do not say comes from the glyph's varied outline.
internal sealed class SfntInstance : InstanceData
{
    private readonly SfntFace _face;
    private readonly MetricsVariations.AtLocation? _horizontal;
    private readonly MetricsVariations.AtLocation? _vertical;

    public SfntInstance(SfntFace face, SfntVariations variations, float[] location)
    {
        _face = face;
        Location = location;
        _horizontal = variations.Horizontal?.At(location);
        _vertical = variations.Vertical?.At(location);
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

        return _horizontal?.FindBearingDelta(glyphId) is { } delta ? bearing + delta : GetBounds(glyphId)?.XMin ?? bearing;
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

        return _face.TrueType is { } glyphs && GetBounds(glyphId) is { } box
            ? glyphs.GetPhantoms(glyphId, Location).Top - box.YMax
            : bearing;
    }

    public override float? GetVerticalOrigin(int glyphId)
    {
        if (_face.GetDeclaredVerticalOrigin(glyphId) is { } declared)
        {
            return declared + (_vertical?.FindOriginDelta(glyphId) ?? 0);
        }

        return _face.TrueType is { } glyphs && _face.GetTopSideBearing(glyphId) is not null
            ? glyphs.GetPhantoms(glyphId, Location).Top
            : _face.GetVerticalOrigin(glyphId);
    }

    public override FontBounds? SendOutline(int glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken) =>
        glyphId < _face.GlyphCount && _face.TrueType is { } glyphs
            ? glyphs.Send(glyphId, Location, sink, cancellationToken)
            : _face.SendOutline(glyphId, sink, cancellationToken);

    // The box of the outline as it is sent, whose origin is at x = 0, so its left edge is the side bearing.
    private FontBounds? GetBounds(int glyphId) => _face.TrueType?.Send(glyphId, Location, null, CancellationToken.None);
}
