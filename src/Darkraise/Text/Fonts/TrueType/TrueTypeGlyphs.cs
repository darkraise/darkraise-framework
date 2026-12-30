using Darkraise.Imaging;
using Darkraise.Text.Fonts.Sfnt;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.TrueType;

// The glyf table of a face, whose glyphs are read when asked for. An empty location is the face's default.
internal sealed class TrueTypeGlyphs
{
    private readonly ReadOnlyMemory<byte> _data;
    private readonly LocaTable _locations;
    private readonly int _glyphCount;
    private readonly MetricsTable _horizontal;
    private readonly MetricsTable? _vertical;
    private readonly GvarTable? _variations;
    private readonly FontLimits _limits;

    private TrueTypeGlyphs(
        ReadOnlyMemory<byte> data,
        LocaTable locations,
        int glyphCount,
        MetricsTable horizontal,
        MetricsTable? vertical,
        GvarTable? variations,
        FontLimits limits
    )
    {
        _data = data;
        _locations = locations;
        _glyphCount = glyphCount;
        _horizontal = horizontal;
        _vertical = vertical;
        _variations = variations;
        _limits = limits;
    }

    public static TrueTypeGlyphs Load(
        SfntDirectory directory,
        HeadTable head,
        int glyphCount,
        MetricsTable horizontal,
        MetricsTable? vertical,
        GvarTable? variations,
        LoadContext context
    )
    {
        ReadOnlyMemory<byte> data = directory.Data(directory.Require(SfntTag.Glyf));
        var locations = LocaTable.Parse(
            directory.Data(directory.Require(SfntTag.Loca)),
            head.GlyphOffsetFormat,
            glyphCount,
            data.Length,
            context.CancellationToken
        );
        return new TrueTypeGlyphs(data, locations, glyphCount, horizontal, vertical, variations, context.Limits);
    }

    // The glyph is put together before any of it is sent, so a damaged one sends nothing.
    public FontBounds? Send(
        int glyphId,
        ReadOnlyMemory<float> location,
        IGlyphOutlineSink? sink,
        CancellationToken cancellationToken,
        MetricWork? metric = null
    )
    {
        TrueTypeOutline outline = Build(glyphId, location, cancellationToken, metric);
        var bounded = new BoundingSink(sink);
        outline.Send(bounded);
        return bounded.Bounds;
    }

    public TrueTypeOutline Build(
        int glyphId,
        ReadOnlyMemory<float> location,
        CancellationToken cancellationToken,
        MetricWork? metric = null
    )
    {
        try
        {
            return TrueTypeOutline.Build(this, glyphId, location, new GlyphWork(_limits, cancellationToken, metric));
        }
        catch (MalformedFileException e)
        {
            throw GlyphWork.Damaged(glyphId, e);
        }
    }

    // The box the glyph declares; null for a glyph without an outline.
    public FontBounds? GetDeclaredBounds(int glyphId)
    {
        try
        {
            return TrueTypeGlyph.ParseBounds(GetData(glyphId).Span);
        }
        catch (MalformedFileException e)
        {
            throw GlyphWork.Damaged(glyphId, e);
        }
    }

    // The top edge the glyph declares; 0 for a glyph without an outline.
    public float GetTop(int glyphId)
    {
        try
        {
            return TrueTypeGlyph.ParseBounds(GetData(glyphId).Span)?.YMax ?? 0;
        }
        catch (MalformedFileException e)
        {
            throw GlyphWork.Damaged(glyphId, e);
        }
    }

    public TrueTypeGlyph Read(int glyphId, GlyphWork work) =>
        glyphId < _glyphCount
            ? TrueTypeGlyph.Parse(GetData(glyphId), work)
            : throw new MalformedFileException($"A component names glyph {glyphId} of {_glyphCount}.");

    // The glyph's own phantom points, whatever its components say.
    public PhantomPoints GetPhantoms(int glyphId, ReadOnlyMemory<float> location, MetricWork? metric = null)
    {
        try
        {
            var work = new GlyphWork(_limits, metric?.CancellationToken ?? CancellationToken.None, metric);
            TrueTypeGlyph glyph = Read(glyphId, work);
            return GetPhantoms(glyphId, glyph.Bounds, GetDeltas(glyphId, glyph, location.Span, work));
        }
        catch (MalformedFileException e)
        {
            throw GlyphWork.Damaged(glyphId, e);
        }
    }

    // A glyph with no outline, or whose side bearing the font does not hold, has its origin at 0.
    public PhantomPoints GetPhantoms(int glyphId, FontBounds? bounds, ReadOnlySpan<PointDelta> deltas)
    {
        float origin = bounds is { } box && _horizontal.FindSideBearing(glyphId) is { } bearing ? box.XMin - bearing : 0;
        float top = _vertical is null ? 0 : (bounds?.YMax ?? 0) + _vertical.GetSideBearing(glyphId);
        var points = new PhantomPoints(
            origin,
            origin + _horizontal.GetAdvance(glyphId),
            top,
            top - (_vertical?.GetAdvance(glyphId) ?? 0)
        );
        return deltas.IsEmpty ? points : points.Move(deltas[^PhantomPoints.Count..]);
    }

    public ReadOnlySpan<PointDelta> GetDeltas(int glyphId, TrueTypeGlyph glyph, ReadOnlySpan<float> location, GlyphWork work) =>
        _variations is null || location.IsEmpty ? [] : _variations.GetDeltas(glyphId, glyph, location, work);

    public FontLimits Limits => _limits;

    public ReadOnlyMemory<byte> GetData(int glyphId) => _data[_locations.GetRange(glyphId)];
}
