using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Tiff;

internal enum TiffModel
{
    Gray,
    Rgb,
    Palette,
    Cmyk,
    YCbCr,
    Lab,
}

// One page's tags as libtiff's TIFFReadDirectory reads them (count and type rules, defaults, its refusals and the
// palette fallback), then checked as the reference tool's read_page checks them (tools/conformance/tiff_reference.c):
// D15's refusals, D3's delivered format and D5's alpha. D14's caps on the page come last, then the strip or tile
// structure, so a refused feature is named before a structural fault.
internal sealed class TiffPage
{
    private const int MaxSamples = 16;

    private TiffPage() { }

    public required int Index { get; init; }

    public required TiffIfd Directory { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public required int BitsPerSample { get; init; }

    public required int SamplesPerPixel { get; init; }

    // 1 unsigned (SampleFormat 4 read as unsigned), 2 signed, 3 floating point.
    public required int SampleFormat { get; init; }

    public required int Photometric { get; init; }

    public required int Compression { get; init; }

    public required int Predictor { get; init; }

    // Group3Options of a compression 3 page, else 0; only bit 0, two-dimensional coding, changes the decoding.
    public required uint T4Options { get; init; }

    public required bool Planar { get; init; }

    // FillOrder 2: the bits of each byte are stored lowest first.
    public required bool ReverseBits { get; init; }

    public required bool Tiled { get; init; }

    // A tile's size, or for strips the image width and the rows of a strip, at most the image height.
    public required int SegmentWidth { get; init; }

    public required int SegmentHeight { get; init; }

    // Segments in a row and in a column of one plane, and in the whole page.
    public required int SegmentsAcross { get; init; }

    public required int SegmentsDown { get; init; }

    public required long SegmentCount { get; init; }

    public required TiffEntry OffsetsEntry { get; init; }

    public required TiffEntry? ByteCountsEntry { get; init; }

    public required TiffModel Model { get; init; }

    // The colour samples of a pixel, before its extra samples.
    public required int Colours { get; init; }

    // The sample index of the alpha that counts (D5), or -1.
    public required int AlphaSample { get; init; }

    public required bool Premultiplied { get; init; }

    public required int HorizontalSubsampling { get; init; }

    public required int VerticalSubsampling { get; init; }

    // Chunky YCbCr in JPEG, read as RGB through the JPEG decoder (D3).
    public required bool JpegRgb { get; init; }

    // Chunky subsampled YCbCr, stored as data units: a unit row holds the samples of VerticalSubsampling pixel rows.
    public required bool Units { get; init; }

    // The bits of a sample as the segment decoders deliver it: JPEG's 12-bit samples widened to 16, else BitsPerSample.
    public required int StoredBits { get; init; }

    // libtiff's YCbCr conversion tables, for a YCbCr page not read as RGB through the JPEG decoder.
    public required TiffYCbCr? YCbCr { get; init; }

    // A JPEG page's JPEGTables (347), when it has a usable one.
    public required TiffEntry? JpegTables { get; init; }

    public required int Orientation { get; init; }

    public required PixelFormat Format { get; init; }

    // A palette page's map: the red entries, then the green and the blue ones. Empty for a palette above 16 bits,
    // which is refused before its map is read.
    public required ushort[]? ColorMap { get; init; }

    public bool WhiteIsZero => Photometric == 0;

    // budget is given for a later page of a decode, whose ColorMap counts against MaxInputBytes each time it is read,
    // because every page can name the same map (D14).
    public static TiffPage Read(TiffReader reader, TiffIfd directory, int index, DecodeLimits limits, TiffBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(limits);
        var tags = new Tags(reader, directory, index, budget);

        // libtiff reads SamplesPerPixel first and Compression second, then the tags that size the directory.
        int spp = (int)(tags.One(TiffTags.SamplesPerPixel, ushort.MaxValue) ?? 1);
        if (spp == 0)
        {
            throw tags.Malformed("SamplesPerPixel is 0");
        }

        if (spp > MaxSamples)
        {
            throw new LimitExceededException(
                $"TIFF page {index}: SamplesPerPixel {spp} is over the limit of {MaxSamples} samples."
            );
        }

        int compression = (int)(tags.PerSample(TiffTags.Compression, spp, "Compression", malformedWhenDiffering: true) ?? 1);
        ulong? width = tags.One(TiffTags.ImageWidth, uint.MaxValue);
        ulong? height = tags.One(TiffTags.ImageLength, uint.MaxValue);
        if (width is null && height is null)
        {
            throw tags.Malformed("ImageWidth and ImageLength are missing");
        }

        ulong? planarTag = tags.One(TiffTags.PlanarConfiguration, ushort.MaxValue);
        if (planarTag is not (null or 1 or 2))
        {
            throw tags.Malformed($"PlanarConfiguration {planarTag} is neither 1 nor 2");
        }

        bool planar = planarTag == 2 && spp > 1;
        ulong? tileWidth = tags.One(TiffTags.TileWidth, uint.MaxValue);
        ulong? tileLength = tags.One(TiffTags.TileLength, uint.MaxValue);
        bool tiled = tileWidth is not null || tileLength is not null;
        ulong rowsPerStrip = tags.One(TiffTags.RowsPerStrip, uint.MaxValue) ?? uint.MaxValue;
        if (rowsPerStrip == 0)
        {
            throw tags.Malformed("RowsPerStrip is 0");
        }

        Span<int> extra = stackalloc int[MaxSamples];
        int extraCount = tags.ExtraSamples(spp, extra);
        int bps = (int)(tags.PerSample(TiffTags.BitsPerSample, spp, "BitsPerSample", malformedWhenDiffering: false) ?? 1);
        int sampleFormat = (int)(tags.PerSample(TiffTags.SampleFormat, spp, "SampleFormat", malformedWhenDiffering: false) ?? 1);
        int? photometricTag = (int?)tags.One(TiffTags.Photometric, ushort.MaxValue, recover: true);
        int orientation = (int)(tags.One(TiffTags.Orientation, ushort.MaxValue, recover: true) ?? 1);
        if (orientation is < 1 or > 8)
        {
            orientation = 1;
        }

        bool reverseBits = tags.One(TiffTags.FillOrder, ushort.MaxValue, recover: true) == 2;
        int inkSet = (int)(tags.One(TiffTags.InkSet, ushort.MaxValue, recover: true) ?? 1);
        (int hsub, int vsub) = tags.Subsampling();
        int predictor = compression is 5 or 8 or 32946
            ? (int)(tags.One(TiffTags.Predictor, ushort.MaxValue, recover: true) ?? 1)
            : 1;

        // Fax3VSetField keeps Group3Options only for compression 3.
        uint t4Options = compression == 3 ? (uint)(tags.One(TiffTags.T4Options, uint.MaxValue, recover: true) ?? 0) : 0;

        // TIFFReadDirectory: a palette page without a usable ColorMap reads as RGB or gray at 8 bits and more.
        ushort[]? colorMap = photometricTag == 3 ? tags.ColorMap(bps) : null;
        if (photometricTag == 3 && colorMap is null)
        {
            photometricTag =
                bps >= 8 && spp == 3 ? 2
                : bps >= 8 ? 1
                : throw tags.Malformed("the palette page has no usable ColorMap");
        }

        if (photometricTag is not { } photometric)
        {
            throw tags.Malformed("PhotometricInterpretation is missing");
        }

        // read_page's checks, in its order.
        if (compression is not (1 or 2 or 3 or 4 or 5 or 7 or 8 or 32773 or 32946))
        {
            throw tags.Unsupported($"Compression {compression} ({CompressionName(compression)}) is not supported");
        }

        if (sampleFormat == 4)
        {
            sampleFormat = 1;
        }

        if (sampleFormat is not (1 or 2 or 3))
        {
            throw tags.Unsupported($"SampleFormat {sampleFormat} is not supported");
        }

        if (bps == 64)
        {
            throw tags.Unsupported("BitsPerSample 64 is not supported");
        }

        if (bps is 0 or > 32)
        {
            throw tags.Unsupported($"BitsPerSample {bps} is not supported");
        }

        if (sampleFormat == 3 && bps is not (16 or 24 or 32))
        {
            throw tags.Unsupported($"BitsPerSample {bps} is not supported for floating-point samples");
        }

        bool fax = compression is 2 or 3 or 4;
        if (fax && (bps != 1 || spp != 1))
        {
            throw tags.Unsupported($"Compression {compression} needs one 1-bit sample");
        }

        if (compression == 7 && (bps is not (8 or 12) || sampleFormat != 1))
        {
            throw tags.Unsupported($"BitsPerSample {bps} is not supported for JPEG");
        }

        if (predictor == 2 && bps is not (8 or 16 or 32))
        {
            throw tags.Unsupported($"Predictor 2 is not supported with {bps}-bit samples");
        }

        if (predictor == 3 && sampleFormat != 3)
        {
            throw tags.Unsupported("Predictor 3 needs floating-point samples");
        }

        if (predictor is not (1 or 2 or 3))
        {
            throw tags.Unsupported($"Predictor {predictor} is not supported");
        }

        TiffModel model;
        int colours;
        bool jpegRgb = false;
        bool units = false;
        switch (photometric)
        {
            case 0 or 1:
                model = TiffModel.Gray;
                colours = 1;
                break;
            case 2:
                model = TiffModel.Rgb;
                colours = 3;
                break;
            case 3:
                model = TiffModel.Palette;
                colours = 1;
                if (sampleFormat != 1 || bps > 16)
                {
                    throw tags.Unsupported("a palette needs unsigned indices of 1 to 16 bits");
                }

                break;
            case 5:
                if (inkSet != 1)
                {
                    throw tags.Unsupported($"InkSet {inkSet} is not supported");
                }

                model = TiffModel.Cmyk;
                colours = 4;
                if (sampleFormat == 3 || bps > 16)
                {
                    throw tags.Unsupported("CMYK is supported with integer samples of 1 to 16 bits");
                }

                break;
            case 6:
                model = TiffModel.YCbCr;
                colours = 3;
                if (bps != 8 && !(compression == 7 && bps == 12 && !planar))
                {
                    throw tags.Unsupported("YCbCr is supported with 8-bit samples");
                }

                if (sampleFormat != 1)
                {
                    throw tags.Unsupported("YCbCr is supported with unsigned samples");
                }

                if (hsub is not (1 or 2 or 4) || vsub is not (1 or 2 or 4))
                {
                    throw tags.Unsupported($"YCbCrSubsampling {hsub}x{vsub} is not supported");
                }

                if (compression == 7 && !planar)
                {
                    jpegRgb = true;
                }
                else if (planar && (hsub != 1 || vsub != 1))
                {
                    throw tags.Unsupported("subsampled planar YCbCr is not supported");
                }
                else if (hsub != 1 || vsub != 1)
                {
                    if (spp != 3)
                    {
                        throw tags.Unsupported("subsampled YCbCr needs three samples");
                    }

                    units = true;
                    if (predictor != 1)
                    {
                        throw tags.Unsupported($"Predictor {predictor} is not supported with subsampled YCbCr");
                    }
                }

                break;
            case 8 or 9:
                model = TiffModel.Lab;
                colours = 3;
                if (sampleFormat == 3 || bps is not (8 or 16))
                {
                    throw tags.Unsupported("Lab is supported with integer samples of 8 or 16 bits");
                }

                break;
            default:
                throw tags.Unsupported(
                    $"PhotometricInterpretation {photometric} ({PhotometricName(photometric)}) is not supported"
                );
        }

        if (spp < colours)
        {
            throw tags.Malformed($"SamplesPerPixel {spp} is too few for PhotometricInterpretation {photometric}");
        }

        int alpha = -1;
        bool premultiplied = false;
        if (model is TiffModel.Gray or TiffModel.Rgb)
        {
            for (int j = 0; j < spp - colours; j++)
            {
                int type = j < extraCount ? extra[j] : 0;
                if (type is 1 or 2)
                {
                    alpha = colours + j;
                    premultiplied = type == 1;
                    break;
                }
            }
        }

        PixelFormat format = DeliveredFormat(model, sampleFormat, bps, compression, jpegRgb, alpha >= 0, premultiplied);

        if (width is null or 0 || height is null or 0)
        {
            throw tags.Malformed($"the image is {width ?? 0}x{height ?? 0} pixels");
        }

        if (width > int.MaxValue || height > int.MaxValue)
        {
            throw new LimitExceededException(
                $"TIFF page {index} is {width}x{height} pixels; the limit is {limits.MaxWidth}x{limits.MaxHeight}."
            );
        }

        limits.CheckImage((int)width, (int)height);
        int w = (int)width;
        int h = (int)height;

        int segmentWidth;
        int segmentHeight;
        if (tiled)
        {
            if (tileWidth is null or 0 || tileLength is null or 0)
            {
                throw tags.Malformed($"the tiles are {tileWidth ?? 0}x{tileLength ?? 0} pixels");
            }

            if (tileWidth > (ulong)TileSideLimit(limits.MaxWidth) || tileLength > (ulong)TileSideLimit(limits.MaxHeight))
            {
                throw new LimitExceededException(
                    $"TIFF page {index}'s tiles are {tileWidth}x{tileLength} pixels; a tile side is limited to {TileSideLimit(limits.MaxWidth)}x{TileSideLimit(limits.MaxHeight)}."
                );
            }

            segmentWidth = (int)tileWidth;
            segmentHeight = (int)tileLength;
        }
        else
        {
            segmentWidth = w;
            segmentHeight = (int)Math.Min(rowsPerStrip, (ulong)h);
        }

        int across = (int)(((long)w + segmentWidth - 1) / segmentWidth);
        int down = (int)(((long)h + segmentHeight - 1) / segmentHeight);
        long count = (long)across * down * (planar ? spp : 1);

        // libtiff reads the offsets and the byte counts of strips and tiles through shared fields, so the last of
        // either tag in directory order counts for either layout.
        TiffEntry offsets =
            tags.LastOf(TiffTags.StripOffsets, TiffTags.TileOffsets)
            ?? throw tags.Malformed(tiled ? "TileOffsets is missing" : "StripOffsets is missing");
        TiffEntry? byteCounts = tags.LastOf(TiffTags.StripByteCounts, TiffTags.TileByteCounts);
        if (byteCounts is null && (planar ? count != spp : count > 1))
        {
            throw tags.Malformed(tiled ? "TileByteCounts is missing" : "StripByteCounts is missing");
        }

        // A data unit never spans two strips or tiles: every strip but the last, and every tile, holds whole units.
        if (units && (tiled ? segmentWidth % hsub != 0 || segmentHeight % vsub != 0 : down > 1 && segmentHeight % vsub != 0))
        {
            throw tags.Malformed(
                tiled
                    ? $"the tiles of {segmentWidth}x{segmentHeight} pixels are not whole {hsub}x{vsub} data units"
                    : $"RowsPerStrip {segmentHeight} is not a multiple of the vertical subsampling {vsub}"
            );
        }

        TiffYCbCr? ycbcr = null;
        if (model == TiffModel.YCbCr && !jpegRgb)
        {
            float[] luma = tags.Floats(TiffTags.YCbCrCoefficients, 3) ?? [0.299f, 0.587f, 0.114f];
            float[] reference = tags.Floats(TiffTags.ReferenceBlackWhite, 6) ?? [0f, 255f, 128f, 255f, 128f, 255f];
            if (TiffYCbCr.Validate(luma, reference) is { } fault)
            {
                throw tags.Malformed(fault);
            }

            ycbcr = new TiffYCbCr(luma, reference);
        }

        return new TiffPage
        {
            Index = index,
            Directory = directory,
            Width = w,
            Height = h,
            BitsPerSample = bps,
            SamplesPerPixel = spp,
            SampleFormat = sampleFormat,
            Photometric = photometric,
            Compression = compression,
            Predictor = predictor,
            T4Options = t4Options,
            Planar = planar,
            ReverseBits = reverseBits,
            Tiled = tiled,
            SegmentWidth = segmentWidth,
            SegmentHeight = segmentHeight,
            SegmentsAcross = across,
            SegmentsDown = down,
            SegmentCount = count,
            OffsetsEntry = offsets,
            ByteCountsEntry = byteCounts,
            Model = model,
            Colours = colours,
            AlphaSample = alpha,
            Premultiplied = premultiplied,
            HorizontalSubsampling = hsub,
            VerticalSubsampling = vsub,
            JpegRgb = jpegRgb,
            Units = units,
            StoredBits = compression == 7 ? (bps == 12 ? 16 : 8) : bps,
            YCbCr = ycbcr,
            JpegTables = compression == 7 ? tags.JpegTables() : null,
            Orientation = orientation,
            Format = format,
            ColorMap = model == TiffModel.Palette ? colorMap : null,
        };
    }

    // D3: what each stored form is delivered as.
    private static PixelFormat DeliveredFormat(
        TiffModel model,
        int sampleFormat,
        int bps,
        int compression,
        bool jpegRgb,
        bool alpha,
        bool premultiplied
    )
    {
        int outBits =
            sampleFormat == 3 ? 32
            : compression == 7 && bps == 12 ? 16
            : bps > 16 ? 32
            : model is TiffModel.Palette or TiffModel.YCbCr || bps <= 8 ? 8
            : 16;
        if (model == TiffModel.YCbCr && !jpegRgb)
        {
            outBits = 8;
        }

        switch (model)
        {
            case TiffModel.Cmyk:
                return outBits == 8 ? PixelFormat.Cmyk8 : PixelFormat.Cmyk16;
            case TiffModel.Lab:
                return new PixelFormat(ColorModel.Lab, outBits == 8 ? SampleType.UInt8 : SampleType.UInt16);
            case TiffModel.Palette or TiffModel.YCbCr:
                return outBits == 16 ? PixelFormat.Rgb16 : PixelFormat.Rgb8;
        }

        SampleType sample = outBits switch
        {
            8 => SampleType.UInt8,
            16 => SampleType.UInt16,
            _ => sampleFormat == 3 && bps == 16 ? SampleType.Float16 : SampleType.Float32,
        };
        AlphaMode alphaMode =
            !alpha ? AlphaMode.None
            : premultiplied ? AlphaMode.Premultiplied
            : AlphaMode.Straight;
        return model == TiffModel.Rgb
            ? new PixelFormat(ColorModel.Rgb, sample, alphaMode, ChannelOrder.Rgb)
            : new PixelFormat(ColorModel.Gray, sample, alphaMode);
    }

    // D14: the image limit rounded up to a whole 16, the tile unit TIFF recommends, and never past an int.
    private static long TileSideLimit(int imageLimit) => Math.Min(((long)imageLimit + 15) & ~15L, int.MaxValue);

    private static string CompressionName(int compression) =>
        compression switch
        {
            6 => "old-style JPEG",
            32771 => "CCITT RLE with word alignment",
            32809 => "ThunderScan",
            32766 => "NeXT",
            32908 or 32909 => "PixarLog",
            34676 or 34677 => "SGILog",
            9 or 10 or 34661 => "JBIG",
            33003 or 33005 or 34712 or 34713 => "JPEG 2000",
            34925 => "LZMA",
            50000 => "Zstandard",
            50001 => "WebP",
            34887 => "LERC",
            50002 or 52546 => "JPEG XL",
            _ => "unknown",
        };

    private static string PhotometricName(int photometric) =>
        photometric switch
        {
            4 => "transparency mask",
            10 => "ITULab",
            32803 => "CFA",
            32844 => "LogL",
            32845 => "LogLuv",
            34892 => "LinearRaw",
            _ => "unknown",
        };

    // A directory's tags read as libtiff's TIFFReadDirEntry* functions read them.
    private readonly struct Tags(TiffReader reader, TiffIfd directory, int index, TiffBudget? budget)
    {
        public MalformedFileException Malformed(string what) => new($"TIFF page {index}: {what}.");

        public UnsupportedFormatException Unsupported(string what) => new($"TIFF page {index}: {what}.");

        // One value of an integer type, in 0..max, or null when the tag is absent. A value of another type or count,
        // or out of range, fails the page, as a tag TIFFReadDirectory needs does; with recover it reads as absent,
        // as libtiff ignores such a tag after an error.
        public ulong? One(ushort tag, ulong max, bool recover = false)
        {
            if (directory.Find(tag) is not { } entry)
            {
                return null;
            }

            try
            {
                if (entry.Count == 1 && IsInteger(entry.Type))
                {
                    Span<long> value = stackalloc long[1];
                    reader.ReadInt64s(entry, value);
                    if (value[0] >= 0 && (ulong)value[0] <= max)
                    {
                        return (ulong)value[0];
                    }
                }
            }
            catch (MalformedFileException) when (recover)
            {
                return null;
            }

            return recover
                ? null
                : throw Malformed($"tag {tag} has type {entry.Type} and count {entry.Count}, not one integer in 0 to {max}");
        }

        // A tag written once or once per sample (TIFFReadDirEntryPersampleShort): one value, or at least one value per
        // sample, the first of each sample equal.
        public ulong? PerSample(ushort tag, int samples, string name, bool malformedWhenDiffering)
        {
            if (directory.Find(tag) is not { } entry)
            {
                return null;
            }

            if (entry.Count == 1)
            {
                return One(tag, ushort.MaxValue);
            }

            if (entry.Count < (ulong)samples || !IsInteger(entry.Type))
            {
                throw Malformed($"{name} has type {entry.Type} and count {entry.Count} for {samples} samples");
            }

            Span<long> values = stackalloc long[MaxSamples];
            reader.ReadInt64s(entry, values[..samples]);
            foreach (long value in values[..samples])
            {
                if (value is < 0 or > ushort.MaxValue)
                {
                    throw Malformed($"{name} holds {value}, outside 0 to {ushort.MaxValue}");
                }
            }

            for (int i = 1; i < samples; i++)
            {
                if (values[i] != values[0])
                {
                    string all = string.Join(", ", values[..samples].ToArray());
                    string what = $"{name} differs between samples ({all}); one value for every sample is supported";
                    throw malformedWhenDiffering ? Malformed(what) : Unsupported(what);
                }
            }

            return (ulong)values[0];
        }

        // ExtraSamples as setExtraSamples accepts it: at most one value per sample, each 0 to 2, Corel's 999 read as 2.
        public int ExtraSamples(int samples, Span<int> types)
        {
            if (directory.Find(TiffTags.ExtraSamples) is not { } entry)
            {
                return 0;
            }

            if (entry.Count > (ulong)samples || !IsInteger(entry.Type))
            {
                throw Malformed($"ExtraSamples has type {entry.Type} and count {entry.Count} for {samples} samples");
            }

            int count = (int)entry.Count;
            Span<long> values = stackalloc long[MaxSamples];
            reader.ReadInt64s(entry, values[..count]);
            for (int i = 0; i < count; i++)
            {
                types[i] = values[i] switch
                {
                    >= 0 and <= 2 => (int)values[i],
                    999 => 2,
                    _ => throw Malformed($"ExtraSamples holds {values[i]}, which is not 0, 1 or 2"),
                };
            }

            return count;
        }

        // Two values, or libtiff's default of 2x2 when the tag is absent or not two integers.
        public (int Horizontal, int Vertical) Subsampling()
        {
            if (directory.Find(TiffTags.YCbCrSubsampling) is not { Count: 2 } entry || !IsInteger(entry.Type))
            {
                return (2, 2);
            }

            Span<long> values = stackalloc long[2];
            try
            {
                reader.ReadInt64s(entry, values);
            }
            catch (MalformedFileException)
            {
                return (2, 2);
            }

            return values[0] is < 0 or > ushort.MaxValue || values[1] is < 0 or > ushort.MaxValue
                ? (2, 2)
                : ((int)values[0], (int)values[1]);
        }

        // A ColorMap libtiff keeps: BitsPerSample present and at most 24, three entries per index, readable integers
        // that fit 16 bits (TIFFReadDirEntryShortArray); null when it would ignore the tag. A map for more than 16 bits
        // is checked only as far as its extent, because such a palette is refused.
        public ushort[]? ColorMap(int bps)
        {
            if (
                directory.Find(TiffTags.BitsPerSample) is null
                || bps > 24
                || directory.Find(TiffTags.ColorMap) is not { } entry
                || !IsInteger(entry.Type)
                || entry.Count != 3UL << bps
            )
            {
                return null;
            }

            try
            {
                if (bps > 16)
                {
                    reader.ReadInt64s(entry, []);
                    return [];
                }

                budget?.Read((long)entry.StoredSize, $"TIFF page {index}, ColorMap");
                long[] values = reader.ReadInt64s(entry);
                var map = new ushort[values.Length];
                for (int i = 0; i < values.Length; i++)
                {
                    if (values[i] is < 0 or > ushort.MaxValue)
                    {
                        return null;
                    }

                    map[i] = (ushort)values[i];
                }

                return map;
            }
            catch (MalformedFileException)
            {
                return null;
            }
        }

        // A tag of exactly count numbers, read as TIFFFetchNormalTag reads a TIFF_SETGET_C0_FLOAT tag: any numeric type,
        // converted as TIFFReadDirEntryFloatArray converts it (a rational with denominator 0 is 0, an SRATIONAL's
        // denominator unsigned); null, as libtiff ignores the tag, for another count or type or an unreadable value.
        public float[]? Floats(ushort tag, int count)
        {
            if (directory.Find(tag) is not { } entry || entry.Count != (ulong)count)
            {
                return null;
            }

            var values = new float[count];
            try
            {
                if (entry.Type is 5 or 10)
                {
                    Span<(long Numerator, long Denominator)> pairs = stackalloc (long, long)[count];
                    reader.ReadRationals(entry, pairs);
                    for (int i = 0; i < count; i++)
                    {
                        uint denominator = (uint)pairs[i].Denominator;
                        float numerator = entry.Type == 5 ? (uint)pairs[i].Numerator : (int)pairs[i].Numerator;
                        values[i] = denominator == 0 ? 0f : numerator / (float)denominator;
                    }
                }
                else if (IsInteger(entry.Type) || entry.Type is 11 or 12)
                {
                    Span<double> numbers = stackalloc double[count];
                    reader.ReadDoubles(entry, numbers);
                    for (int i = 0; i < count; i++)
                    {
                        values[i] = (float)numbers[i];
                    }
                }
                else
                {
                    return null;
                }
            }
            catch (MalformedFileException)
            {
                return null;
            }

            return values;
        }

        // JPEGTables as the JPEG codec keeps it: bytes, never empty. A tag of a wider type is set aside, where libtiff
        // would narrow values that fit a byte.
        public TiffEntry? JpegTables() =>
            directory.Find(TiffTags.JpegTables) is { Count: > 0, Type: 1 or 2 or 6 or 7 } entry ? entry : null;

        public TiffEntry? LastOf(ushort first, ushort second)
        {
            TiffEntry? found = null;
            foreach (TiffEntry entry in directory.Entries)
            {
                if (entry.Tag == first || entry.Tag == second)
                {
                    found = entry;
                }
            }

            return found;
        }

        // The integer types libtiff's directory entry readers convert.
        private static bool IsInteger(ushort type) => type is 1 or 3 or 4 or 6 or 8 or 9 or 16 or 17;
    }
}
