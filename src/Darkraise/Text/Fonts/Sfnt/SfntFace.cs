using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Sfnt;

internal sealed class SfntFace
{
    private readonly MetricsTable _horizontal;
    private readonly MetricsTable? _vertical;
    private readonly VorgTable? _origins;
    private readonly SfntDirectory _directory;

    private SfntFace(
        SfntDirectory directory,
        SfntDescription description,
        int glyphCount,
        MetricsHeader header,
        MetricsTable horizontal,
        MetricsTable? vertical,
        VorgTable? origins
    )
    {
        _directory = directory;
        Description = description;
        GlyphCount = glyphCount;
        Metrics = SfntMetrics.Select(header, description.Os2, description.Post);
        _horizontal = horizontal;
        _vertical = vertical;
        _origins = origins;
    }

    public SfntDescription Description { get; }

    public int GlyphCount { get; }

    public FontMetrics Metrics { get; }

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
        return new SfntFace(directory, description, glyphs, header, horizontal, vertical, origins);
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

    public float? GetVerticalOrigin(int glyphId) => glyphId < GlyphCount ? _origins?.GetOriginY(glyphId) : null;

    private static MetricsTable Vertical(SfntDirectory directory, TableRecord record, int glyphs)
    {
        var header = MetricsHeader.Parse(directory.Data(directory.Require(SfntTag.Vhea)).Span, "vhea");
        var metrics = MetricsTable.Parse(directory.Data(record), header.MetricCount, glyphs, "vmtx");
        return metrics.IsComplete ? metrics : throw new MalformedFileException("The vmtx table ends inside its side bearings.");
    }
}
