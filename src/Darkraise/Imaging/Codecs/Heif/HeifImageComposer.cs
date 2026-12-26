// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/read.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Heif;

// Turns a description into pixels through a codec's decoder: grids assembled from the tiles a region touches as
// libavif's avifDecoderDataCopyTileToImage places them, alpha joined, YUV converted to RGB, then the clean aperture.
// Each coded item's data is read once per composer; every plane is charged to the call's budget.
internal sealed class HeifImageComposer(
    string formatId,
    HeifImageDescription description,
    IHeifCodedImageDecoder decoder,
    HeifDecodeBudget budget
)
{
    private const int AuxiliaryBandRows = 16;
    private const string ColourUnspecified = "heif.colour-unspecified";

    private readonly Dictionary<uint, byte[]> _data = [];
    private readonly Dictionary<uint, YuvHeader> _headers = [];

    // What Compose reports, from the coded items' headers only.
    public ImageInfo Identify(CancellationToken cancellationToken) => Info(Resolve(cancellationToken));

    // The primary image, its alpha joined, in the clean aperture's coordinates; Region selects part of it.
    public ImageInfo Compose(DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        Resolution resolution = Resolve(cancellationToken);
        SizeI size = description.Primary.Size;
        RectI crop = description.Transforms.CleanAperture ?? new RectI(0, 0, size.Width, size.Height);
        var delivered = new RectI(0, 0, crop.Width, crop.Height);
        RectI extent = request.Region is { } region ? RectI.Intersect(region, delivered) : delivered;
        if (extent.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                $"The region {request.Region} misses the {crop.Width}x{crop.Height} image."
            );
        }

        var stored = new RectI(crop.X + extent.X, crop.Y + extent.Y, extent.Width, extent.Height);
        YuvLayout? alphaLayout = resolution.AlphaHeader?.Layout;
        RectI rect = Align(Widen(stored, resolution.Header.Layout, size), resolution.Header.Layout, alphaLayout, size);
        YuvPlanes colour = Planes(description.Primary, rect, cancellationToken);
        YuvPlanes? alpha = description.Alpha is { } a ? Planes(a.Image, rect, cancellationToken) : null;
        try
        {
            var inner = new RectI(stored.X - rect.X, stored.Y - rect.Y, stored.Width, stored.Height);
            var header = new ImageHeader(
                new SizeI(crop.Width, crop.Height),
                resolution.Format,
                description.Transforms.Orientation,
                description.IccProfile,
                extent
            );
            YuvToRgb.Convert(
                colour,
                alpha,
                description.Alpha?.Premultiplied ?? false,
                resolution.Colour,
                new HeifTransforms(inner, description.Transforms.Orientation),
                null,
                description.IccProfile,
                new HeaderSink(sink, header),
                cancellationToken
            );
        }
        finally
        {
            Release(colour);
            if (alpha is not null)
            {
                Release(alpha);
            }
        }

        return Info(resolution);
    }

    // One auxiliary alone: its stored image cropped by its own clean aperture, samples as decoded (Gray8 up to 8 bits,
    // else Gray16 holding the native values), never rescaled.
    public AuxiliaryInfo ComposeAuxiliary(HeifAuxiliaryItem item, IPixelSink graySink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(graySink);
        YuvHeader header = Header(item.Image, cancellationToken);
        RectI crop = item.Transforms.CleanAperture ?? new RectI(0, 0, item.Size.Width, item.Size.Height);
        RectI rect = Align(crop, header.Layout, null, item.Size);
        YuvPlanes planes = Planes(item.Image, rect, cancellationToken);
        PixelFormat format = header.LumaDepth <= 8 ? PixelFormat.Gray8 : PixelFormat.Gray16;
        int bytes = format == PixelFormat.Gray8 ? 1 : 2;
        try
        {
            var delivered = new RectI(0, 0, crop.Width, crop.Height);
            graySink.Begin(
                new ImageHeader(new SizeI(crop.Width, crop.Height), format, item.Transforms.Orientation, null, delivered)
            );
            int stride = crop.Width * bytes;
            byte[] band = CodecBuffers.Rent(stride * Math.Min(AuxiliaryBandRows, crop.Height));
            try
            {
                for (int top = 0; top < crop.Height; top += AuxiliaryBandRows)
                {
                    CodecCheckpoints.Check(CodecCheckpoints.HeifAuxiliaryBand, top, cancellationToken);
                    int count = Math.Min(AuxiliaryBandRows, crop.Height - top);
                    for (int k = 0; k < count; k++)
                    {
                        ReadOnlySpan<ushort> row = planes.Y.AsSpan(
                            ((crop.Y - rect.Y + top + k) * planes.Width) + (crop.X - rect.X),
                            crop.Width
                        );
                        Span<byte> output = band.AsSpan(k * stride, stride);
                        if (bytes == 1)
                        {
                            for (int x = 0; x < row.Length; x++)
                            {
                                output[x] = (byte)row[x];
                            }
                        }
                        else
                        {
                            row.CopyTo(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(output));
                        }
                    }

                    graySink.WriteRows(0, top, count, band.AsSpan(0, count * stride), stride);
                }
            }
            finally
            {
                CodecBuffers.Return(band);
            }
        }
        finally
        {
            Release(planes);
        }

        return new AuxiliaryInfo(
            item.Size,
            item.Transforms.CleanAperture,
            new SizeI(crop.Width, crop.Height),
            header.LumaDepth,
            header.FullRange,
            item.Transforms.Orientation,
            format
        );
    }

    // A region of a node's stored image as planes, the region rounded outward to the node's chroma grid.
    public ComposedPlanes ComposePlanes(HeifImageNode node, RectI? region, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(node);
        YuvHeader header = Header(node, cancellationToken);
        var whole = new RectI(0, 0, node.Size.Width, node.Size.Height);
        RectI wanted = region is { } r ? RectI.Intersect(r, whole) : whole;
        if (wanted.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(nameof(region), $"The region {region} misses the {whole} image.");
        }

        RectI rect = Align(wanted, header.Layout, null, node.Size);
        return new ComposedPlanes(Planes(node, rect, cancellationToken), new PointI(rect.X, rect.Y));
    }

    private sealed record Resolution(
        YuvHeader Header,
        YuvHeader? AlphaHeader,
        CicpColour Colour,
        PixelFormat Format,
        IReadOnlyList<DecodeWarning> Warnings
    );

    private Resolution Resolve(CancellationToken cancellationToken)
    {
        YuvHeader header = Header(description.Primary, cancellationToken);
        YuvHeader? alpha = description.Alpha is { } a ? Header(a.Image, cancellationToken) : null;
        if (alpha is not null && alpha.LumaDepth != header.LumaDepth)
        {
            throw new UnsupportedFormatException(
                $"The alpha item {description.Alpha!.ItemId} is {alpha.LumaDepth}-bit, its colour item {header.LumaDepth}-bit; alpha of another depth is not supported."
            );
        }

        CicpColour colour;
        DecodeWarning[] warnings = [];
        if (description.Nclx is { } nclx)
        {
            colour = nclx;
        }
        else if (header.BitstreamColour is { } bitstream)
        {
            colour = bitstream with { FullRange = header.FullRange };
        }
        else
        {
            colour = new CicpColour(2, 2, 6, header.FullRange);
            warnings =
            [
                new DecodeWarning(
                    ColourUnspecified,
                    "Neither a colr box nor the coded image describes the colour: decoded with matrix BT.601, primaries and transfer unspecified."
                ),
            ];
        }

        PixelFormat format = YuvToRgb.OutputFormat(header.Layout, header.LumaDepth, alpha is not null);
        return new Resolution(header, alpha, colour, format, warnings);
    }

    private ImageInfo Info(Resolution resolution)
    {
        SizeI size = description.Primary.Size;
        RectI crop = description.Transforms.CleanAperture ?? new RectI(0, 0, size.Width, size.Height);
        return new ImageInfo
        {
            FormatId = formatId,
            Width = crop.Width,
            Height = crop.Height,
            PixelFormat = resolution.Format,
            BitsPerSample = resolution.Header.LumaDepth,
            FrameCount = 1,
            Orientation = description.Transforms.Orientation,
            Cicp = resolution.Colour,
            IccProfile = description.IccProfile,
            Exif = description.Exif,
            Xmp = description.Xmp,
            Warnings = [.. description.Warnings, .. resolution.Warnings],
        };
    }

    // A grid's header is its first tile's at the grid's size; each tile is checked against it when decoded.
    private YuvHeader Header(HeifImageNode node, CancellationToken cancellationToken)
    {
        if (_headers.TryGetValue(node.ItemId, out YuvHeader? known))
        {
            return known;
        }

        YuvHeader header;
        switch (node)
        {
            case HeifCodedNode coded:
                header = decoder.ReadHeader(
                    coded.Item,
                    Data(coded),
                    coded.Configuration,
                    coded.Properties,
                    budget,
                    cancellationToken
                );
                if (header.Width != coded.Size.Width || header.Height != coded.Size.Height)
                {
                    throw new MalformedFileException(
                        $"item {coded.ItemId}'s ispe is {coded.Size.Width}x{coded.Size.Height}, its coded image {header.Width}x{header.Height}."
                    );
                }

                break;
            case HeifGridNode grid:
                YuvHeader tile = Header(grid.Tiles[0], cancellationToken);
                CheckGridDimensions(grid, tile.Layout);
                header = tile with { Width = grid.Size.Width, Height = grid.Size.Height };
                break;
            case HeifIdentityNode identity:
                header = Header(identity.Source, cancellationToken);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(node), node, "Not a HEIF image node.");
        }

        _headers[node.ItemId] = header;
        return header;
    }

    // MIAF 7.3.11.4.2 as libavif's avifAreGridDimensionsValid reads it: tiles at least 64x64, and even tile and output
    // sizes along a subsampled axis, so no chroma sample straddles two tiles.
    private static void CheckGridDimensions(HeifGridNode grid, YuvLayout layout)
    {
        SizeI tile = grid.Tiles[0].Size;
        bool evenX = layout is YuvLayout.Y420 or YuvLayout.Y422;
        bool evenY = layout == YuvLayout.Y420;
        if (
            tile.Width < 64
            || tile.Height < 64
            || (evenX && (grid.Size.Width % 2 != 0 || tile.Width % 2 != 0))
            || (evenY && (grid.Size.Height % 2 != 0 || tile.Height % 2 != 0))
        )
        {
            throw new MalformedFileException(
                $"grid {grid.ItemId} of {tile.Width}x{tile.Height} {layout} tiles making {grid.Size.Width}x{grid.Size.Height}: tiles must be at least 64x64, and sizes even along a subsampled axis."
            );
        }
    }

    private byte[] Data(HeifCodedNode node)
    {
        if (!_data.TryGetValue(node.ItemId, out byte[]? data))
        {
            data = description.Meta.ReadItemData(node.Item);
            _data[node.ItemId] = data;
        }

        return data;
    }

    // The planes of rect, a rectangle of the node aligned to its chroma grid.
    private YuvPlanes Planes(HeifImageNode node, RectI rect, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case HeifCodedNode coded:
            {
                YuvHeader header = Header(coded, cancellationToken);
                YuvPlanes planes = decoder.Decode(
                    coded.Item,
                    Data(coded),
                    coded.Configuration,
                    coded.Properties,
                    budget,
                    cancellationToken
                );
                Check(coded.ItemId, coded.Size, planes, header);
                if (rect == new RectI(0, 0, coded.Size.Width, coded.Size.Height))
                {
                    return planes;
                }

                YuvPlanes part = Allocate(rect, planes, coded.ItemId);
                Copy(planes, rect.X, rect.Y, part, 0, 0, rect.Width, rect.Height);
                Release(planes);
                return part;
            }
            case HeifGridNode grid:
                return Assemble(grid, rect, cancellationToken);
            case HeifIdentityNode identity:
                return Planes(identity.Source, rect, cancellationToken);
            default:
                throw new ArgumentOutOfRangeException(nameof(node), node, "Not a HEIF image node.");
        }
    }

    // Only the tiles rect touches are decoded; each is copied where its dimg index puts it, clipped to the output.
    private YuvPlanes Assemble(HeifGridNode grid, RectI rect, CancellationToken cancellationToken)
    {
        YuvHeader header = Header(grid, cancellationToken);
        SizeI tile = grid.Tiles[0].Size;
        var output = new RectI(0, 0, grid.Size.Width, grid.Size.Height);
        YuvPlanes? canvas = null;
        try
        {
            for (int i = 0; i < grid.Tiles.Count; i++)
            {
                var placed = RectI.Intersect(
                    new RectI(
                        (i % grid.Grid.Columns) * tile.Width,
                        (i / grid.Grid.Columns) * tile.Height,
                        tile.Width,
                        tile.Height
                    ),
                    output
                );
                RectI touched = RectI.Intersect(placed, rect);
                if (touched.IsEmpty)
                {
                    continue;
                }

                CodecCheckpoints.Check(CodecCheckpoints.HeifGridTile, i, cancellationToken);
                HeifImageNode node = grid.Tiles[i];
                YuvPlanes planes = Planes(node, new RectI(0, 0, tile.Width, tile.Height), cancellationToken);
                try
                {
                    Check(node.ItemId, tile, planes, header with { Width = tile.Width, Height = tile.Height });
                    canvas ??= Allocate(rect, planes, grid.ItemId);
                    Copy(
                        planes,
                        touched.X - placed.X,
                        touched.Y - placed.Y,
                        canvas,
                        touched.X - rect.X,
                        touched.Y - rect.Y,
                        touched.Width,
                        touched.Height
                    );
                }
                finally
                {
                    Release(planes);
                }
            }

            return canvas ?? throw new ArgumentOutOfRangeException(nameof(rect), $"The region {rect} misses grid {grid.ItemId}.");
        }
        catch
        {
            if (canvas is not null)
            {
                Release(canvas);
            }

            throw;
        }
    }

    // libavif refuses a grid whose tiles differ from its first in size, depth, layout, range or colour description.
    private static void Check(uint itemId, SizeI size, YuvPlanes planes, YuvHeader expected)
    {
        if (
            planes.Width != size.Width
            || planes.Height != size.Height
            || planes.Layout != expected.Layout
            || planes.LumaDepth != expected.LumaDepth
            || planes.ChromaDepth != expected.ChromaDepth
            || planes.FullRange != expected.FullRange
            || planes.BitstreamColour != expected.BitstreamColour
        )
        {
            throw new MalformedFileException(
                $"item {itemId} decodes to {planes.Width}x{planes.Height} {planes.Layout} at depths {planes.LumaDepth} and {planes.ChromaDepth}, where {size.Width}x{size.Height} {expected.Layout} at {expected.LumaDepth} and {expected.ChromaDepth} with the same range and colour were expected."
            );
        }
    }

    private YuvPlanes Allocate(RectI rect, YuvPlanes like, uint itemId)
    {
        var shape = like with { Width = rect.Width, Height = rect.Height, Y = [], U = null, V = null };
        long luma = (long)rect.Width * rect.Height;
        long chroma = (long)shape.ChromaWidth * shape.ChromaHeight;
        ushort[] y = budget.Allocate<ushort>(luma, $"item {itemId}'s luma plane");
        ushort[]? u = like.Layout == YuvLayout.Mono ? null : budget.Allocate<ushort>(chroma, $"item {itemId}'s U plane");
        ushort[]? v = like.Layout == YuvLayout.Mono ? null : budget.Allocate<ushort>(chroma, $"item {itemId}'s V plane");
        return shape with { Y = y, U = u, V = v };
    }

    // Copies a luma rectangle and its chroma; both x positions are on the chroma grid.
    private static void Copy(YuvPlanes from, int fromX, int fromY, YuvPlanes to, int toX, int toY, int width, int height)
    {
        for (int row = 0; row < height; row++)
        {
            from.Y.AsSpan(((fromY + row) * from.Width) + fromX, width).CopyTo(to.Y.AsSpan(((toY + row) * to.Width) + toX));
        }

        if (from.Layout == YuvLayout.Mono)
        {
            return;
        }

        int shiftX = from.Layout == YuvLayout.Y444 ? 0 : 1;
        int shiftY = from.Layout == YuvLayout.Y420 ? 1 : 0;
        int chromaWidth = ((fromX + width + (1 << shiftX) - 1) >> shiftX) - (fromX >> shiftX);
        int chromaTop = fromY >> shiftY;
        int chromaRows = ((fromY + height + (1 << shiftY) - 1) >> shiftY) - chromaTop;
        for (int row = 0; row < chromaRows; row++)
        {
            int source = ((chromaTop + row) * from.ChromaWidth) + (fromX >> shiftX);
            int target = (((toY >> shiftY) + row) * to.ChromaWidth) + (toX >> shiftX);
            from.U.AsSpan(source, chromaWidth).CopyTo(to.U.AsSpan(target));
            from.V.AsSpan(source, chromaWidth).CopyTo(to.V.AsSpan(target));
        }
    }

    private void Release(YuvPlanes planes)
    {
        budget.Release(planes.Y);
        if (planes.U is not null)
        {
            budget.Release(planes.U);
        }

        if (planes.V is not null)
        {
            budget.Release(planes.V);
        }
    }

    // Bilinear chroma upsampling reads one chroma sample past a pixel: a region of a subsampled image takes two luma
    // samples more on each side, so the converter never meets the edge of a part as the edge of the image.
    private static RectI Widen(RectI rect, YuvLayout layout, SizeI size)
    {
        int mx = layout is YuvLayout.Y420 or YuvLayout.Y422 ? 2 : 0;
        int my = layout == YuvLayout.Y420 ? 2 : 0;
        int left = Math.Max(0, rect.X - mx);
        int top = Math.Max(0, rect.Y - my);
        int right = Math.Min(size.Width, rect.X + rect.Width + mx);
        int bottom = Math.Min(size.Height, rect.Y + rect.Height + my);
        return new RectI(left, top, right - left, bottom - top);
    }

    // Rounds outward to even positions along each axis either layout subsamples, never past the image's far edge.
    private static RectI Align(RectI rect, YuvLayout layout, YuvLayout? other, SizeI size)
    {
        bool evenX = layout is YuvLayout.Y420 or YuvLayout.Y422 || other is YuvLayout.Y420 or YuvLayout.Y422;
        bool evenY = layout == YuvLayout.Y420 || other == YuvLayout.Y420;
        int left = evenX ? rect.X & ~1 : rect.X;
        int top = evenY ? rect.Y & ~1 : rect.Y;
        int right = Math.Min(size.Width, evenX ? (rect.X + rect.Width + 1) & ~1 : rect.X + rect.Width);
        int bottom = Math.Min(size.Height, evenY ? (rect.Y + rect.Height + 1) & ~1 : rect.Y + rect.Height);
        return new RectI(left, top, right - left, bottom - top);
    }

    // The converter's header describes its own planes; the caller's sink gets the image's.
    private sealed class HeaderSink(IPixelSink inner, ImageHeader header) : IPixelSink
    {
        public void Begin(ImageHeader ignored) => inner.Begin(header);

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
            inner.WriteRows(plane, y, rowCount, rows, stride);
    }
}
