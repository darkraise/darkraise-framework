// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_cache.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Render;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// PassesDecoderState and PassesSharedState of a VarDCT frame: the DC image (its own, or an LF frame's) and its
// contexts, the quant field, the AC strategy and colour correlation maps per block, the frame's global VarDCT data with
// each pass's coefficient orders and histograms, and the padded pixel planes the AC groups write (8 XBlocks x 8
// YBlocks; XYB, or Cb, Y and Cr), a subsampled channel at the top left of its DC and pixel planes at its own size. The
// section readers come from dec_frame.cc
// (DecodeGlobalDCInfo, ProcessACGlobal) and dec_modular.cc (DecodeVarDCTDC, DecodeAcMetadata, DecodeQuantTable).
internal sealed class JxlVarDctFrame
{
    // kGroupDimInBlocks: the varblock bound of DecodeAcMetadata, whatever the frame's group size.
    private const int GroupDimInBlocks = 32;

    // LoopFilter::kEpfSharpEntries.
    private const int EpfSharpEntries = 8;

    // kOrderEnc.
    private static readonly JxlU32 Order0 = JxlU32.Val(0x5F);
    private static readonly JxlU32 Order1 = JxlU32.Val(0x13);
    private static readonly JxlU32 Order2 = JxlU32.Val(0);
    private static readonly JxlU32 Order3 = JxlU32.BitsOffset(JxlCoeffOrder.NumOrders, 0);

    private readonly JxlFrameHeader _header;
    private readonly JxlFrameDimensions _dimensions;
    private readonly JxlModularFrame _modular;
    private readonly JxlDecodeBudget _budget;
    private readonly int _bitDepth;
    private JxlQuantizer? _quantizer;
    private JxlBlockContextMap? _blockContext;
    private JxlColorCorrelation? _correlation;
    private JxlEntropyCode[] _codes = [];
    private int _numHistograms;
    private int[][] _orders = [];

    public JxlVarDctFrame(
        JxlFrameHeader header,
        JxlFrameDimensions dimensions,
        JxlImageMetadata metadata,
        JxlModularFrame modular,
        float[][]? dcFrame,
        JxlDecodeBudget budget,
        bool jpeg = false
    )
    {
        _header = header;
        _dimensions = dimensions;
        _modular = modular;
        _budget = budget;
        _bitDepth = (int)metadata.BitDepth.BitsPerSample;
        XBlocks = (int)dimensions.XSizeBlocks;
        YBlocks = (int)dimensions.YSizeBlocks;
        long blocks = (long)XBlocks * YBlocks;
        UsesDcFrame = dcFrame is not null;
        if (dcFrame is not null && dcFrame.Any(plane => plane.Length != blocks))
        {
            throw new MalformedFileException("A JPEG XL frame's LF frame does not have one sample per block.");
        }

        Dc =
            dcFrame
            ??
            [
                budget.Allocate<float>(blocks, "DC plane"),
                budget.Allocate<float>(blocks, "DC plane"),
                budget.Allocate<float>(blocks, "DC plane"),
            ];
        QuantDc = budget.Allocate<byte>(blocks, "DC context map");
        QuantField = budget.Allocate<int>(blocks, "quant field");
        EpfSharpness = budget.Allocate<byte>(blocks, "EPF sharpness map");
        Strategy = budget.Allocate<byte>(blocks, "AC strategy map");
        Array.Fill(Strategy, JxlAcStrategy.Invalid);
        TilesX = (XBlocks + 7) >> 3;
        long tiles = (long)TilesX * ((YBlocks + 7) >> 3);
        YToX = budget.Allocate<sbyte>(tiles, "colour correlation map");
        YToB = budget.Allocate<sbyte>(tiles, "colour correlation map");
        // A frame rebuilt as a JPEG is never rendered.
        long pixels = jpeg ? 0 : 64L * blocks;
        Pixels =
        [
            budget.Allocate<float>(pixels, "XYB plane"),
            budget.Allocate<float>(pixels, "XYB plane"),
            budget.Allocate<float>(pixels, "XYB plane"),
        ];
    }

    public JxlChromaSubsampling Subsampling => _header.ChromaSubsampling;

    public int XBlocks { get; }

    public int YBlocks { get; }

    public int TilesX { get; }

    // The DC image, X, Y and B, one sample per block (XBlocks apart).
    public float[][] Dc { get; private set; }

    // kUseDcFrame: the DC image is an LF frame's, so the DC groups hold no DC and its contexts stay zero.
    public bool UsesDcFrame { get; }

    // Each block's DC context (BlockCtxMap's DC bucket).
    public byte[] QuantDc { get; }

    // raw_quant_field: each varblock's quantisation step, 1 to 256, on its first block.
    public int[] QuantField { get; }

    // epf_sharpness: each block's index into the EPF sharpness table.
    public byte[] EpfSharpness { get; }

    // Each block's strategy byte: raw strategy << 1 | 1 on a varblock's first block; JxlAcStrategy.Invalid when unset.
    public byte[] Strategy { get; }

    // ytox_map and ytob_map: one factor per 8x8 tile of blocks, TilesX apart.
    public sbyte[] YToX { get; }

    public sbyte[] YToB { get; }

    // The X, Y and B pixel planes, 8 XBlocks wide.
    public float[][] Pixels { get; }

    public uint UsedAcs { get; private set; }

    public JxlQuantWeights Matrices { get; } = new();

    public JxlQuantizer Quantizer => _quantizer ?? throw NotRead();

    public JxlBlockContextMap BlockContext => _blockContext ?? throw NotRead();

    public JxlColorCorrelation Correlation => _correlation ?? throw NotRead();

    public int NumHistograms => _numHistograms;

    public int Passes => _header.Passes.NumPasses;

    // Pass pass's histograms.
    public JxlEntropyCode Code(int pass) => pass < _codes.Length ? _codes[pass] : throw NotRead();

    // Pass pass's coefficient orders, JxlCoeffOrder.Offset apart.
    public int[] Order(int pass) => pass < _orders.Length ? _orders[pass] : throw NotRead();

    // ProcessDCGlobal's VarDCT part: DequantMatrices::DecodeDC, then DecodeGlobalDCInfo.
    public void ReadDcGlobal(JxlBitReader reader)
    {
        Matrices.DecodeDc(reader);
        _quantizer = JxlQuantizer.Read(reader, Matrices);
        _blockContext = JxlBlockContextMap.Read(reader);
        _correlation = JxlColorCorrelation.Read(reader);
    }

    // DecodeVarDCTDC: the group's quantised DC (modular channels Y, X, B) dequantised into the DC image.
    public void DecodeDc(JxlBitReader reader, long group, CancellationToken cancellationToken)
    {
        var (x0, y0, width, height) = DcGroupRect(group);
        int extraPrecision = (int)reader.ReadBits(2);
        float mul = 1.0f / (1 << extraPrecision);
        var image = new JxlModularImage(width, height, _bitDepth);
        var subsampling = _header.ChromaSubsampling;
        for (int i = 0; i < 3; i++)
        {
            // Channels Y, X, B: each shrunk by its colour channel's subsampling.
            int c = i < 2 ? i ^ 1 : i;
            image.Channels.Add(JxlChannel.Placeholder(width >> subsampling.HShift(c), height >> subsampling.VShift(c), 0, 0));
        }

        _modular.DecodeStream(reader, image, JxlModularFrame.VarDctDcStream(group), cancellationToken);
        JxlDcDequant.Dequantize(
            Dc,
            QuantDc,
            XBlocks,
            x0,
            y0,
            width,
            height,
            image.Channels[0].Pixels,
            image.Channels[1].Pixels,
            image.Channels[2].Pixels,
            Quantizer.MulDc,
            mul,
            Correlation.DcFactors,
            BlockContext,
            subsampling
        );
        image.RemoveChannels(0, image.Channels.Count, _budget);
    }

    // DecodeAcMetadata: the group's colour correlation tiles, then each varblock's strategy and quantisation step, set on
    // every block it covers.
    public void DecodeAcMetadata(JxlBitReader reader, long group, CancellationToken cancellationToken)
    {
        var (x0, y0, width, height) = DcGroupRect(group);
        int count = (int)reader.ReadBits(JxlBitReader.CeilLog2Nonzero((uint)(width * height))) + 1;
        int tileX0 = x0 >> 3;
        int tileY0 = y0 >> 3;
        int tilesW = (width + 7) >> 3;
        int tilesH = (height + 7) >> 3;
        var image = new JxlModularImage(width, height, _bitDepth);
        image.Channels.Add(JxlChannel.Placeholder(tilesW, tilesH, 3, 3));
        image.Channels.Add(JxlChannel.Placeholder(tilesW, tilesH, 3, 3));
        image.Channels.Add(JxlChannel.Placeholder(count, 2, 0, 0));
        image.Channels.Add(JxlChannel.Placeholder(width, height, 0, 0));
        _modular.DecodeStream(reader, image, JxlModularFrame.AcMetadataStream(_dimensions, group), cancellationToken);

        // ConvertPlaneAndClamp.
        int[] ytox = image.Channels[0].Pixels;
        int[] ytob = image.Channels[1].Pixels;
        for (int ty = 0; ty < tilesH; ty++)
        {
            for (int tx = 0; tx < tilesW; tx++)
            {
                int at = ((tileY0 + ty) * TilesX) + tileX0 + tx;
                YToX[at] = (sbyte)Math.Clamp(ytox[(ty * tilesW) + tx], sbyte.MinValue, sbyte.MaxValue);
                YToB[at] = (sbyte)Math.Clamp(ytob[(ty * tilesW) + tx], sbyte.MinValue, sbyte.MaxValue);
            }
        }

        int[] strategies = image.Channels[2].Pixels;
        int[] sharpness = image.Channels[3].Pixels;
        int xlim = Math.Min(XBlocks, x0 + width);
        int ylim = Math.Min(YBlocks, y0 + height);
        int num = 0;
        uint used = 0;
        for (int iy = 0; iy < height; iy++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.AcMetadataRow, iy, cancellationToken);
            int y = y0 + iy;
            for (int ix = 0; ix < width; ix++)
            {
                int x = x0 + ix;
                int sharp = sharpness[(iy * width) + ix];
                if (sharp is < 0 or >= EpfSharpEntries)
                {
                    throw new MalformedFileException("A JPEG XL frame's EPF sharpness is out of range.");
                }

                EpfSharpness[(y * XBlocks) + x] = (byte)sharp;

                if (Strategy[(y * XBlocks) + x] != JxlAcStrategy.Invalid)
                {
                    continue;
                }

                if (num >= count)
                {
                    throw new MalformedFileException("A JPEG XL frame's AC metadata lists too few varblocks.");
                }

                int raw = strategies[num];
                if (!JxlAcStrategy.IsValid(raw))
                {
                    throw new MalformedFileException($"A JPEG XL frame has the invalid AC strategy {raw}.");
                }

                used |= 1u << raw;
                var type = (JxlAcStrategyType)raw;
                if (
                    (JxlAcStrategy.CoveredBlocksX(type) > 1 || JxlAcStrategy.CoveredBlocksY(type) > 1)
                    && !_header.ChromaSubsampling.Is444
                )
                {
                    throw new MalformedFileException(
                        "A JPEG XL varblock of several blocks is in a frame that subsamples chroma."
                    );
                }

                int nextX = x + JxlAcStrategy.CoveredBlocksX(type);
                int nextY = y + JxlAcStrategy.CoveredBlocksY(type);
                if (nextX > ((x / GroupDimInBlocks) + 1) * GroupDimInBlocks || nextX > xlim)
                {
                    throw new MalformedFileException("A JPEG XL varblock crosses its group horizontally.");
                }

                if (nextY > ((y / GroupDimInBlocks) + 1) * GroupDimInBlocks || nextY > ylim)
                {
                    throw new MalformedFileException("A JPEG XL varblock crosses its group vertically.");
                }

                // AcStrategyImage::SetNoBoundsCheck: every covered block, the first one marked.
                for (int by = y; by < nextY; by++)
                {
                    for (int bx = x; bx < nextX; bx++)
                    {
                        Strategy[(by * XBlocks) + bx] = (byte)((raw << 1) | (by == y && bx == x ? 1 : 0));
                    }
                }

                QuantField[(y * XBlocks) + x] = 1 + Math.Clamp(strategies[count + num], 0, JxlQuantizer.QuantMax - 1);
                num++;
            }
        }

        UsedAcs |= used;
        image.RemoveChannels(0, image.Channels.Count, _budget);
    }

    // FinalizeDC: adaptive DC smoothing unless the frame skips it or takes an LF frame's DC.
    public void FinishDc()
    {
        if ((_header.Flags & JxlFrameHeader.SkipAdaptiveDcSmoothing) != 0 || UsesDcFrame)
        {
            return;
        }

        var smoothed = JxlDcDequant.Smooth(
            Quantizer.MulDc,
            Dc,
            XBlocks,
            YBlocks,
            count => _budget.Allocate<float>(count, "DC plane")
        );
        if (!ReferenceEquals(smoothed, Dc))
        {
            foreach (float[] plane in Dc)
            {
                _budget.Release(plane);
            }

            Dc = smoothed;
        }
    }

    // ProcessACGlobal: the quantisation tables, the histogram count, then each pass's coefficient orders and histograms.
    public void ReadAcGlobal(JxlBitReader reader, CancellationToken cancellationToken)
    {
        Matrices.Decode(reader, (tables, width, height, index) => RawQuantTable(tables, width, height, index, cancellationToken));
        Matrices.EnsureComputed(UsedAcs);
        int histogramBits = JxlBitReader.CeilLog2Nonzero((uint)_dimensions.NumGroups);
        _numHistograms = 1 + (int)reader.ReadBits(histogramBits);
        int passes = _header.Passes.NumPasses;
        _orders = new int[passes][];
        _codes = new JxlEntropyCode[passes];
        for (int pass = 0; pass < passes; pass++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Pass, pass, cancellationToken);
            uint usedOrders = reader.ReadU32(Order0, Order1, Order2, Order3);
            _orders[pass] = _budget.Allocate<int>(JxlCoeffOrder.Size(UsedAcs), "coefficient orders");
            JxlCoeffOrder.Decode(reader, usedOrders, UsedAcs, _orders[pass], _budget);
            _codes[pass] = JxlEntropyCode.Read(
                reader,
                _numHistograms * BlockContext.NumAcContexts,
                long.MaxValue,
                charge: bytes => _budget.Charge(bytes, "AC histograms")
            );
        }
    }

    // The AC group's coefficients, every pass of them (readers in pass order), into the pixel planes.
    public void DecodeAcGroup(JxlBitReader[] readers, long group, JxlGroupDecoder decoder, CancellationToken cancellationToken)
    {
        long gx = group % _dimensions.XSizeGroups;
        long gy = group / _dimensions.XSizeGroups;
        int dim = _dimensions.GroupDim >> 3;
        int x0 = (int)(gx * dim);
        int y0 = (int)(gy * dim);
        decoder.Decode(
            this,
            readers,
            x0,
            y0,
            Math.Min(dim, XBlocks - x0),
            Math.Min(dim, YBlocks - y0),
            _header.Passes.Shift,
            cancellationToken
        );
    }

    // The pixel planes cut to the frame's size, a subsampled channel cut to its own and upsampled, through the
    // restoration filters (Gaborish, then the EPF passes).
    public float[][] Render(CancellationToken cancellationToken)
    {
        int width = (int)_dimensions.XSize;
        int height = (int)_dimensions.YSize;
        int stride = 8 * XBlocks;
        var subsampling = _header.ChromaSubsampling;
        var planes = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            int hshift = subsampling.HShift(c);
            int vshift = subsampling.VShift(c);
            int channelWidth = (int)JxlFrameDimensions.DivCeil(width, 1 << hshift);
            int channelHeight = (int)JxlFrameDimensions.DivCeil(height, 1 << vshift);
            if (channelWidth == stride && Pixels[c].Length == (long)channelWidth * channelHeight)
            {
                planes[c] = Pixels[c];
            }
            else
            {
                planes[c] = _budget.Allocate<float>((long)channelWidth * channelHeight, "float plane");
                for (int y = 0; y < channelHeight; y++)
                {
                    Pixels[c].AsSpan(y * stride, channelWidth).CopyTo(planes[c].AsSpan(y * channelWidth, channelWidth));
                }

                _budget.Release(Pixels[c]);
            }

            planes[c] = JxlChromaUpsamplingStage.Apply(
                planes[c],
                channelWidth,
                channelHeight,
                hshift,
                vshift,
                width,
                height,
                _budget,
                cancellationToken
            );
        }

        var filter = _header.LoopFilter;
        if (filter.Gaborish)
        {
            JxlGaborishStage.Apply(filter, planes, width, height, _budget, cancellationToken);
        }

        if (filter.EpfIterations > 0)
        {
            float[] sigma = JxlEpfSigma.Compute(filter, this, _budget);
            JxlEpfStage.Apply(filter, sigma, XBlocks, planes, width, height, _budget, cancellationToken);
            _budget.Release(sigma);
        }

        return planes;
    }

    // DequantMatrices::Decode's raw table: DecodeQuantTable's modular stream, three channels width x height.
    private int[] RawQuantTable(JxlBitReader reader, int width, int height, int index, CancellationToken cancellationToken)
    {
        var image = new JxlModularImage(width, height, 8);
        for (int c = 0; c < 3; c++)
        {
            image.Channels.Add(JxlChannel.Placeholder(width, height, 0, 0));
        }

        _modular.DecodeStream(reader, image, JxlModularFrame.QuantTableStream(_dimensions, index), cancellationToken);
        int plane = width * height;
        int[] table = _budget.Allocate<int>(3L * plane, "raw quantisation table");
        for (int c = 0; c < 3; c++)
        {
            image.Channels[c].Pixels.AsSpan(0, plane).CopyTo(table.AsSpan(c * plane));
        }

        image.RemoveChannels(0, image.Channels.Count, _budget);
        return table;
    }

    // FrameDimensions::DCGroupRect, in blocks.
    private (int X0, int Y0, int Width, int Height) DcGroupRect(long group)
    {
        long gx = group % _dimensions.XSizeDcGroups;
        long gy = group / _dimensions.XSizeDcGroups;
        int dim = _dimensions.GroupDim;
        int x0 = (int)(gx * dim);
        int y0 = (int)(gy * dim);
        return (x0, y0, Math.Min(dim, XBlocks - x0), Math.Min(dim, YBlocks - y0));
    }

    private static InvalidOperationException NotRead() => new("The VarDCT frame's global data is not read.");
}
