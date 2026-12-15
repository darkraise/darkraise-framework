using Darkraise.Imaging;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.TrueType;

// The glyf table of a face, whose glyphs are read when asked for.
internal sealed class TrueTypeGlyphs
{
    private readonly ReadOnlyMemory<byte> _data;
    private readonly LocaTable _locations;
    private readonly int _glyphCount;
    private readonly MetricsTable _metrics;
    private readonly FontLimits _limits;

    private TrueTypeGlyphs(
        ReadOnlyMemory<byte> data,
        LocaTable locations,
        int glyphCount,
        MetricsTable metrics,
        FontLimits limits
    )
    {
        _data = data;
        _locations = locations;
        _glyphCount = glyphCount;
        _metrics = metrics;
        _limits = limits;
    }

    public static TrueTypeGlyphs Load(
        SfntDirectory directory,
        HeadTable head,
        int glyphCount,
        MetricsTable metrics,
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
        return new TrueTypeGlyphs(data, locations, glyphCount, metrics, context.Limits);
    }

    // The glyph is put together before any of it is sent, so a damaged one sends nothing.
    public FontBounds? Send(int glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken)
    {
        TrueTypeOutline outline = Build(glyphId, cancellationToken);
        var bounded = new BoundingSink(sink);
        outline.Send(bounded);
        return bounded.Bounds;
    }

    public TrueTypeOutline Build(int glyphId, CancellationToken cancellationToken)
    {
        try
        {
            return TrueTypeOutline.Build(this, glyphId, new GlyphWork(_limits, cancellationToken));
        }
        catch (MalformedFileException e)
        {
            throw Damaged(glyphId, e);
        }
    }

    // The top edge the glyph declares; 0 for a glyph without an outline.
    public float GetTop(int glyphId)
    {
        try
        {
            return TrueTypeGlyph.ParseBounds(Data(glyphId).Span)?.YMax ?? 0;
        }
        catch (MalformedFileException e)
        {
            throw Damaged(glyphId, e);
        }
    }

    public TrueTypeGlyph Read(int glyphId, GlyphWork work) =>
        glyphId < _glyphCount
            ? TrueTypeGlyph.Parse(Data(glyphId), work)
            : throw new MalformedFileException($"A component names glyph {glyphId} of {_glyphCount}.");

    // A glyph with no outline, or whose side bearing the font does not hold, has its origin at 0.
    public PhantomPoints GetPhantoms(int glyphId, FontBounds? bounds)
    {
        float origin = bounds is { } box && _metrics.FindSideBearing(glyphId) is { } bearing ? box.XMin - bearing : 0;
        return new PhantomPoints(origin, origin + _metrics.GetAdvance(glyphId));
    }

    private ReadOnlyMemory<byte> Data(int glyphId) => _data[_locations.GetRange(glyphId)];

    private static MalformedFileException Damaged(int glyphId, MalformedFileException cause) =>
        new($"Glyph {glyphId} is damaged: {cause.Message}", cause);
}
