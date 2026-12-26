using System.Buffers;
using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Psd;

/// <summary>
/// Turns a parsed PSD layer tree into a live <see cref="DocumentRevision"/> with real pixels
/// (FR-FILE-06 tier 1, doc 10 §PSD import). The merged composite decodes through
/// <see cref="PsdCodec"/> into a single surface and stays the path Place uses; this one builds one
/// surface per layer, which is why the ownership dance lives in <see cref="SurfaceCollector"/> rather
/// than being written out per layer.
/// </summary>
internal static class PsdLayerImporter
{
    internal static DocumentRevision BuildRevision(
        byte[] data,
        TileStore store,
        double ppi,
        Action<ImportWarning> warn,
        CancellationToken ct,
        FormatReadLimits? limits = null
    )
    {
        limits ??= FormatReadLimits.Default;
        // ReadStructure owns the signature, the PSB refusal, DocumentLimits.CheckDimensions on the
        // canvas and CheckLayerCount, so every declared size is validated before anything is allocated
        // from it (NFR-10).
        var structure = PsdReader.ReadStructure(data, limits, ct);
        if (structure.ColorMode != PsdColorMode.Rgb)
        {
            throw new UnsupportedFormatException(
                $"PSD colour mode {structure.ColorMode} is not supported; only Rgb documents import " + "as layers today."
            );
        }
        if (structure.Depth is not (8 or 16))
        {
            throw new UnsupportedFormatException($"PSD bit depth {structure.Depth} is not supported; 8 and 16 are.");
        }

        var format = structure.Depth == 16 ? TileFormat.Bgra16 : TileFormat.Bgra8;
        using var surfaces = new SurfaceCollector(store);
        var state = new ImportState(data, structure.Size, format, surfaces, warn, limits, ct);
        var children = Map(PsdLayerTree.Build(structure.Layers), state);
        var root = GroupLayer.NewRoot(structure.Size).WithChildren(children);
        // The revision AddRefs every layer surface in its constructor, so disposing the collector on the
        // way out leaves it sole owner. A throw anywhere above frees them instead, which is the case
        // neither happy path reaches.
        return DocumentRevision.CreateInitial(
            new RevisionId(0),
            structure.Size,
            ppi,
            DepthMath.FromTileFormat(format),
            ColorProfileId.SRgb,
            root
        );
    }

    // PsdLayerTree hands back the file's own bottom-to-top order, and GroupLayer.Children is also
    // bottom-to-top (LayerCompositor.cs:227), so the mapping is the identity — reversing it here would
    // stack every document upside down.
    private static ImmutableArray<LayerNode> Map(ImmutableArray<PsdNode> nodes, ImportState s)
    {
        var children = ImmutableArray.CreateBuilder<LayerNode>(nodes.Length);
        foreach (var node in nodes)
        {
            s.Ct.ThrowIfCancellationRequested();
            children.Add(MapNode(node, s));
        }
        return children.ToImmutable();
    }

    private static LayerNode MapNode(PsdNode node, ImportState s)
    {
        var record = node.Record;
        if (!record.BlendRecognized)
        {
            s.Warn(
                new ImportWarning(
                    ImportWarningKind.TierTwoBlendMode,
                    $"Layer '{record.Name}' uses a blend mode this build does not implement; it was " + "imported as Normal.",
                    record.Name
                )
            );
        }

        var id = new LayerId(s.NextLayerId());
        // A group carries a mask exactly as a layer does, so the mask is built before the branch rather
        // than inside it: passing null on the group side would drop a real group mask with no warning.
        var mask = BuildMask(record, s);
        bool visible = !record.Hidden;
        if (node.IsGroup)
        {
            return new GroupLayer(Common(id, record, visible, mask), Map(node.Children, s));
        }

        if (record.IsZeroArea)
        {
            // D26 (register.json's own acceptance wording for this corpus): a layer with no raster of
            // its own — an adjustment, a fill, a vector shape whose appearance Photoshop did not bake —
            // imports as a HIDDEN placeholder so the stack keeps its shape without the document
            // claiming pixels it does not have.
            s.Warn(
                new ImportWarning(
                    ImportWarningKind.LayerPlaceholder,
                    $"Layer '{record.Name}' stores no pixels of its own and was imported as a hidden "
                        + "placeholder; the composite will differ from Photoshop's.",
                    record.Name
                )
            );
            return new RasterLayer(
                Common(id, record, isVisible: false, mask),
                s.Surfaces.Uniform(s.Canvas, s.Format),
                new PointI(0, 0)
            );
        }

        if (record.Rasterized != PsdRasterizedKind.None)
        {
            string kind = record.Rasterized == PsdRasterizedKind.Text ? "text" : "smart object";
            s.Warn(
                new ImportWarning(
                    ImportWarningKind.LayerRasterized,
                    $"Layer '{record.Name}' is a {kind} layer; the raster Photoshop stored for it was "
                        + $"imported and it is no longer editable as {kind}.",
                    record.Name
                )
            );
        }

        return new RasterLayer(
            Common(id, record, visible, mask),
            BuildRaster(record, s),
            new PointI(record.Bounds.X, record.Bounds.Y)
        );
    }

    private static LayerCommon Common(LayerId id, PsdLayerRecord record, bool isVisible, LayerMask? mask) =>
        new(
            id,
            record.Name,
            isVisible,
            record.Opacity / 255f,
            1f, // PSD's fill opacity lives in an 'iOpa' block this build does not read yet
            record.Blend,
            LayerLocks.None,
            record.Clipping,
            mask,
            LayerEffectStack.Empty,
            0
        );

    // The layer's colour and transparency planes, scattered into one BGRA surface sized by the layer's
    // OWN bounds — a layer routinely covers a fraction of the canvas, and RasterLayer.Offset is what puts
    // it back where the file said.
    private static TileSurface BuildRaster(PsdLayerRecord record, ImportState s)
    {
        int width = record.Bounds.Width;
        int height = record.Bounds.Height;
        s.Limits.CheckDimensions(width, height); // before anything is sized from them (NFR-10)

        int sampleBytes = s.Format.BytesPerPixel / 4;
        int planeBytes = width * height * sampleBytes;
        var planes = new byte[4][];
        try
        {
            long offset = record.ChannelDataOffset;
            foreach (var channel in record.Channels)
            {
                int slot = SlotForChannel(channel.Id);
                if (slot >= 0)
                {
                    // A second plane would replace the first after both were decoded, up to 65,535 of them a layer.
                    if (planes[slot] is not null)
                        throw new MalformedFileException($"Layer '{record.Name}' declares channel {channel.Id} twice.");
                    s.Charge(planeBytes);
                    planes[slot] = ArrayPool<byte>.Shared.Rent(planeBytes);
                    PsdChannelData.Decode(
                        s.ChannelBytes(record.Name, offset, channel.Length),
                        width,
                        height,
                        sampleBytes * 8,
                        planes[slot].AsSpan(0, planeBytes),
                        s.Ct
                    );
                }
                offset += channel.Length;
            }

            // Without a plane the layer is opaque black. Filling its pixels would let a small file with many large layers
            // cost minutes.
            if (planes is [null, null, null, null])
                return s.Surfaces.Uniform(
                    new SizeI(width, height),
                    s.Format,
                    sampleBytes == 1 ? 0xFF00_0000ul : 0xFFFF_0000_0000_0000ul
                );

            return s.Surfaces.Build(
                new SizeI(width, height),
                s.Format,
                writer => Ingest(writer, planes, width, height, sampleBytes, s.Format, s.Ct)
            );
        }
        finally
        {
            foreach (var plane in planes)
            {
                if (plane is not null)
                {
                    ArrayPool<byte>.Shared.Return(plane);
                }
            }
        }
    }

    // Channel -2 is a user mask, and its raster is sized by the mask's own rectangle rather than the
    // layer's. Dropping it silently would render a masked layer at full coverage, which is a visible
    // wrong answer rather than a missing feature.
    private static LayerMask? BuildMask(PsdLayerRecord record, ImportState s)
    {
        if (record.Mask is not { } info || info.Bounds.Width <= 0 || info.Bounds.Height <= 0)
        {
            return null;
        }

        long offset = record.ChannelDataOffset;
        foreach (var channel in record.Channels)
        {
            if (channel.Id != PsdLayerRecord.UserMaskChannel)
            {
                offset += channel.Length;
                continue;
            }
            if (channel.Length <= 2)
            {
                return null; // declared but empty: nothing to carry
            }

            int width = info.Bounds.Width;
            int height = info.Bounds.Height;
            s.Limits.CheckDimensions(width, height);
            int sampleBytes = s.Format.BytesPerPixel / 4;
            s.Charge((long)width * height * sampleBytes);
            byte[] plane = ArrayPool<byte>.Shared.Rent(width * height * sampleBytes);
            try
            {
                PsdChannelData.Decode(
                    s.ChannelBytes(record.Name, offset, channel.Length),
                    width,
                    height,
                    sampleBytes * 8,
                    plane.AsSpan(0, width * height * sampleBytes),
                    s.Ct
                );
                var surface = s.Surfaces.Build(
                    new SizeI(width, height),
                    TileFormat.Alpha8,
                    writer => IngestMask(writer, plane, width, height, sampleBytes, s.Ct)
                );
                return new LayerMask(
                    MaskSurface.FromSurface(surface),
                    info.DefaultValue,
                    new PointI(info.Bounds.X, info.Bounds.Y),
                    enabled: !info.Disabled,
                    // PSD records no layer-to-mask chain-link — its one positional flag says where the
                    // rectangle is measured from, not whether the mask travels with the layer — so this
                    // takes the house default every other mask this build creates is given
                    // (MaskCommands.cs:41) rather than inventing a mapping.
                    linkedToLayer: true
                );
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(plane);
            }
        }
        return null;
    }

    private static void Ingest(
        SurfaceWriter writer,
        byte[]?[] planes,
        int width,
        int height,
        int sampleBytes,
        TileFormat format,
        CancellationToken ct
    )
    {
        int bpp = format.BytesPerPixel;
        int stride = width * bpp;
        const int bandRows = TileFormat.TileSize; // 256; bands align with tile rows
        byte[] band = ArrayPool<byte>.Shared.Rent(stride * bandRows);
        try
        {
            for (int y = 0; y < height; y += bandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(bandRows, height - y);
                FillBand(band.AsSpan(0, rows * stride), planes, width, y, rows, sampleBytes, bpp);
                SurfaceIngest.WriteBands(writer, band.AsSpan(0, rows * stride), y, rows, stride, format);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(band);
        }
    }

    // PSD is planar: a whole plane per channel, never interleaved pixels. Every slot is written on every
    // band — including the ones with no plane — because the band buffer is reused across bands and a slot
    // left alone would carry the previous band's pixels.
    private static void FillBand(Span<byte> band, byte[]?[] planes, int width, int bandY, int rows, int sampleBytes, int bpp)
    {
        int stride = width * bpp;
        for (int slot = 0; slot < 4; slot++)
        {
            var plane = planes[slot];
            for (int row = 0; row < rows; row++)
            {
                var destination = band.Slice(row * stride, stride);
                if (plane is null)
                {
                    // A layer with no transparency plane is opaque; the surface's uniform fill is
                    // transparent, so the alpha slot has to be written rather than left alone.
                    byte fill = slot == 3 ? byte.MaxValue : (byte)0;
                    for (int x = 0; x < width; x++)
                    {
                        destination.Slice((x * bpp) + (slot * sampleBytes), sampleBytes).Fill(fill);
                    }
                    continue;
                }

                var source = plane.AsSpan((bandY + row) * width * sampleBytes, width * sampleBytes);
                if (sampleBytes == 1)
                {
                    for (int x = 0; x < width; x++)
                    {
                        destination[(x * bpp) + slot] = source[x];
                    }
                }
                else
                {
                    // Samples are big-endian in the file and little-endian in a tile.
                    for (int x = 0; x < width; x++)
                    {
                        int at = (x * bpp) + (slot * 2);
                        destination[at] = source[(x * 2) + 1];
                        destination[at + 1] = source[x * 2];
                    }
                }
            }
        }
    }

    // A mask surface is Alpha8 whatever the document's depth, so a 16-bit mask narrows here. The
    // conversion is the exact inverse of DepthMath's ×257 widening, which keeps 0 and full coverage
    // exact rather than drifting a mask edge by one step.
    private static void IngestMask(
        SurfaceWriter writer,
        byte[] plane,
        int width,
        int height,
        int sampleBytes,
        CancellationToken ct
    )
    {
        const int bandRows = TileFormat.TileSize;
        byte[] band = ArrayPool<byte>.Shared.Rent(width * bandRows);
        try
        {
            for (int y = 0; y < height; y += bandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(bandRows, height - y);
                var destination = band.AsSpan(0, rows * width);
                if (sampleBytes == 1)
                {
                    plane.AsSpan(y * width, rows * width).CopyTo(destination);
                }
                else
                {
                    var source = plane.AsSpan(y * width * 2, rows * width * 2);
                    for (int i = 0; i < rows * width; i++)
                    {
                        int value = (source[i * 2] << 8) | source[(i * 2) + 1];
                        destination[i] = (byte)((value + 128) / 257);
                    }
                }
                SurfaceIngest.WriteBands(writer, destination, y, rows, width, TileFormat.Alpha8);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(band);
        }
    }

    // PSD orders its RGB planes red first and a tile is BGRA; -1 is the transparency plane. Anything else
    // (a user mask, a spot channel) is not colour and is not scattered into the surface.
    private static int SlotForChannel(short id) =>
        id switch
        {
            0 => 2,
            1 => 1,
            2 => 0,
            PsdLayerRecord.TransparencyChannel => 3,
            _ => -1,
        };

    private sealed class ImportState(
        byte[] data,
        SizeI canvas,
        TileFormat format,
        SurfaceCollector surfaces,
        Action<ImportWarning> warn,
        FormatReadLimits limits,
        CancellationToken ct
    )
    {
        private uint _nextLayerId;
        private long _decoded;

        public SizeI Canvas { get; } = canvas;
        public TileFormat Format { get; } = format;
        public SurfaceCollector Surfaces { get; } = surfaces;
        public FormatReadLimits Limits { get; } = limits;
        public CancellationToken Ct { get; } = ct;

        public void Charge(long bytes) => Limits.Charge(ref _decoded, bytes);

        public void Warn(ImportWarning warning) => warn(warning);

        public uint NextLayerId() => ++_nextLayerId;

        public ReadOnlySpan<byte> ChannelBytes(string layer, long offset, long length)
        {
            if (offset < 0 || length < 0 || offset + length > data.Length)
            {
                throw new MalformedFileException(
                    $"Layer '{layer}' declares channel data at {offset}..{offset + length}, outside "
                        + $"the {data.Length}-byte file."
                );
            }
            return data.AsSpan((int)offset, (int)length);
        }
    }

    /// <summary>
    /// Owns every surface the import builds until the revision adopts them. One AddRef per surface goes
    /// in here and one Release comes out on dispose, so a throw part-way through a many-layer file frees
    /// every surface built so far exactly once — the direction neither the success path nor a
    /// first-layer failure exercises. Mirrors <c>ZipTileResolver</c>, which does this for .dfp.
    /// </summary>
    private sealed class SurfaceCollector(TileStore store) : IDisposable
    {
        private readonly List<TileSurface> _built = [];

        public TileSurface Uniform(SizeI size, TileFormat format, ulong value = 0) =>
            Track(TileSurface.CreateUniform(size, format, value, store));

        public TileSurface Build(SizeI size, TileFormat format, Action<SurfaceWriter> ingest)
        {
            var baseSurface = TileSurface.CreateUniform(size, format, 0ul, store);
            using var writer = new SurfaceWriter(baseSurface, store);
            ingest(writer);
            var surface = writer.Complete(out var delta);
            // Ownership handoff (Stage-5 canon): take this collector's ref, drop the writer's transient
            // Rent refs, then release the (uniform) pre-images.
            surface.AddRefAll();
            _built.Add(surface);
            delta.ReleaseAfters();
            delta.Dispose();
            return surface;
        }

        private TileSurface Track(TileSurface surface)
        {
            surface.AddRefAll();
            _built.Add(surface);
            return surface;
        }

        public void Dispose()
        {
            foreach (var surface in _built)
            {
                surface.ReleaseAll();
            }
            _built.Clear();
        }
    }
}
