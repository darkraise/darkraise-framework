// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdmainct.c and src/jdsample.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Dct;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Turns MCU rows of coefficients into output rows: the IDCT of each component (<c>jdcoefct.c</c>), upsampling as
/// <c>jinit_upsampler</c> chooses it with fancy upsampling on (<c>jdsample.c</c>), colour conversion (<c>jdcolor.c</c>),
/// and the rows, cropped to the image, written to plane 0 of the sink in bands of one MCU row. The stage does not call
/// <see cref="IPixelSink.Begin"/>.
/// </summary>
/// <remarks>
/// <para>
/// A 12-bit frame runs the same pipeline over 16-bit samples (<c>jidctint.c</c>, <c>jdsample.c</c> and <c>jdcolor.c</c>
/// built for 12 bits) and widens each output sample to 16 bits by repeating its bit pattern. Four components are
/// written as CMYK: stored values, or YCCK converted by <c>ycck_cmyk_convert</c>.
/// </para>
/// <para>
/// A lossless frame has no IDCT: <see cref="EmitSamples"/> takes its sample planes, box-upsamples them (its
/// <c>min_DCT_scaled_size</c> is 1, so <c>jinit_upsampler</c> never chooses a fancy method), copies or interleaves them
/// (<c>jdcolor.c</c> allows no other conversion in lossless mode), and widens a precision other than 8 and 16 to 8 bits
/// (precision 8 and below) or 16 bits by repeating its bit pattern, as the reference tool does.
/// </para>
/// <para>
/// When a component is upsampled vertically by the triangle filter, a band's first and last rows need the sample rows
/// above and below it, so each band is written once the next MCU row is decoded, and the last band with it. As
/// <c>jdmainct.c</c>'s context rows do, the row above the first and below the last real sample row repeat it.
/// </para>
/// </remarks>
internal sealed class JpegOutputStage
{
    /// <summary>How a component reaches the output size (<c>jinit_upsampler</c>'s methods).</summary>
    internal enum Upsampling
    {
        /// <summary>Already at the output size (<c>fullsize_upsample</c>).</summary>
        None,

        /// <summary>Twice as wide by the triangle filter.</summary>
        H2V1Fancy,

        /// <summary>Twice as tall by the triangle filter.</summary>
        H1V2Fancy,

        /// <summary>Twice as wide and tall by the triangle filter.</summary>
        H2V2Fancy,

        /// <summary>Each sample repeated (<c>h2v1_upsample</c>, <c>h2v2_upsample</c>, <c>int_upsample</c>).</summary>
        Box,
    }

    private sealed class Plane
    {
        public required JpegComponent Component { get; init; }
        public required int IdctSize { get; init; }
        public required Upsampling Method { get; init; }
        public required int HExpand { get; init; }
        public required int VExpand { get; init; }

        // downsampled_width and downsampled_height: the real samples; the IDCT fills whole blocks past them.
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required int Stride { get; init; }
        public required int RowsPerMcu { get; init; }

        // Two MCU rows of samples, by the row's parity, and the last sample row of the MCU row before them; a 12-bit
        // frame's in WideSamples and WideAbove.
        public byte[] Samples { get; init; } = [];
        public byte[] Above { get; init; } = [];
        public byte[] Upsampled { get; init; } = [];
        public ushort[] WideSamples { get; init; } = [];
        public ushort[] WideAbove { get; init; } = [];

        // The upsampled row of a component whose samples are wider than 8 bits.
        public ushort[] Wide { get; init; } = [];
    }

    private readonly JpegFrame _frame;
    private readonly int _width;
    private readonly int _height;
    private readonly JpegColorSpace _colorSpace;
    private readonly IPixelSink _sink;
    private readonly Plane[] _planes;
    private readonly bool _context;
    private readonly int _bandHeight;
    private readonly bool _wide;
    private readonly int _rowBytes;
    private readonly byte[] _band;
    private readonly RgbLayout _layout;
    private readonly ushort[]? _widen;
    private int _nextRow;

    // The whole picture, when its rows go there and not to the sink.
    private Memory<byte> _direct;

    /// <summary>Plans the output of <paramref name="frame"/>.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="colorSpace">The colour space <see cref="JpegColorSpaceRules.Resolve"/> chose.</param>
    /// <param name="scale">The scale; a lossless frame takes only the full scale.</param>
    /// <param name="sink">Receives the rows.</param>
    /// <param name="layout">The layout of the pixels of an 8-bit YCbCr frame.</param>
    /// <param name="direct">Whether the rows go to the memory that <see cref="Begin"/> takes, and not to the sink.</param>
    /// <exception cref="UnsupportedFormatException">A component's sampling factors do not divide the frame's largest ones.</exception>
    /// <exception cref="NotSupportedException">The frame is lossless and needs a colour conversion or is scaled, or its colour space does not match its component count.</exception>
    public JpegOutputStage(
        JpegFrame frame,
        JpegColorSpace colorSpace,
        JpegScalePlan scale,
        IPixelSink sink,
        RgbLayout layout = RgbLayout.Rgb,
        bool direct = false
    )
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(scale);
        ArgumentNullException.ThrowIfNull(sink);
        if (frame.Lossless && scale.Denominator != 1)
            throw new NotSupportedException("A lossless JPEG decodes only at full scale.");
        int channels = colorSpace switch
        {
            JpegColorSpace.Gray when frame.Components.Length == 1 => 1,
            JpegColorSpace.Rgb when frame.Components.Length == 3 => 3,
            JpegColorSpace.YCbCr when frame.Components.Length == 3 && !frame.Lossless => 3,
            JpegColorSpace.Cmyk when frame.Components.Length == 4 => 4,
            JpegColorSpace.Ycck when frame.Components.Length == 4 && !frame.Lossless => 4,
            _ => throw new NotSupportedException(
                $"JPEG output of {frame.Components.Length} components as {colorSpace} is not implemented yet."
            ),
        };

        _frame = frame;
        _width = scale.Width;
        _height = scale.Height;
        _colorSpace = colorSpace;
        _sink = sink;
        _bandHeight = frame.Lossless ? frame.MaxV : frame.MaxV * scale.MinSize;
        _wide = frame.Precision > 8;
        _layout = layout;
        if (layout != RgbLayout.Rgb)
            channels = 4;
        _rowBytes = _width * channels * (_wide ? 2 : 1);
        if (frame.Precision is not (8 or 16))
            _widen = WideningTable(frame.Precision, frame.Precision <= 8 ? 8 : 16);
        _band = direct ? [] : new byte[_rowBytes * _bandHeight];
        _planes = new Plane[frame.Components.Length];
        for (int i = 0; i < _planes.Length; i++)
            _planes[i] = PlanComponent(frame, frame.Components[i], scale.ComponentSizes[i], scale.MinSize);
        _context = Array.Exists(_planes, p => p.Method is Upsampling.H1V2Fancy or Upsampling.H2V2Fancy);
    }

    /// <summary>Takes the memory of the whole picture, rows without a gap.</summary>
    public void Begin(Memory<byte> picture) => _direct = picture;

    /// <summary>Each component's IDCT size, by frame component index.</summary>
    internal IReadOnlyList<int> ComponentIdctSizes => [.. _planes.Select(p => p.IdctSize)];

    /// <summary>Each component's upsampling, by frame component index.</summary>
    internal IReadOnlyList<Upsampling> ComponentUpsampling => [.. _planes.Select(p => p.Method)];

    /// <summary>
    /// Takes the IDCT of <paramref name="store"/>'s current MCU row and writes every band that is now complete. Rows
    /// must come in order from 0.
    /// </summary>
    /// <param name="store">The store, holding MCU row <paramref name="mcuRow"/>.</param>
    /// <param name="mcuRow">The MCU row.</param>
    /// <param name="cancellationToken">Checked before each band.</param>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public void EmitMcuRow(JpegCoefficientStore store, int mcuRow, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (mcuRow != _nextRow || store.CurrentMcuRow != mcuRow)
            throw new InvalidOperationException($"MCU row {_nextRow} was expected, row {mcuRow} was given.");

        foreach (Plane plane in _planes)
        {
            if (_wide)
            {
                Span<ushort> slot = Slot(plane.WideSamples, plane, mcuRow);
                if (_context && mcuRow >= 2)
                    slot.Slice((plane.RowsPerMcu - 1) * plane.Stride, plane.Stride).CopyTo(plane.WideAbove);
                Idct12(store, plane, mcuRow, slot);
            }
            else
            {
                Span<byte> slot = Slot(plane.Samples, plane, mcuRow);
                if (_context && mcuRow >= 2)
                    slot.Slice((plane.RowsPerMcu - 1) * plane.Stride, plane.Stride).CopyTo(plane.Above);
                Idct(store, plane, mcuRow, slot);
            }
        }
        _nextRow++;

        if (!_context)
        {
            EmitBand(mcuRow, cancellationToken);
            return;
        }
        if (mcuRow >= 1)
            EmitBand(mcuRow - 1, cancellationToken);
        if (mcuRow == _frame.McuRows - 1)
            EmitBand(mcuRow, cancellationToken);
    }

    // jinit_upsampler over the IDCT-scaled sizes of jpeg_calc_output_dimensions: a component's input group is its
    // sampling factors times its IDCT size over the smallest one. Fancy upsampling is off for a lossless frame and at
    // 1/8 scale (min_DCT_scaled_size 1), and rows of 1 or 2 samples are box-upsampled horizontally.
    private static Plane PlanComponent(JpegFrame frame, JpegComponent component, int size, int min)
    {
        int h = component.H * size / min,
            v = component.V * size / min,
            maxH = frame.MaxH,
            maxV = frame.MaxV;
        int width = (int)DivRoundUp((long)frame.Width * component.H * size, maxH * 8L);
        int height = (int)DivRoundUp((long)frame.Height * component.V * size, maxV * 8L);
        bool fancy = !frame.Lossless && min > 1;

        Upsampling method;
        if (h == maxH && v == maxV)
            method = Upsampling.None;
        else if (h * 2 == maxH && v == maxV)
            method = fancy && width > 2 ? Upsampling.H2V1Fancy : Upsampling.Box;
        else if (h == maxH && v * 2 == maxV && fancy)
            method = Upsampling.H1V2Fancy;
        else if (h * 2 == maxH && v * 2 == maxV)
            method = fancy && width > 2 ? Upsampling.H2V2Fancy : Upsampling.Box;
        else if (maxH % h == 0 && maxV % v == 0)
            method = Upsampling.Box;
        else
            throw new UnsupportedFormatException(
                $"{JpegMarkerReader.MarkerName(frame.Marker)} at offset {frame.Offset.ToString(CultureInfo.InvariantCulture)}: "
                    + $"component {component.Id} has sampling factors {component.H}x{component.V}, which do not divide "
                    + $"{maxH}x{maxV}."
            );

        int hExpand = maxH / h;
        if (frame.Lossless)
            return new Plane
            {
                Component = component,
                IdctSize = size,
                Method = method,
                HExpand = hExpand,
                VExpand = maxV / v,
                Width = width,
                Height = height,
                Stride = component.BlocksPerLine,
                RowsPerMcu = component.V,
                Wide = method == Upsampling.None ? [] : new ushort[width * hExpand],
            };
        int stride = component.BlocksPerLine * size;
        int rowsPerMcu = component.V * size;
        bool wide = frame.Precision > 8;
        bool full = method == Upsampling.None;
        return new Plane
        {
            Component = component,
            IdctSize = size,
            Method = method,
            HExpand = hExpand,
            VExpand = maxV / v,
            Width = width,
            Height = height,
            Stride = stride,
            RowsPerMcu = rowsPerMcu,
            Samples = wide ? [] : new byte[stride * rowsPerMcu * 2],
            Above = wide ? [] : new byte[stride],
            Upsampled = wide || full ? [] : new byte[width * hExpand],
            WideSamples = wide ? new ushort[stride * rowsPerMcu * 2] : [],
            WideAbove = wide ? new ushort[stride] : [],
            Wide = wide && !full ? new ushort[width * hExpand] : [],
        };
    }

    /// <summary>Writes every row of a lossless frame's samples, in bands of <see cref="JpegFrame.MaxV"/> rows.</summary>
    /// <param name="store">The samples, every scan decoded.</param>
    /// <param name="cancellationToken">Checked before each band.</param>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public void EmitSamples(JpegSampleStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!_frame.Lossless)
            throw new InvalidOperationException("Only a lossless frame has sample planes.");
        int width = _frame.Width;
        int channels = _planes.Length;
        bool wide = _frame.Precision > 8;
        Span<ushort> wideBand = wide ? MemoryMarshal.Cast<byte, ushort>(_band.AsSpan()) : [];
        for (int top = 0; top < _frame.Height; top += _bandHeight)
        {
            cancellationToken.ThrowIfCancellationRequested();
            JpegTestHooks.OnMcuRow?.Invoke("output");
            int count = Math.Min(_bandHeight, _frame.Height - top);
            for (int i = 0; i < count; i++)
            {
                int y = top + i;
                int start = i * width * channels;
                for (int c = 0; c < channels; c++)
                {
                    ReadOnlySpan<ushort> row = UpsampleSamples(store, _planes[c], y)[..width];
                    if (wide)
                    {
                        Span<ushort> output = wideBand[start..];
                        for (int x = 0; x < width; x++)
                            output[(x * channels) + c] = _widen is null ? row[x] : _widen[row[x]];
                    }
                    else
                    {
                        Span<byte> output = _band.AsSpan(start);
                        for (int x = 0; x < width; x++)
                            output[(x * channels) + c] = (byte)(_widen is null ? row[x] : _widen[row[x]]);
                    }
                }
            }
            _sink.WriteRows(0, top, count, _band.AsSpan(0, count * _rowBytes), _rowBytes);
        }
    }

    // fullsize_upsample, or h2v1_upsample, h2v2_upsample and int_upsample, which all repeat each sample.
    private static ReadOnlySpan<ushort> UpsampleSamples(JpegSampleStore store, Plane plane, int y)
    {
        ushort[] samples = store.Planes[plane.Component.Index];
        int row = y / plane.VExpand;
        ReadOnlySpan<ushort> input = samples.AsSpan(row * plane.Stride, plane.Stride);
        if (plane.Method == Upsampling.None)
            return input;
        JpegResample.UpsampleBox(input[..plane.Width], plane.Width, plane.HExpand, plane.Wide, 16);
        return plane.Wide;
    }

    // The reference tool's replicate(): the precision's bit pattern repeated until it fills the output's bits.
    private static ushort[] WideningTable(int precision, int bits)
    {
        var table = new ushort[1 << precision];
        for (int v = 0; v < table.Length; v++)
        {
            ulong pattern = 0;
            int filled = 0;
            while (filled < bits)
            {
                pattern = (pattern << precision) | (uint)v;
                filled += precision;
            }
            table[v] = (ushort)(pattern >> (filled - bits));
        }
        return table;
    }

    private static Span<T> Slot<T>(T[] samples, Plane plane, int mcuRow) =>
        samples.AsSpan((mcuRow & 1) * plane.RowsPerMcu * plane.Stride, plane.RowsPerMcu * plane.Stride);

    // decompress_onepass: only the blocks inside the component's own block area are transformed, each by the IDCT of its
    // scaled size (jddctmgr.c: jpeg_idct_islow, _4x4, _2x2 or _1x1).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Idct(JpegCoefficientStore store, Plane plane, int mcuRow, Span<byte> slot)
    {
        JpegComponent component = plane.Component;
        ReadOnlySpan<short> multipliers = store.Multipliers(component.Index);
        int size = plane.IdctSize;
        for (int y = 0; y < component.V; y++)
        {
            int blockRow = (mcuRow * component.V) + y;
            if (blockRow >= component.BlockRows)
                break;
            for (int x = 0; x < component.BlocksPerLine; x++)
            {
                ReadOnlySpan<short> block = store.StoredBlock(component.Index, blockRow, x);
                Span<byte> output = slot[((y * size * plane.Stride) + (x * size))..];
                switch (size)
                {
                    case 8:
                        JpegIdct.Islow8x8(block, multipliers, output, plane.Stride);
                        break;
                    case 4:
                        JpegIdct.Islow4x4(block, multipliers, output, plane.Stride);
                        break;
                    case 2:
                        JpegIdct.Islow2x2(block, multipliers, output, plane.Stride);
                        break;
                    default:
                        JpegIdct.Islow1x1(block, multipliers, output, plane.Stride);
                        break;
                }
            }
        }
    }

    // The 12-bit IDCT: ISLOW_MULT_TYPE is the reference build's int MULTIPLIER, so the multipliers are the table's
    // unsigned values, which the store keeps as wrapped shorts.
    private static void Idct12(JpegCoefficientStore store, Plane plane, int mcuRow, Span<ushort> slot)
    {
        JpegComponent component = plane.Component;
        ReadOnlySpan<short> stored = store.Multipliers(component.Index);
        Span<int> multipliers = stackalloc int[64];
        for (int k = 0; k < 64; k++)
            multipliers[k] = (ushort)stored[k];
        Span<short> samples = MemoryMarshal.Cast<ushort, short>(slot);
        int size = plane.IdctSize;
        for (int y = 0; y < component.V; y++)
        {
            int blockRow = (mcuRow * component.V) + y;
            if (blockRow >= component.BlockRows)
                break;
            for (int x = 0; x < component.BlocksPerLine; x++)
            {
                ReadOnlySpan<short> block = store.StoredBlock(component.Index, blockRow, x);
                Span<short> output = samples[((y * size * plane.Stride) + (x * size))..];
                switch (size)
                {
                    case 8:
                        JpegIdct.Islow8x8Bits12(block, multipliers, output, plane.Stride);
                        break;
                    case 4:
                        JpegIdct.Islow4x4Bits12(block, multipliers, output, plane.Stride);
                        break;
                    case 2:
                        JpegIdct.Islow2x2Bits12(block, multipliers, output, plane.Stride);
                        break;
                    default:
                        JpegIdct.Islow1x1Bits12(block, multipliers, output, plane.Stride);
                        break;
                }
            }
        }
    }

    private void EmitBand(int band, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        JpegTestHooks.OnMcuRow?.Invoke("output");
        int top = band * _bandHeight;
        int count = Math.Min(_bandHeight, _height - top);
        Span<byte> rows = _direct.IsEmpty ? _band : _direct.Span[(top * _rowBytes)..];
        for (int i = 0; i < count; i++)
        {
            Span<byte> output = rows.Slice(i * _rowBytes, _rowBytes);
            if (_wide)
                ConvertWide(MemoryMarshal.Cast<byte, ushort>(output), top + i);
            else
                Convert(output, top + i);
        }
        if (_direct.IsEmpty)
            _sink.WriteRows(0, top, count, _band.AsSpan(0, count * _rowBytes), _rowBytes);
    }

    // color_convert for one 8-bit output row: grayscale and RGB and CMYK copied, YCbCr and YCCK converted.
    private void Convert(Span<byte> output, int y)
    {
        int width = _width;
        switch (_colorSpace)
        {
            case JpegColorSpace.YCbCr:
                JpegColor.YCbCrToRgb(Row(0), Row(1), Row(2), output, width, _layout);
                return;
            case JpegColorSpace.Ycck:
                JpegColor.YcckToCmyk(Row(0), Row(1), Row(2), Row(3), output, width);
                return;
            case JpegColorSpace.Gray:
                Row(0).CopyTo(output);
                return;
            default:
                int channels = _planes.Length;
                for (int c = 0; c < channels; c++)
                {
                    ReadOnlySpan<byte> row = Row(c);
                    for (int x = 0; x < width; x++)
                        output[(x * channels) + c] = row[x];
                }
                return;
        }

        ReadOnlySpan<byte> Row(int c) => Upsample(_planes[c], y)[..width];
    }

    // The same at 12 bits, then every sample widened to 16.
    private void ConvertWide(Span<ushort> output, int y)
    {
        int width = _width;
        int bits = _frame.Precision;
        switch (_colorSpace)
        {
            case JpegColorSpace.YCbCr:
                JpegColor.YCbCrToRgb(Row(0), Row(1), Row(2), output, width, RgbLayout.Rgb, bits);
                break;
            case JpegColorSpace.Ycck:
                JpegColor.YcckToCmyk(Row(0), Row(1), Row(2), Row(3), output, width, bits);
                break;
            case JpegColorSpace.Gray:
                Row(0).CopyTo(output);
                break;
            default:
                int channels = _planes.Length;
                for (int c = 0; c < channels; c++)
                {
                    ReadOnlySpan<ushort> row = Row(c);
                    for (int x = 0; x < width; x++)
                        output[(x * channels) + c] = row[x];
                }
                break;
        }
        if (_widen is not null)
            for (int i = 0; i < output.Length; i++)
                output[i] = _widen[output[i]];

        ReadOnlySpan<ushort> Row(int c) => UpsampleWide(_planes[c], y)[..width];
    }

    // One output row of a component, at least the image's width.
    private ReadOnlySpan<byte> Upsample(Plane plane, int y)
    {
        int width = plane.Width;
        Span<byte> output = plane.Upsampled;
        switch (plane.Method)
        {
            case Upsampling.None:
                return SampleRow(plane.Samples, plane.Above, plane, y);
            case Upsampling.H2V1Fancy:
                JpegResample.UpsampleH2V1Fancy(SampleRow(plane.Samples, plane.Above, plane, y)[..width], width, output);
                return output;
            case Upsampling.H1V2Fancy:
            case Upsampling.H2V2Fancy:
            {
                int row = y / 2;
                bool lower = (y & 1) == 1;
                int neighbour = Math.Clamp(lower ? row + 1 : row - 1, 0, plane.Height - 1);
                ReadOnlySpan<byte> nearer = SampleRow(plane.Samples, plane.Above, plane, row)[..width];
                ReadOnlySpan<byte> further = SampleRow(plane.Samples, plane.Above, plane, neighbour)[..width];
                if (plane.Method == Upsampling.H1V2Fancy)
                    JpegResample.UpsampleH1V2Fancy(nearer, further, width, lower, output);
                else
                    JpegResample.UpsampleH2V2Fancy(nearer, further, width, output);
                return output;
            }
            default:
                JpegResample.UpsampleBox(
                    SampleRow(plane.Samples, plane.Above, plane, y / plane.VExpand)[..width],
                    width,
                    plane.HExpand,
                    output
                );
                return output;
        }
    }

    // Upsample over a 12-bit frame's samples.
    private ReadOnlySpan<ushort> UpsampleWide(Plane plane, int y)
    {
        int width = plane.Width;
        int bits = _frame.Precision;
        Span<ushort> output = plane.Wide;
        switch (plane.Method)
        {
            case Upsampling.None:
                return SampleRow(plane.WideSamples, plane.WideAbove, plane, y);
            case Upsampling.H2V1Fancy:
                JpegResample.UpsampleH2V1Fancy(
                    SampleRow(plane.WideSamples, plane.WideAbove, plane, y)[..width],
                    width,
                    output,
                    bits
                );
                return output;
            case Upsampling.H1V2Fancy:
            case Upsampling.H2V2Fancy:
            {
                int row = y / 2;
                bool lower = (y & 1) == 1;
                int neighbour = Math.Clamp(lower ? row + 1 : row - 1, 0, plane.Height - 1);
                ReadOnlySpan<ushort> nearer = SampleRow(plane.WideSamples, plane.WideAbove, plane, row)[..width];
                ReadOnlySpan<ushort> further = SampleRow(plane.WideSamples, plane.WideAbove, plane, neighbour)[..width];
                if (plane.Method == Upsampling.H1V2Fancy)
                    JpegResample.UpsampleH1V2Fancy(nearer, further, width, lower, output, bits);
                else
                    JpegResample.UpsampleH2V2Fancy(nearer, further, width, output, bits);
                return output;
            }
            default:
                JpegResample.UpsampleBox(
                    SampleRow(plane.WideSamples, plane.WideAbove, plane, y / plane.VExpand)[..width],
                    width,
                    plane.HExpand,
                    output,
                    bits
                );
                return output;
        }
    }

    // A sample row of the two MCU rows held, or the row just above them.
    private ReadOnlySpan<T> SampleRow<T>(T[] samples, T[] above, Plane plane, int row)
    {
        int mcuRow = row / plane.RowsPerMcu;
        int within = row - (mcuRow * plane.RowsPerMcu);
        int latest = _nextRow - 1;
        if (mcuRow == latest || mcuRow == latest - 1)
            return samples.AsSpan((((mcuRow & 1) * plane.RowsPerMcu) + within) * plane.Stride, plane.Stride);
        if (mcuRow == latest - 2 && within == plane.RowsPerMcu - 1)
            return above;
        throw new InvalidOperationException($"Sample row {row} is not held.");
    }

    private static long DivRoundUp(long value, long divisor) => (value + divisor - 1) / divisor;
}
