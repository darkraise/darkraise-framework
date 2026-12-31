using Darkraise.Imaging;
using Darkraise.Text.Fonts.Bitmaps;
using Darkraise.Text.Fonts.Cff;
using Darkraise.Text.Fonts.Color;
using Darkraise.Text.Fonts.TrueType;
using Darkraise.Text.Fonts.TrueType.Hinting;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.Sfnt;

internal sealed class SfntFace : FaceData
{
    private readonly MetricsTable _horizontal;
    private readonly MetricsTable? _vertical;
    private readonly VorgTable? _origins;
    private readonly GlyphNames? _glyphNames;
    private readonly SfntDirectory _directory;
    private readonly MetricsHeader _header;
    private readonly SfntVariations? _variations;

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
        TrueTypeGlyphs? trueType,
        CffFont? cff,
        SfntVariations? variations
    )
    {
        _directory = directory;
        Description = description;
        Style = description.Style;
        GlyphCount = glyphCount;
        Metrics = SfntMetrics.Select(header, description.Os2, description.Post);
        _horizontal = horizontal;
        _vertical = vertical;
        _origins = origins;
        CharacterMaps = characterMaps;
        _glyphNames = glyphNames;
        TrueType = trueType;
        Cff = cff;
        _header = header;
        _variations = variations;
        Location = new float[Axes.Count];
    }

    public SfntDescription Description { get; }

    public override FontFormat Format => Description.Format;

    public override int UnitsPerEm => Description.Head.UnitsPerEm;

    public override FontMatrix Matrix => new(1.0 / UnitsPerEm, 0, 0, 1.0 / UnitsPerEm, 0, 0);

    public override FontBounds Bounds => Description.Head.Bounds;

    public override int GlyphCount { get; }

    public override FontNames Names => Description.Names;

    public override FontStyle Style { get; }

    public override IReadOnlyList<FontAxis> Axes => Description.Variations?.Axes ?? [];

    public override IReadOnlyList<FontNamedInstance> NamedInstances => Description.Variations?.Instances ?? [];

    public override ReadOnlyMemory<float> Location { get; }

    public override FontMetrics Metrics { get; }

    public override CmapTable CharacterMaps { get; }

    // Null for a face with PostScript outlines.
    public TrueTypeGlyphs? TrueType { get; }

    // Null for a face with TrueType outlines.
    public CffFont? Cff { get; }

    private HintPrograms? _hintPrograms;

    public MetricsHeader Header => _header;

    public ReadOnlySpan<TableRecord> Tables => _directory.Records;

    public static SfntFace Load(SfntDirectory directory, LoadContext context, List<FontWarning> warnings)
    {
        var description = SfntDescription.Read(directory, context, warnings);
        context.CancellationToken.ThrowIfCancellationRequested();
        int glyphs = MaxpTable.ParseGlyphCount(directory.Data(directory.Require(SfntTag.Maxp)).Span);
        MetricsHeader header;
        MetricsTable horizontal;
        if (directory.TryGet(SfntTag.Hhea, out TableRecord hheaRecord) && directory.TryGet(SfntTag.Hmtx, out TableRecord hmtx))
        {
            header = MetricsHeader.Parse(directory.Data(hheaRecord).Span, "hhea");
            horizontal = MetricsTable.Parse(directory.Data(hmtx), header.MetricCount, glyphs, "hmtx");
            if (!horizontal.IsComplete)
            {
                warnings.Add(new FontWarning("hmtx", "The hmtx table ends inside its side bearings; the missing ones are 0."));
            }
        }
        else
        {
            // HarfBuzz shapes such a font with a default advance, so it loads, with none of its own.
            string missing = directory.Has(SfntTag.Hhea) ? "hmtx" : "hhea";
            warnings.Add(new FontWarning(missing, $"The font has no {missing} table; its glyphs have no horizontal metrics."));
            header = new MetricsHeader(0, 0, 0, 0);
            horizontal = MetricsTable.None;
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        MetricsTable? vertical = SfntDescription.Optional(
            directory,
            SfntTag.Vmtx,
            warnings,
            record => Vertical(directory, record, glyphs)
        );
        SfntVariations? variations = description.Variations is { } axes
            ? SfntVariations.Load(directory, axes, context, warnings)
            : null;
        context.CancellationToken.ThrowIfCancellationRequested();
        TrueTypeGlyphs? trueType =
            description.Format == FontFormat.TrueType
                ? TrueTypeGlyphs.Load(directory, description.Head, glyphs, horizontal, vertical, variations?.Outlines, context)
                : null;
        CffFont? cff = description.Format is FontFormat.Cff or FontFormat.Cff2
            ? LoadCff(directory, description.Format, glyphs, context)
            : null;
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
            trueType,
            cff,
            variations
        )
        {
            ColorGlyphs = SfntDescription.Optional(
                directory,
                SfntTag.Colr,
                warnings,
                record => context.Share(record, () => ColrTable.Parse(directory.Data(record), context))
            ),
            Palettes = SfntDescription.Optional(
                directory,
                SfntTag.Cpal,
                warnings,
                record => CpalTable.Parse(directory.Data(record))
            ),
            ColorBitmaps =
                SfntDescription.Optional(
                    directory,
                    SfntTag.Sbix,
                    warnings,
                    record => (BitmapStrikes)SbixTable.Parse(directory.Data(record), glyphs)
                ) ?? LoadBitmaps(directory, SfntTag.Cblc, SfntTag.Cbdt, warnings),
            Bitmaps = LoadBitmaps(directory, SfntTag.Eblc, SfntTag.Ebdt, warnings),
        };
    }

    private static BitmapTables? LoadBitmaps(SfntDirectory directory, uint places, uint data, List<FontWarning> warnings) =>
        directory.TryGet(data, out TableRecord bitmaps)
            ? SfntDescription.Optional(
                directory,
                places,
                warnings,
                record => BitmapTables.Parse(directory.Data(record), directory.Data(bitmaps), data == SfntTag.Cbdt)
            )
            : null;

    public override InstanceData At(ReadOnlySpan<FontVariation> settings)
    {
        if (_variations is null)
        {
            return this;
        }

        float[] location = _variations.Normalize(settings);
        return location.AsSpan().ContainsAnyExcept(0f) ? new SfntInstance(this, _variations, location) : this;
    }

    public FontMetrics GetMetrics(MvarTable.MetricDeltas deltas) =>
        SfntMetrics.Select(_header, Description.Os2, Description.Post, deltas);

    public override bool TryGetTable(uint tag, out ReadOnlyMemory<byte> data)
    {
        bool found = _directory.TryGet(tag, out TableRecord record);
        data = found ? _directory.Data(record) : default;
        return found;
    }

    public override float GetAdvanceWidth(int glyphId) => glyphId < GlyphCount ? _horizontal.GetAdvance(glyphId) : 0;

    public override float GetLeftSideBearing(int glyphId) => glyphId < GlyphCount ? _horizontal.GetSideBearing(glyphId) : 0;

    public override float? GetAdvanceHeight(int glyphId) => glyphId < GlyphCount ? _vertical?.GetAdvance(glyphId) : null;

    public override float? GetTopSideBearing(int glyphId) => glyphId < GlyphCount ? _vertical?.GetSideBearing(glyphId) : null;

    public override float? GetVerticalOrigin(int glyphId)
    {
        if (glyphId >= GlyphCount)
        {
            return null;
        }

        if (_origins is not null)
        {
            return _origins.GetOriginY(glyphId);
        }

        if (_vertical is null)
        {
            return null;
        }

        float top = TrueType?.GetTop(glyphId) ?? Cff?.GetBounds(glyphId)?.YMax ?? 0;
        return top + _vertical.GetSideBearing(glyphId);
    }

    public override float? GetDeclaredVerticalOrigin(int glyphId) => glyphId < GlyphCount ? _origins?.GetOriginY(glyphId) : null;

    public bool HasVerticalMetrics => _vertical is not null;

    public bool HasHorizontalMetrics => _horizontal != MetricsTable.None;

    public override float? GetPhantomTop(int glyphId, MetricWork work)
    {
        if (_vertical is null || TrueType is null)
        {
            return null;
        }

        return glyphId < GlyphCount ? TrueType.GetTop(glyphId) + _vertical.GetSideBearing(glyphId) : 0;
    }

    public override bool TryGetExtentBox(int glyphId, MetricWork work, out FontBounds box)
    {
        box = default;
        if (glyphId >= GlyphCount)
        {
            return false;
        }

        if (TrueType is { } glyphs)
        {
            // HarfBuzz's undocumented rasterizer behaviour: the glyph shifts left by its declared left edge less its side
            // bearing, so the box starts at the side bearing.
            if (glyphs.GetDeclaredBounds(glyphId) is { } declared)
            {
                float left = Math.Min(declared.XMin, declared.XMax);
                float bearing = _horizontal.FindSideBearing(glyphId) ?? left;
                box = new FontBounds(
                    bearing,
                    Math.Min(declared.YMin, declared.YMax),
                    bearing + Math.Max(declared.XMin, declared.XMax) - left,
                    Math.Max(declared.YMin, declared.YMax)
                );
            }

            return true;
        }

        if (Cff is { } cff)
        {
            box = ExtentBox.FromControlPoints(cff.GetBounds(glyphId, default, work));
            return true;
        }

        return false;
    }

    public override FontBounds? SendOutline(
        int glyphId,
        IGlyphOutlineSink sink,
        CancellationToken cancellationToken,
        MetricWork? work = null
    )
    {
        if (glyphId >= GlyphCount)
        {
            return null;
        }

        return TrueType is null
            ? Cff?.Send(glyphId, default, sink, cancellationToken, work)
            : TrueType.Send(glyphId, default, sink, cancellationToken, work);
    }

    public override HintedGlyphs? Hint(int size, CancellationToken cancellationToken) =>
        TrueType is null ? null : HintedGlyphs.Create(this, default, null, null, size, ref _hintPrograms, cancellationToken);

    public override string? GetGlyphName(int glyphId) =>
        glyphId < GlyphCount ? Cff?.GetGlyphName(glyphId) ?? _glyphNames?.GetName(glyphId) : null;

    private static CffFont LoadCff(SfntDirectory directory, FontFormat format, int glyphs, LoadContext context)
    {
        TableRecord record = directory.Require(format == FontFormat.Cff2 ? SfntTag.Cff2 : SfntTag.Cff);
        CffFont cff = context.Share(
            record,
            () =>
                format == FontFormat.Cff2
                    ? CffFont.ParseVersion2(directory.Data(record), context)
                    : CffFont.Parse(directory.Data(record), standsAlone: false, context)
        );
        return cff.GlyphCount >= glyphs
            ? cff
            : throw new MalformedFileException($"The {format} outlines are of {cff.GlyphCount} of the font's {glyphs} glyphs.");
    }

    private static MetricsTable Vertical(SfntDirectory directory, TableRecord record, int glyphs)
    {
        var header = MetricsHeader.Parse(directory.Data(directory.Require(SfntTag.Vhea)).Span, "vhea");
        var metrics = MetricsTable.Parse(directory.Data(record), header.MetricCount, glyphs, "vmtx");
        return metrics.IsComplete ? metrics : throw new MalformedFileException("The vmtx table ends inside its side bearings.");
    }
}
