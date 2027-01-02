// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dec/vp8_dec.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.IO;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.WebP;

// One segment's dequantisation factors (VP8QuantMatrix): DC and AC steps of the luma (Y1), luma DC (Y2) and chroma
// blocks, and the chroma quantiser index.
internal readonly record struct Vp8QuantMatrix(int Y1Dc, int Y1Ac, int Y2Dc, int Y2Ac, int UvDc, int UvAc, int UvQuant);

// A key frame's headers as VP8GetHeaders reads them (RFC 6386 section 9): the frame tag and picture header, then
// partition 0's segment, filter, partition, quantiser and probability headers. Partitions are (offset, length) pairs
// into the data the header was read from; ModeReader is partition 0's reader where the macroblock modes start.
internal sealed class Vp8FrameHeader
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int XScale { get; init; }
    public required int YScale { get; init; }
    public required int Profile { get; init; }
    public required int FirstPartitionSize { get; init; }
    public required int ColorSpace { get; init; }
    public required int ClampType { get; init; }

    public required bool UseSegment { get; init; }
    public required bool UpdateMap { get; init; }
    public required bool AbsoluteDelta { get; init; }
    public required int[] SegmentQuantizers { get; init; }
    public required int[] SegmentFilterStrengths { get; init; }
    public required byte[] SegmentProbabilities { get; init; }

    public required bool SimpleFilter { get; init; }
    public required int FilterLevel { get; init; }
    public required int Sharpness { get; init; }
    public required bool UseLfDelta { get; init; }
    public required int[] RefLfDeltas { get; init; }
    public required int[] ModeLfDeltas { get; init; }

    // 0 off, 1 simple, 2 complex (dec->filter_type).
    public required int FilterType { get; init; }

    public required (int Offset, int Length)[] Partitions { get; init; }
    public required Vp8QuantMatrix[] Quantizers { get; init; }

    // bands[type][band][context][probability], flattened as Vp8Tables.CoefficientProbabilities is.
    public required byte[] CoefficientProbabilities { get; init; }
    public required bool UseSkipProbability { get; init; }
    public required int SkipProbability { get; init; }

    public required BoolDecoderState ModeReader { get; init; }

    // The bytes of partition 0 libwebp's VP8BitReader has loaded once the headers are read.
    public required int FirstPartitionLoaded { get; init; }

    public int MacroblockWidth => (Width + 15) >> 4;
    public int MacroblockHeight => (Height + 15) >> 4;
}

// One parsed macroblock (VP8MBData without its coefficients, which Vp8Decoder.Coefficients holds). Modes are the
// 16x16 mode in Modes[0] (all sixteen set to it) or the sixteen 4x4 modes in raster order. SkipFlag is the parsed skip
// bit (false without the skip probability); Skip is VP8DecodeMB's final verdict, true also when every coefficient
// parsed is zero, and is what turns inner-edge filtering off. NonZeroY and NonZeroUv are ParseResiduals' 2-bit codes.
internal struct Vp8Macroblock
{
    public byte Segment;
    public bool IsI4x4;
    public byte UvMode;
    public bool SkipFlag;
    public bool Skip;
    public uint NonZeroY;
    public uint NonZeroUv;
}

// libwebp's VP8 parsing: frame headers, intra modes from partition 0 and coefficient tokens from the token partitions,
// dequantised as GetCoeffs stores them. The boolean decoder is RFC 6386's, which shifts as libwebp's VP8BitReader
// does; libwebp's end of data differs, so each reader also tracks it from BitsConsumed: VP8LoadFinalBytes sets eof
// when a read starts with every byte consumed but the 8 its value window holds (bits consumed > 8 x length - 8), or
// at once for an empty partition. Each token partition's reader is saved and resumed per macroblock row.
internal sealed class Vp8Decoder
{
    internal const int CoefficientsPerMacroblock = 384;

    // Intra modes (common_dec.h).
    internal const byte DcPred = 0;
    internal const byte TmPred = 1;
    internal const byte VPred = 2;
    internal const byte HPred = 3;
    internal const byte BPred = 10;
    private const byte BRdPred = 4;
    private const byte BVrPred = 5;
    private const byte BLdPred = 6;
    private const byte BVlPred = 7;
    private const byte BHdPred = 8;
    private const byte BHuPred = 9;

    // A macroblock row and the eight rows the filter held back from the one before.
    private const int MostRowsAtOnce = 24;

    private const int FrameHeaderSize = 10;

    // MAX_MB_SIZE (idec_dec.c): a cut one-partition frame whose macroblock ends its data with more than this many
    // bytes unread is refused, not suspended.
    private const int MaxMacroblockBytes = 4096;

    // The most a macroblock row can consume of its token partition per macroblock: VP8DecodeMB reads at most 19 bools
    // per coefficient (GetCoeffs' end-of-block and zero bits, the non-zero bit, GetLargeValue's 15 for a category-6
    // value, the sign) for 400 coefficients, each bool at most 7 bits: 6,650 bytes. A window also keeps the bit
    // reader's look-ahead.
    private const long MaxTokenBytesPerMacroblock = 8192;
    private const int TokenWindowSlack = 32;
    private const int NumSegments = 4;

    // sizeof(VP8MBData), sizeof(VP8TopSamples), YUV_SIZE and kFilterExtraRows, for the working-set charge.
    private const int MacroblockDataBytes = 800;
    private const int TopSamplesBytes = 32;
    private const int YuvBlockBytes = 32 * 17 + 32 * 9;
    private const int AlignBytes = 31;
    private static readonly int[] FilterExtraRows = [0, 2, 8];

    private readonly ReadOnlyMemory<byte> _data;
    private readonly ReadOnlyMemory<byte>[] _partitions;
    private readonly bool _cutOff;
    private readonly DecodeLimits _limits;
    private readonly long _chargedAtConstruction;
    private BoolDecoderState _modeState;
    private bool _modeEnd;
    private readonly BoolDecoderState[] _tokenStates;
    private readonly bool[] _tokenEnds;
    private readonly long[] _tokenLastReadStarts;

    // idec's MemDataSize when a macroblock of a one-partition frame fails: the bytes past its token reader's load
    // position after the last macroblock parsed; before the first, past partition 0's unread bytes from the payload
    // start, as CopyParts0Data leaves mem->start.
    private long _unread;

    // dec->intra_t, dec->intra_l and the nz/nz_dc bits of dec->mb_info (top per column, left for the row).
    private readonly byte[] _intraTop;
    private readonly byte[] _intraLeft = new byte[4];
    private readonly byte[] _nzTop;
    private readonly byte[] _nzDcTop;
    private byte _nzLeft;
    private byte _nzDcLeft;

    // reads every macroblock row of the frame in order; cutOff is the frame record's (Contracts' cut-off rule). The
    // constructor charges libwebp's single-threaded working set (AllocateMemory without the alpha plane, which ALPH
    // charges) into charged before it allocates.
    internal Vp8Decoder(ReadOnlyMemory<byte> data, bool cutOff, DecodeLimits limits, ref long charged)
        : this(data, data.Length, null, cutOff, limits, ref charged) { }

    // data holds the frame header and partition 0 at least; length is the payload's, past data's end when read is
    // given, which reads count bytes at a payload offset for each token partition.
    private Vp8Decoder(
        ReadOnlyMemory<byte> data,
        int length,
        Func<int, int, byte[]>? read,
        bool cutOff,
        DecodeLimits limits,
        ref long charged
    )
    {
        ArgumentNullException.ThrowIfNull(limits);
        WebPCodec.BitstreamDecodersCreated++;
        Header = ReadHeader(data.Span, length);
        _data = data;
        _cutOff = cutOff;
        _partitions = new ReadOnlyMemory<byte>[Header.Partitions.Length];
        for (int p = 0; p < _partitions.Length; p++)
        {
            (int offset, int partitionLength) = Header.Partitions[p];
            if (read is null)
            {
                _partitions[p] = data.Slice(offset, partitionLength);
                continue;
            }
            long rows = Math.Max(0, (Header.MacroblockHeight - p + _partitions.Length - 1) / _partitions.Length);
            long window = rows * Header.MacroblockWidth * MaxTokenBytesPerMacroblock + TokenWindowSlack;
            _partitions[p] = read(offset, (int)Math.Min(partitionLength, window));
        }
        int mbWidth = Header.MacroblockWidth;
        Charge(WorkingBytes(mbWidth, Header.FilterType), limits, ref charged);
        _limits = limits;
        _chargedAtConstruction = charged;

        _modeState = Header.ModeReader;
        _tokenStates = new BoolDecoderState[Header.Partitions.Length];
        _tokenEnds = new bool[Header.Partitions.Length];
        _tokenLastReadStarts = new long[Header.Partitions.Length];
        _tokenLastReadStarts.AsSpan().Fill(-1);
        _unread = length - (Header.FirstPartitionSize - Header.FirstPartitionLoaded);
        for (int p = 0; p < Header.Partitions.Length; p++)
        {
            var reader = new Vp8BitReader(Partition(p));
            (_tokenStates[p], _tokenEnds[p]) = reader.Save();
        }
        _intraTop = new byte[4 * mbWidth];
        _nzTop = new byte[mbWidth];
        _nzDcTop = new byte[mbWidth];
        Macroblocks = new Vp8Macroblock[mbWidth];
        Modes = new byte[16 * mbWidth];
        Coefficients = new short[CoefficientsPerMacroblock * mbWidth];
    }

    internal Vp8FrameHeader Header { get; }

    // The row ParseNextRow parsed last, per column: Modes holds 16 per macroblock, Coefficients 384 (16 luma blocks,
    // then 4 U and 4 V, 16 values each in raster order, dequantised, the Y2 transform applied).
    internal Vp8Macroblock[] Macroblocks { get; }
    internal byte[] Modes { get; }
    internal short[] Coefficients { get; }

    // Macroblock rows parsed so far.
    internal int RowsParsed { get; private set; }

    // Luma rows valid after DecodeRows: the height for a complete frame, the rows libwebp's incremental decoder emits
    // (its YUV last_y: the finished macroblock rows less the filter delay) for a cut one.
    internal int RowsAvailable { get; private set; }

    // ParseFrame's row loop: each macroblock row is parsed, reconstructed, filtered and emitted into full-size YUV 4:2:0
    // planes (U and V (width + 1) / 2 by (height + 1) / 2) in libwebp's row order. A cut frame stops at the row its
    // token partition ends in, with the rows emitted before it; rows past RowsAvailable are left as they were.
    internal void DecodeRows(Span<byte> y, int yStride, Span<byte> u, Span<byte> v, int uvStride, CancellationToken ct)
    {
        var frame = new Vp8Frame(Header);
        for (int mbY = 0; mbY < Header.MacroblockHeight; mbY++)
        {
            WebPCheckpoints.Check(WebPCheckpoint.Vp8Row, mbY, ct);
            if (!ParseNextRow())
                break;
            frame.ProcessRow(mbY, this, y, yStride, u, v, uvStride);
            RowsAvailable = frame.RowsEmitted;
        }
    }

    // The full-size YUV planes DecodeRgba sizes: (width x height) luma, two (width + 1) / 2 x (height + 1) / 2 chroma.
    internal long YuvPlaneBytes => (long)Header.Width * Header.Height + 2L * ((Header.Width + 1) / 2) * ((Header.Height + 1) / 2);

    // DecodeRows with each macroblock row's finished rows converted at once, so only they and the row before them are
    // held: every row of a complete frame, one less than the luma rows emitted for a cut one (the upsampler's own delay).
    // Afterwards RowsAvailable is that RGBA row count, libwebp's WebPIDecGetRGB last_y. The full planes are still checked
    // against the limit with the total charged when the decoder was built; the caller adds YuvPlaneBytes to its total.
    internal void DecodeRgba(Span<byte> rgba, int stride, CancellationToken ct)
    {
        long planes = YuvPlaneBytes;
        if (
            _chargedAtConstruction + planes > _limits.MaxDecompressedBytes
            || Header.Width * (long)Header.Height > Array.MaxLength
        )
            throw new LimitExceededException(
                $"The VP8 YUV planes need {planes} bytes beyond the {_chargedAtConstruction} already charged; the limit is {_limits.MaxDecompressedBytes}."
            );
        int width = Header.Width;
        int height = Header.Height;
        int uvWidth = (width + 1) / 2;
        int uvSize = (1 + MostRowsAtOnce / 2) * uvWidth;
        Span<byte> y = AllocationHook.Allocate<byte>((2 + MostRowsAtOnce) * (long)width);
        Span<byte> u = AllocationHook.Allocate<byte>(uvSize);
        Span<byte> v = AllocationHook.Allocate<byte>(uvSize);
        var frame = new Vp8Frame(Header);
        int to = 0;
        for (int mbY = 0; mbY < Header.MacroblockHeight; mbY++)
        {
            WebPCheckpoints.Check(WebPCheckpoint.Vp8Row, mbY, ct);
            if (!ParseNextRow())
                break;
            int from = to;
            frame.ProcessRow(mbY, this, y, width, u, v, uvWidth, from - 2);
            to = frame.RowsEmitted;
            if (to == from)
                continue;
            Vp8Upsampler.ToRgba(y[width..], u, v, width, height, from, to, rgba, stride);
            int last = to - from + 1;
            y.Slice(last * width, width).CopyTo(y[width..]);
            u.Slice(last / 2 * uvWidth, uvWidth).CopyTo(u);
            v.Slice(last / 2 * uvWidth, uvWidth).CopyTo(v);
        }

        RowsAvailable =
            to >= height ? height
            : to > 0 ? to - 1
            : 0;
    }

    // libwebp's AllocateMemory sizes with one cache row (no threads) and no alpha plane.
    internal static long WorkingBytes(int mbWidth, int filterType)
    {
        long cacheHeight = (16 + FilterExtraRows[filterType]) * 3 / 2;
        return 4L * mbWidth
            + (long)TopSamplesBytes * mbWidth
            + 2L * (mbWidth + 1)
            + (filterType > 0 ? 4L * mbWidth : 0)
            + YuvBlockBytes
            + (long)MacroblockDataBytes * mbWidth
            + TopSamplesBytes * mbWidth * cacheHeight
            + AlignBytes;
    }

    private static void Charge(long bytes, DecodeLimits limits, ref long charged)
    {
        if (charged + bytes > limits.MaxDecompressedBytes)
            throw new LimitExceededException(
                $"The VP8 row caches and contexts need {bytes} bytes beyond the {charged} already charged; the limit is {limits.MaxDecompressedBytes}."
            );
        charged += bytes;
    }

    // A complete still's decoder. libwebp's DecodeInto hands the VP8 decoder every byte from the payload to the end of
    // the input, so its last token partition (and any partition a size past the chunk moves) runs on into the bytes
    // after the chunk. length is that count and read(offset, count) reads part of it: only the frame header,
    // partition 0 and each token partition's first bytes its macroblocks can consume are read, so the chunks after
    // the image cost nothing.
    internal static Vp8Decoder FromPayload(long length, Func<int, int, byte[]> read, DecodeLimits limits, ref long charged)
    {
        ArgumentNullException.ThrowIfNull(read);
        // A partition starts at most 10 + 2^19 + 7 * (2^24 - 1) bytes in, so a length clipped to int.MaxValue moves no
        // partition and leaves the last one longer than any macroblock row reads.
        int clipped = (int)Math.Min(length, int.MaxValue);
        int head = Math.Min(clipped, FrameHeaderSize);
        byte[] header = read(0, head);
        int firstPartitionSize = head < 3 ? 0 : (int)((uint)(header[0] | (header[1] << 8) | (header[2] << 16)) >> 5);
        int prefix = (int)Math.Min(clipped, (long)FrameHeaderSize + firstPartitionSize + 3 * 7);
        byte[] data = prefix == head ? header : read(0, prefix);
        return new Vp8Decoder(data, clipped, read, cutOff: false, limits, ref charged);
    }

    private ReadOnlySpan<byte> Partition(int index) => _partitions[index].Span;

    internal static Vp8FrameHeader ReadHeader(ReadOnlySpan<byte> data) => ReadHeader(data, data.Length);

    // VP8GetHeaders over a key frame's data (its frame header first) of length bytes, of which data holds partition 0
    // and the token partitions' sizes at least. The frame tag is checked by the walker's ReadVp8Header, with length as
    // the chunk's. Partition 0 ending inside its headers is malformed: in the segment or filter header libwebp refuses
    // it at once, past them its first macroblock row fails.
    private static Vp8FrameHeader ReadHeader(ReadOnlySpan<byte> data, int length)
    {
        (int width, int height) = WebPChunkWalker.ReadVp8Header(data[..Math.Min(data.Length, FrameHeaderSize)], length, 0);
        uint bits = (uint)(data[0] | (data[1] << 8) | (data[2] << 16));
        int firstPartitionSize = (int)(bits >> 5);
        if (firstPartitionSize > length - FrameHeaderSize)
            throw new MalformedFileException(
                $"The VP8 first partition holds {firstPartitionSize} bytes; {length - FrameHeaderSize} follow the frame header."
            );

        var br = new Vp8BitReader(data.Slice(FrameHeaderSize, firstPartitionSize));
        int colorSpace = br.GetValue(1);
        int clampType = br.GetValue(1);

        // ParseSegmentHeader (section 9.3).
        int[] quantizers = new int[NumSegments];
        int[] filterStrengths = new int[NumSegments];
        byte[] segmentProbabilities = [255, 255, 255];
        bool absoluteDelta = true;
        bool updateMap = false;
        bool useSegment = br.GetValue(1) != 0;
        if (useSegment)
        {
            updateMap = br.GetValue(1) != 0;
            if (br.GetValue(1) != 0)
            {
                absoluteDelta = br.GetValue(1) != 0;
                for (int s = 0; s < NumSegments; s++)
                    quantizers[s] = br.GetValue(1) != 0 ? br.GetSignedValue(7) : 0;
                for (int s = 0; s < NumSegments; s++)
                    filterStrengths[s] = br.GetValue(1) != 0 ? br.GetSignedValue(6) : 0;
            }
            if (updateMap)
                for (int s = 0; s < 3; s++)
                    segmentProbabilities[s] = br.GetValue(1) != 0 ? (byte)br.GetValue(8) : (byte)255;
        }
        if (br.End)
            throw new MalformedFileException("The VP8 first partition ends inside its segment header.");

        // ParseFilterHeader (section 9.4).
        bool simple = br.GetValue(1) != 0;
        int level = br.GetValue(6);
        int sharpness = br.GetValue(3);
        bool useLfDelta = br.GetValue(1) != 0;
        int[] refLfDeltas = new int[4];
        int[] modeLfDeltas = new int[4];
        if (useLfDelta && br.GetValue(1) != 0)
        {
            for (int i = 0; i < 4; i++)
                if (br.GetValue(1) != 0)
                    refLfDeltas[i] = br.GetSignedValue(6);
            for (int i = 0; i < 4; i++)
                if (br.GetValue(1) != 0)
                    modeLfDeltas[i] = br.GetSignedValue(6);
        }
        if (br.End)
            throw new MalformedFileException("The VP8 first partition ends inside its filter header.");

        var partitions = ParsePartitions(ref br, data, length, FrameHeaderSize + firstPartitionSize);
        var quantizerMatrices = ParseQuant(ref br, useSegment, absoluteDelta, quantizers);

        br.GetValue(1); // update_proba, ignored as libwebp ignores it.
        byte[] probabilities = ParseProba(ref br);
        bool useSkipProbability = br.GetValue(1) != 0;
        int skipProbability = useSkipProbability ? br.GetValue(8) : 0;
        if (br.End)
            throw new MalformedFileException("The VP8 first partition ends inside its quantiser and probability headers.");

        return new Vp8FrameHeader
        {
            Width = width,
            Height = height,
            XScale = data[7] >> 6,
            YScale = data[9] >> 6,
            Profile = (int)((bits >> 1) & 7),
            FirstPartitionSize = firstPartitionSize,
            ColorSpace = colorSpace,
            ClampType = clampType,
            UseSegment = useSegment,
            UpdateMap = updateMap,
            AbsoluteDelta = absoluteDelta,
            SegmentQuantizers = quantizers,
            SegmentFilterStrengths = filterStrengths,
            SegmentProbabilities = segmentProbabilities,
            SimpleFilter = simple,
            FilterLevel = level,
            Sharpness = sharpness,
            UseLfDelta = useLfDelta,
            RefLfDeltas = refLfDeltas,
            ModeLfDeltas = modeLfDeltas,
            FilterType =
                level == 0 ? 0
                : simple ? 1
                : 2,
            Partitions = partitions,
            Quantizers = quantizerMatrices,
            CoefficientProbabilities = probabilities,
            UseSkipProbability = useSkipProbability,
            SkipProbability = skipProbability,
            ModeReader = br.Save().State,
            FirstPartitionLoaded = LibWebPBytesLoaded(firstPartitionSize, br.LastReadStart),
        };
    }

    // ParsePartitions (section 9.5): the token partitions follow partition 0, sizes of all but the last first. A size
    // past the data is clipped; libwebp refuses only data too short for the sizes and an empty last partition (both
    // whole and incremental decoding: the latter suspends before any output).
    private static (int Offset, int Length)[] ParsePartitions(ref Vp8BitReader br, ReadOnlySpan<byte> data, int length, int start)
    {
        int count = 1 << br.GetValue(2);
        int lastPart = count - 1;
        int size = length - start;
        if (size < 3 * lastPart)
            throw new MalformedFileException($"The VP8 data ends inside the sizes of its {count} token partitions.");
        var partitions = new (int Offset, int Length)[count];
        int sizes = start;
        int partStart = start + 3 * lastPart;
        int sizeLeft = size - 3 * lastPart;
        for (int p = 0; p < lastPart; p++)
        {
            int partSize = data[sizes] | (data[sizes + 1] << 8) | (data[sizes + 2] << 16);
            if (partSize > sizeLeft)
                partSize = sizeLeft;
            partitions[p] = (partStart, partSize);
            partStart += partSize;
            sizeLeft -= partSize;
            sizes += 3;
        }
        partitions[lastPart] = (partStart, sizeLeft);
        if (sizeLeft == 0)
            throw new MalformedFileException($"The last of the VP8 frame's {count} token partitions holds no data.");
        return partitions;
    }

    // VP8ParseQuant (section 9.6, quant_dec.c).
    private static Vp8QuantMatrix[] ParseQuant(ref Vp8BitReader br, bool useSegment, bool absoluteDelta, int[] quantizers)
    {
        int baseQ0 = br.GetValue(7);
        int dqY1Dc = br.GetValue(1) != 0 ? br.GetSignedValue(4) : 0;
        int dqY2Dc = br.GetValue(1) != 0 ? br.GetSignedValue(4) : 0;
        int dqY2Ac = br.GetValue(1) != 0 ? br.GetSignedValue(4) : 0;
        int dqUvDc = br.GetValue(1) != 0 ? br.GetSignedValue(4) : 0;
        int dqUvAc = br.GetValue(1) != 0 ? br.GetSignedValue(4) : 0;

        var matrices = new Vp8QuantMatrix[NumSegments];
        for (int i = 0; i < NumSegments; i++)
        {
            int q;
            if (useSegment)
            {
                q = quantizers[i];
                if (!absoluteDelta)
                    q += baseQ0;
            }
            else if (i > 0)
            {
                matrices[i] = matrices[0];
                continue;
            }
            else
            {
                q = baseQ0;
            }
            // For all x in [0..284], x*155/100 is bitwise equal to (x*101581) >> 16 (quant_dec.c).
            int y2Ac = (Vp8Tables.AcTable[Clip(q + dqY2Ac, 127)] * 101581) >> 16;
            matrices[i] = new Vp8QuantMatrix(
                Vp8Tables.DcTable[Clip(q + dqY1Dc, 127)],
                Vp8Tables.AcTable[Clip(q, 127)],
                Vp8Tables.DcTable[Clip(q + dqY2Dc, 127)] * 2,
                y2Ac < 8 ? 8 : y2Ac,
                Vp8Tables.DcTable[Clip(q + dqUvDc, 117)],
                Vp8Tables.AcTable[Clip(q + dqUvAc, 127)],
                q + dqUvAc
            );
        }
        return matrices;
    }

    // VP8BitReader's load position after reads the last of which started with lastReadStart bits consumed (-1: no
    // read since VP8InitBitReader's load): it loads only when a read needs bits, 7 bytes at a time while 8 or more are
    // left (VP8LoadNewBytes), then one at a time up to the end (VP8LoadFinalBytes).
    internal static int LibWebPBytesLoaded(int length, long lastReadStart)
    {
        if (length == 0)
            return 0;
        long needed = Math.Max(1, (lastReadStart + 15) >> 3);
        long chunked = length >= 8 ? 7L * ((length - 8) / 7 + 1) : 0;
        return needed <= chunked ? (int)((needed + 6) / 7 * 7) : (int)Math.Min(needed, length);
    }

    private static int Clip(int v, int max) =>
        v < 0 ? 0
        : v > max ? max
        : v;

    // VP8ParseProba (tree_dec.c).
    private static byte[] ParseProba(ref Vp8BitReader br)
    {
        byte[] probabilities = new byte[Vp8Tables.CoefficientProbabilities.Length];
        for (int i = 0; i < probabilities.Length; i++)
            probabilities[i] = br.GetBit(Vp8Tables.CoefficientUpdateProbabilities[i])
                ? (byte)br.GetValue(8)
                : Vp8Tables.CoefficientProbabilities[i];
        return probabilities;
    }

    // One macroblock row as ParseFrame reads it: VP8ParseIntraModeRow from partition 0, then VP8DecodeMB for each
    // macroblock from the row's token partition (row mod partition count). Returns false only for a cut frame whose
    // token partition ends inside the row (idec suspends there; the row is not to be reconstructed); a complete
    // frame's token partition ending is malformed, and so is partition 0 ending inside the modes either way.
    internal bool ParseNextRow()
    {
        if (RowsParsed >= Header.MacroblockHeight)
            throw new InvalidOperationException($"All {Header.MacroblockHeight} VP8 macroblock rows are parsed.");
        int row = RowsParsed;
        int mbWidth = Header.MacroblockWidth;

        // VP8InitScanline: the left contexts start each row empty.
        _intraLeft.AsSpan().Clear(); // B_DC_PRED is 0.
        _nzLeft = 0;
        _nzDcLeft = 0;

        var modes = new Vp8BitReader(_data.Span.Slice(FrameHeaderSize, Header.FirstPartitionSize), _modeState, _modeEnd);
        for (int x = 0; x < mbWidth; x++)
            ParseIntraMode(ref modes, x);
        if (modes.End)
            throw new MalformedFileException($"The VP8 first partition ends inside macroblock row {row}'s modes.");
        (_modeState, _modeEnd) = modes.Save();

        int partition = row & (Header.Partitions.Length - 1);
        int partitionLength = Header.Partitions[partition].Length;
        var tokens = new Vp8BitReader(
            Partition(partition),
            _tokenStates[partition],
            _tokenEnds[partition],
            _tokenLastReadStarts[partition]
        );
        for (int x = 0; x < mbWidth; x++)
        {
            DecodeMacroblock(ref tokens, x);
            if (tokens.End)
            {
                if (_cutOff && (Header.Partitions.Length > 1 || _unread <= MaxMacroblockBytes))
                    return false;
                throw new MalformedFileException($"VP8 token partition {partition} ends inside macroblock {x} of row {row}.");
            }
            if (Header.Partitions.Length == 1)
                _unread = partitionLength - LibWebPBytesLoaded(partitionLength, tokens.LastReadStart);
        }
        (_tokenStates[partition], _tokenEnds[partition]) = tokens.Save();
        _tokenLastReadStarts[partition] = tokens.LastReadStart;
        RowsParsed++;
        return true;
    }

    // ParseIntraMode (tree_dec.c), with the hard-coded trees (the generic tree reads the same bits).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ParseIntraMode(ref Vp8BitReader br, int x)
    {
        ref Vp8Macroblock block = ref Macroblocks[x];
        Span<byte> top = _intraTop.AsSpan(4 * x, 4);
        Span<byte> modes = Modes.AsSpan(16 * x, 16);
        byte[] segments = Header.SegmentProbabilities;

        block.Segment =
            !Header.UpdateMap ? (byte)0
            : !br.GetBit(segments[0]) ? (byte)(br.GetBit(segments[1]) ? 1 : 0)
            : (byte)(br.GetBit(segments[2]) ? 3 : 2);
        block.SkipFlag = Header.UseSkipProbability && br.GetBit(Header.SkipProbability);

        block.IsI4x4 = !br.GetBit(145);
        if (!block.IsI4x4)
        {
            byte ymode = br.GetBit(156) ? (br.GetBit(128) ? TmPred : HPred) : (br.GetBit(163) ? VPred : DcPred);
            modes.Fill(ymode);
            top.Fill(ymode);
            _intraLeft.AsSpan().Fill(ymode);
        }
        else
        {
            ReadOnlySpan<byte> table = Vp8Tables.BModeProbabilities;
            for (int y = 0; y < 4; y++)
            {
                int ymode = _intraLeft[y];
                for (int i = 0; i < 4; i++)
                {
                    ReadOnlySpan<byte> prob = table.Slice((top[i] * Vp8Tables.NumBModes + ymode) * (Vp8Tables.NumBModes - 1), 9);
                    ymode =
                        !br.GetBit(prob[0]) ? DcPred
                        : !br.GetBit(prob[1]) ? TmPred
                        : !br.GetBit(prob[2]) ? VPred
                        : !br.GetBit(prob[3])
                            ? (
                                !br.GetBit(prob[4]) ? HPred
                                : !br.GetBit(prob[5]) ? BRdPred
                                : BVrPred
                            )
                        : !br.GetBit(prob[6]) ? BLdPred
                        : !br.GetBit(prob[7]) ? BVlPred
                        : !br.GetBit(prob[8]) ? BHdPred
                        : BHuPred;
                    top[i] = (byte)ymode;
                }
                top.CopyTo(modes.Slice(4 * y, 4));
                _intraLeft[y] = (byte)ymode;
            }
        }
        block.UvMode =
            !br.GetBit(142) ? DcPred
            : !br.GetBit(114) ? VPred
            : br.GetBit(183) ? TmPred
            : HPred;
    }

    // VP8DecodeMB: a macroblock's residuals, or its contexts cleared when its skip flag is set. A skipped macroblock's
    // coefficients are cleared too, where libwebp leaves them stale and unread.
    private void DecodeMacroblock(ref Vp8BitReader br, int x)
    {
        ref Vp8Macroblock block = ref Macroblocks[x];
        Span<short> coefficients = Coefficients.AsSpan(CoefficientsPerMacroblock * x, CoefficientsPerMacroblock);
        bool skip = Header.UseSkipProbability && block.SkipFlag;
        if (!skip)
        {
            skip = ParseResiduals(ref br, ref block, x, coefficients);
        }
        else
        {
            _nzLeft = _nzTop[x] = 0;
            if (!block.IsI4x4)
                _nzDcLeft = _nzDcTop[x] = 0;
            block.NonZeroY = 0;
            block.NonZeroUv = 0;
            coefficients.Clear();
        }
        block.Skip = skip;
    }

    // ParseResiduals: the macroblock's 25 blocks (Y2 first for a 16x16 macroblock, then 16 Y, 4 U, 4 V) with their
    // non-zero contexts; returns true when no coefficient is non-zero.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool ParseResiduals(ref Vp8BitReader br, ref Vp8Macroblock block, int x, Span<short> dst)
    {
        Vp8QuantMatrix q = Header.Quantizers[block.Segment];
        int first;
        int acType;
        dst.Clear();
        if (!block.IsI4x4)
        {
            Span<short> dc = stackalloc short[16];
            dc.Clear();
            int ctx = _nzDcTop[x] + _nzDcLeft;
            int nz = GetCoeffs(ref br, 1, ctx, q.Y2Dc, q.Y2Ac, 0, dc);
            _nzDcTop[x] = _nzDcLeft = (byte)(nz > 0 ? 1 : 0);
            if (nz > 1)
            {
                TransformWht(dc, dst);
            }
            else
            {
                int dc0 = (dc[0] + 3) >> 3;
                for (int i = 0; i < 16 * 16; i += 16)
                    dst[i] = (short)dc0;
            }
            first = 1;
            acType = 0;
        }
        else
        {
            first = 0;
            acType = 3;
        }

        int tnz = _nzTop[x] & 0x0f;
        int lnz = _nzLeft & 0x0f;
        uint nonZeroY = 0;
        int block16 = 0;
        for (int y = 0; y < 4; y++)
        {
            int l = lnz & 1;
            uint nzCoeffs = 0;
            for (int i = 0; i < 4; i++)
            {
                Span<short> output = dst.Slice(16 * block16++, 16);
                int ctx = l + (tnz & 1);
                int nz = GetCoeffs(ref br, acType, ctx, q.Y1Dc, q.Y1Ac, first, output);
                l = nz > first ? 1 : 0;
                tnz = (tnz >> 1) | (l << 7);
                nzCoeffs = NzCodeBits(nzCoeffs, nz, output[0] != 0);
            }
            tnz >>= 4;
            lnz = (lnz >> 1) | (l << 7);
            nonZeroY = (nonZeroY << 8) | nzCoeffs;
        }
        int outTopNz = tnz;
        int outLeftNz = lnz >> 4;

        uint nonZeroUv = 0;
        for (int ch = 0; ch < 4; ch += 2)
        {
            uint nzCoeffs = 0;
            tnz = _nzTop[x] >> (4 + ch);
            lnz = _nzLeft >> (4 + ch);
            for (int y = 0; y < 2; y++)
            {
                int l = lnz & 1;
                for (int i = 0; i < 2; i++)
                {
                    Span<short> output = dst.Slice(16 * block16++, 16);
                    int ctx = l + (tnz & 1);
                    int nz = GetCoeffs(ref br, 2, ctx, q.UvDc, q.UvAc, 0, output);
                    l = nz > 0 ? 1 : 0;
                    tnz = (tnz >> 1) | (l << 3);
                    nzCoeffs = NzCodeBits(nzCoeffs, nz, output[0] != 0);
                }
                tnz >>= 2;
                lnz = (lnz >> 1) | (l << 5);
            }
            nonZeroUv |= nzCoeffs << (4 * ch);
            outTopNz |= (tnz << 4) << ch;
            outLeftNz |= (lnz & 0xf0) << ch;
        }
        _nzTop[x] = (byte)outTopNz;
        _nzLeft = (byte)outLeftNz;

        block.NonZeroY = nonZeroY;
        block.NonZeroUv = nonZeroUv;
        return (nonZeroY | nonZeroUv) == 0;
    }

    private static uint NzCodeBits(uint nzCoeffs, int nz, bool dcNonZero) =>
        (nzCoeffs << 2)
        | (
            nz > 3 ? 3u
            : nz > 1 ? 2u
            : dcNonZero ? 1u
            : 0u
        );

    // Where the probabilities of the band of each coefficient position begin among those of a block type. Position 16 is
    // read past the last one and never used.
    private static ReadOnlySpan<byte> BandOffsets =>
        [0, 33, 66, 99, 198, 132, 165, 198, 198, 198, 198, 198, 198, 198, 198, 231, 0];

    // GetCoeffsFast (section 13.2): returns the position of the last non-zero coefficient plus one. Each value is
    // dequantised by dc (position 0) or ac and stored, truncated to 16 bits as libwebp's int16_t store does.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int GetCoeffs(ref Vp8BitReader br, int type, int ctx, int dc, int ac, int n, scoped Span<short> output)
    {
        const int TypeSize = Vp8Tables.NumBands * Vp8Tables.NumContexts * Vp8Tables.NumProbabilities;
        ref byte first = ref MemoryMarshal.GetReference(Header.CoefficientProbabilities.AsSpan(type * TypeSize, TypeSize));
        ref BoolDecoder decoder = ref br.Decoder;
        BoolDecoder.Window window = decoder.Enter();
        ref byte p = ref Unsafe.Add(ref first, BandOffsets[n] + ctx * Vp8Tables.NumProbabilities);
        for (; n < 16; ++n)
        {
            if (!window.ReadBool(ref decoder, p))
                break;
            while (!window.ReadBool(ref decoder, Unsafe.Add(ref p, 1)))
            {
                p = ref Unsafe.Add(ref first, BandOffsets[++n]);
                if (n == 16)
                    goto Done;
            }

            int v = 1;
            int next = Vp8Tables.NumProbabilities;
            if (window.ReadBool(ref decoder, Unsafe.Add(ref p, 2)))
            {
                next = 2 * Vp8Tables.NumProbabilities;
                if (!window.ReadBool(ref decoder, Unsafe.Add(ref p, 3)))
                {
                    v =
                        !window.ReadBool(ref decoder, Unsafe.Add(ref p, 4)) ? 2
                        : !window.ReadBool(ref decoder, Unsafe.Add(ref p, 5)) ? 3
                        : 4;
                }
                else
                {
                    br.Leave(window);
                    v = GetLargeValue(ref br, MemoryMarshal.CreateReadOnlySpan(ref p, Vp8Tables.NumProbabilities));
                    window = decoder.Enter();
                }
            }

            p = ref Unsafe.Add(ref first, BandOffsets[n + 1] + next);
            if (window.ReadBool(ref decoder, 128))
                v = -v;
            output[Vp8Tables.Zigzag[n]] = unchecked((short)(v * (n > 0 ? ac : dc)));
        }

        Done:
        br.Leave(window);
        return n;
    }

    // GetLargeValue (section 13.2): a coefficient of magnitude 5 or more.
    private static int GetLargeValue(ref Vp8BitReader br, scoped ReadOnlySpan<byte> p)
    {
        int v;
        if (!br.GetBit(p[6]))
        {
            if (!br.GetBit(p[7]))
            {
                v = 5 + (br.GetBit(159) ? 1 : 0);
            }
            else
            {
                v = 7 + 2 * (br.GetBit(165) ? 1 : 0);
                v += br.GetBit(145) ? 1 : 0;
            }
        }
        else
        {
            int bit1 = br.GetBit(p[8]) ? 1 : 0;
            int bit0 = br.GetBit(p[9 + bit1]) ? 1 : 0;
            int cat = 2 * bit1 + bit0;
            ReadOnlySpan<byte> table = cat switch
            {
                0 => Vp8Tables.Cat3,
                1 => Vp8Tables.Cat4,
                2 => Vp8Tables.Cat5,
                _ => Vp8Tables.Cat6,
            };
            v = 0;
            for (int i = 0; table[i] != 0; i++)
                v += v + (br.GetBit(table[i]) ? 1 : 0);
            v += 3 + (8 << cat);
        }
        return v;
    }

    // TransformWHT_C (dsp/dec.c): the inverse Walsh-Hadamard transform of the Y2 block into the DC of each of the 16
    // luma blocks, truncated to 16 bits as libwebp stores it.
    private static void TransformWht(ReadOnlySpan<short> input, Span<short> output)
    {
        Span<int> tmp = stackalloc int[16];
        for (int i = 0; i < 4; ++i)
        {
            int a0 = input[0 + i] + input[12 + i];
            int a1 = input[4 + i] + input[8 + i];
            int a2 = input[4 + i] - input[8 + i];
            int a3 = input[0 + i] - input[12 + i];
            tmp[0 + i] = a0 + a1;
            tmp[8 + i] = a0 - a1;
            tmp[4 + i] = a3 + a2;
            tmp[12 + i] = a3 - a2;
        }
        int o = 0;
        for (int i = 0; i < 4; ++i)
        {
            int dc = tmp[0 + i * 4] + 3;
            int a0 = dc + tmp[3 + i * 4];
            int a1 = tmp[1 + i * 4] + tmp[2 + i * 4];
            int a2 = tmp[1 + i * 4] - tmp[2 + i * 4];
            int a3 = dc - tmp[3 + i * 4];
            output[o + 0] = unchecked((short)((a0 + a1) >> 3));
            output[o + 16] = unchecked((short)((a3 + a2) >> 3));
            output[o + 32] = unchecked((short)((a0 - a1) >> 3));
            output[o + 48] = unchecked((short)((a3 - a2) >> 3));
            o += 64;
        }
    }

    // A partition's boolean decoder with libwebp's end of data (see the class comment). Every read checks it before
    // reading, as VP8GetBit loads before it reads; End stays set once set.
    internal ref struct Vp8BitReader
    {
        private BoolDecoder _decoder;
        private readonly long _limit;

        [UnscopedRef]
        public ref BoolDecoder Decoder => ref _decoder;

        // Takes back what was read from the decoder's window, at least one bit.
        public void Leave(in BoolDecoder.Window window)
        {
            LastReadStart = _decoder.Leave(window);
            if (LastReadStart > _limit)
                End = true;
        }

        public Vp8BitReader(ReadOnlySpan<byte> data)
        {
            _decoder = new BoolDecoder(data);
            _limit = 8L * data.Length - 8;
            End = data.IsEmpty;
            LastReadStart = -1;
        }

        public Vp8BitReader(ReadOnlySpan<byte> data, BoolDecoderState state, bool end, long lastReadStart = -1)
        {
            _decoder = new BoolDecoder(data, state);
            _limit = 8L * data.Length - 8;
            End = end;
            LastReadStart = lastReadStart;
        }

        public bool End { get; private set; }

        // BitsConsumed when the last read started, -1 before any.
        public long LastReadStart { get; private set; }

        public readonly (BoolDecoderState State, bool End) Save() => (_decoder.Save(), End);

        public bool GetBit(int probability)
        {
            LastReadStart = _decoder.BitsConsumed;
            if (LastReadStart > _limit)
                End = true;
            return _decoder.ReadBool(probability);
        }

        // VP8GetValue: bits high first, each at probability 128.
        public int GetValue(int bits)
        {
            int v = 0;
            while (bits-- > 0)
                v |= (GetBit(128) ? 1 : 0) << bits;
            return v;
        }

        // VP8GetSignedValue: a magnitude, then its sign.
        public int GetSignedValue(int bits)
        {
            int value = GetValue(bits);
            return GetBit(128) ? -value : value;
        }

        // VP8GetSigned: v with a sign read at probability 128. libwebp's shortcut always shifts once, which equals
        // ReadBool(128) for every range but 255, and that range only precedes a partition's first read.
        public int GetSigned(int v) => GetBit(128) ? -v : v;
    }
}
