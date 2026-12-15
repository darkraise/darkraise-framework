using Darkraise.Imaging;
using Darkraise.Text.Fonts.TrueType;

namespace Darkraise.Text.Fonts.Sfnt;

internal sealed class SfntFace
{
    private readonly MetricsTable _horizontal;
    private readonly MetricsTable? _vertical;
    private readonly VorgTable? _origins;
    private readonly GlyphNames? _glyphNames;
    private readonly SfntDirectory _directory;

    private SfntFace(
        SfntDirectory directory,
        SfntDescription description,
        int glyphCount,
        MetricsHeader header,
        MetricsTable horizontal,
        MetricsTable? vertical,
        VorgTable? origins,
        CmapTable characterMaps,
        GlyphNames? glyphNames,
        TrueTypeGlyphs? trueType
    )
    {
        _directory = directory;
        Description = description;
        GlyphCount = glyphCount;
        Metrics = SfntMetrics.Select(header, description.Os2, description.Post);
        _horizontal = horizontal;
        _vertical = vertical;
        _origins = origins;
        CharacterMaps = characterMaps;
        _glyphNames = glyphNames;
        TrueType = trueType;
    }

    public SfntDescription Description { get; }

    public int GlyphCount { get; }

    public FontMetrics Metrics { get; }

    public CmapTable CharacterMaps { get; }

    // Null for a face with PostScript outlines.
    public TrueTypeGlyphs? TrueType { get; }

    public ReadOnlySpan<TableRecord> Tables => _directory.Records;

    public static SfntFace Load(SfntDirectory directory, LoadContext context, List<FontWarning> warnings)
    {
        var description = SfntDescription.Read(directory, context, warnings);
        context.CancellationToken.ThrowIfCancellationRequested();
        int glyphs = MaxpTable.ParseGlyphCount(directory.Data(directory.Require(SfntTag.Maxp)).Span);
        var header = MetricsHeader.Parse(directory.Data(directory.Require(SfntTag.Hhea)).Span, "hhea");
        ReadOnlyMemory<byte> hmtx = directory.Data(directory.Require(SfntTag.Hmtx));
        var horizontal = MetricsTable.Parse(hmtx, header.MetricCount, glyphs, "hmtx");
        if (!horizontal.IsComplete)
        {
            warnings.Add(new FontWarning("hmtx", "The hmtx table ends inside its side bearings; the missing ones are 0."));
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        TrueTypeGlyphs? trueType =
            description.Format == FontFormat.TrueType
                ? TrueTypeGlyphs.Load(directory, description.Head, glyphs, horizontal, context)
                : null;
        MetricsTable? vertical = SfntDescription.Optional(
            directory,
            SfntTag.Vmtx,
            warnings,
            record => Vertical(directory, record, glyphs)
        );
        VorgTable? origins = SfntDescription.Optional(
            directory,
            SfntTag.Vorg,
            warnings,
            record => VorgTable.Parse(directory.Data(record))
        );
        context.CancellationToken.ThrowIfCancellationRequested();
        CmapTable? maps = SfntDescription.Optional(
            directory,
            SfntTag.Cmap,
            warnings,
            record => context.Share(record, () => CmapTable.Parse(directory.Data(record), glyphs, context), glyphs)
        );
        if (maps?.Damage is { } damage)
        {
            warnings.Add(new FontWarning("cmap", damage));
        }

        // A post table whose header is damaged was left out, and warned of, with the description.
        GlyphNames? names = description.Post is null
            ? null
            : SfntDescription.Optional(
                directory,
                SfntTag.Post,
                warnings,
                record => context.Share(record, () => GlyphNames.Parse(directory.Data(record), context))
            );
        return new SfntFace(
            directory,
            description,
            glyphs,
            header,
            horizontal,
            vertical,
            origins,
            maps ?? CmapTable.None,
            names,
            trueType
        );
    }

    public bool TryGetTable(uint tag, out ReadOnlyMemory<byte> data)
    {
        bool found = _directory.TryGet(tag, out TableRecord record);
        data = found ? _directory.Data(record) : default;
        return found;
    }

    public float GetAdvanceWidth(int glyphId) => glyphId < GlyphCount ? _horizontal.GetAdvance(glyphId) : 0;

    public float GetLeftSideBearing(int glyphId) => glyphId < GlyphCount ? _horizontal.GetSideBearing(glyphId) : 0;

    public float? GetAdvanceHeight(int glyphId) => glyphId < GlyphCount ? _vertical?.GetAdvance(glyphId) : null;

    public float? GetTopSideBearing(int glyphId) => glyphId < GlyphCount ? _vertical?.GetSideBearing(glyphId) : null;

    public float? GetVerticalOrigin(int glyphId)
    {
        if (glyphId >= GlyphCount)
        {
            return null;
        }

        if (_origins is not null)
        {
            return _origins.GetOriginY(glyphId);
        }

        return _vertical is null ? null : TrueType?.GetTop(glyphId) + _vertical.GetSideBearing(glyphId);
    }

    public FontBounds? SendOutline(int glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken)
    {
        if (TrueType is null)
        {
            throw new UnsupportedFormatException($"The outlines of a {Description.Format} font are not read yet.");
        }

        return glyphId < GlyphCount ? TrueType.Send(glyphId, sink, cancellationToken) : null;
    }

    public string? GetGlyphName(int glyphId) => glyphId < GlyphCount ? _glyphNames?.GetName(glyphId) : null;

    private static MetricsTable Vertical(SfntDirectory directory, TableRecord record, int glyphs)
    {
        var header = MetricsHeader.Parse(directory.Data(directory.Require(SfntTag.Vhea)).Span, "vhea");
        var metrics = MetricsTable.Parse(directory.Data(record), header.MetricCount, glyphs, "vmtx");
        return metrics.IsComplete ? metrics : throw new MalformedFileException("The vmtx table ends inside its side bearings.");
    }
}
