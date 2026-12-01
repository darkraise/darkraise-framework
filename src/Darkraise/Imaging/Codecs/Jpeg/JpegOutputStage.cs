// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdmainct.c and src/jdsample.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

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
/// When a component is upsampled vertically by the triangle filter, a band's first and last rows need the sample rows
/// above and below it, so each band is written once the next MCU row is decoded, and the last band with it. As
/// <c>jdmainct.c</c>'s context rows do, the row above the first and below the last real sample row repeat it.
/// </remarks>
internal sealed class JpegOutputStage
{
    private enum Upsampling
    {
        Full,
        H2V1Fancy,
        H1V2Fancy,
        H2V2Fancy,
        Box,
    }

    private sealed class Plane
    {
        public required JpegComponent Component { get; init; }
        public required Upsampling Method { get; init; }
        public required int HExpand { get; init; }
        public required int VExpand { get; init; }

        // downsampled_width and downsampled_height: the real samples; the IDCT fills whole blocks past them.
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required int Stride { get; init; }
        public required int RowsPerMcu { get; init; }

        // Two MCU rows of samples, by the row's parity, and the last sample row of the MCU row before them.
        public required byte[] Samples { get; init; }
        public required byte[] Above { get; init; }
        public required byte[] Upsampled { get; init; }
    }

    private readonly JpegFrame _frame;
    private readonly JpegColorSpace _colorSpace;
    private readonly IPixelSink _sink;
    private readonly Plane[] _planes;
    private readonly bool _context;
    private readonly int _bandHeight;
    private readonly int _rowBytes;
    private readonly byte[] _band;
    private int _nextRow;

    /// <summary>Plans the output of <paramref name="frame"/>.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="colorSpace">The colour space <see cref="JpegColorSpaceRules.Resolve"/> chose.</param>
    /// <param name="scale">The scale; only the full scale is supported.</param>
    /// <param name="sink">Receives the rows.</param>
    /// <exception cref="UnsupportedFormatException">A component's sampling factors do not divide the frame's largest ones.</exception>
    /// <exception cref="NotSupportedException">The frame is lossless, has a precision other than 8, has four components or is scaled.</exception>
    public JpegOutputStage(JpegFrame frame, JpegColorSpace colorSpace, JpegScalePlan scale, IPixelSink sink)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(scale);
        ArgumentNullException.ThrowIfNull(sink);
        if (frame.Lossless || frame.Precision != 8)
            throw new NotSupportedException($"JPEG output at precision {frame.Precision} is not implemented yet.");
        if (scale.Denominator != 1)
            throw new NotSupportedException("Scaled JPEG output is not implemented yet.");
        int channels = colorSpace switch
        {
            JpegColorSpace.Gray when frame.Components.Length == 1 => 1,
            JpegColorSpace.YCbCr or JpegColorSpace.Rgb when frame.Components.Length == 3 => 3,
            _ => throw new NotSupportedException(
                $"JPEG output of {frame.Components.Length} components as {colorSpace} is not implemented yet."
            ),
        };

        _frame = frame;
        _colorSpace = colorSpace;
        _sink = sink;
        _bandHeight = frame.MaxV * 8;
        _rowBytes = frame.Width * channels;
        _band = new byte[_rowBytes * _bandHeight];
        _planes = new Plane[frame.Components.Length];
        for (int i = 0; i < _planes.Length; i++)
            _planes[i] = PlanComponent(frame, frame.Components[i]);
        _context = Array.Exists(_planes, p => p.Method is Upsampling.H1V2Fancy or Upsampling.H2V2Fancy);
    }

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
            Span<byte> slot = Slot(plane, mcuRow);
            if (_context && mcuRow >= 2)
                slot.Slice((plane.RowsPerMcu - 1) * plane.Stride, plane.Stride).CopyTo(plane.Above);
            Idct(store, plane, mcuRow, slot);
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

    private static Plane PlanComponent(JpegFrame frame, JpegComponent component)
    {
        int h = component.H,
            v = component.V,
            maxH = frame.MaxH,
            maxV = frame.MaxV;
        int width = (int)DivRoundUp((long)frame.Width * h, maxH);
        int height = (int)DivRoundUp((long)frame.Height * v, maxV);

        // jinit_upsampler with do_fancy true: rows of 1 or 2 samples are box-upsampled horizontally.
        Upsampling method;
        if (h == maxH && v == maxV)
            method = Upsampling.Full;
        else if (h * 2 == maxH && v == maxV)
            method = width > 2 ? Upsampling.H2V1Fancy : Upsampling.Box;
        else if (h == maxH && v * 2 == maxV)
            method = Upsampling.H1V2Fancy;
        else if (h * 2 == maxH && v * 2 == maxV)
            method = width > 2 ? Upsampling.H2V2Fancy : Upsampling.Box;
        else if (maxH % h == 0 && maxV % v == 0)
            method = Upsampling.Box;
        else
            throw new UnsupportedFormatException(
                $"SOF{frame.Marker & 15}: component {component.Id} has sampling factors {h}x{v}, which do not divide "
                    + $"{maxH}x{maxV}."
            );

        int hExpand = maxH / h;
        int stride = component.BlocksPerLine * 8;
        int rowsPerMcu = v * 8;
        return new Plane
        {
            Component = component,
            Method = method,
            HExpand = hExpand,
            VExpand = maxV / v,
            Width = width,
            Height = height,
            Stride = stride,
            RowsPerMcu = rowsPerMcu,
            Samples = new byte[stride * rowsPerMcu * 2],
            Above = new byte[stride],
            Upsampled = method == Upsampling.Full ? [] : new byte[width * hExpand],
        };
    }

    private static Span<byte> Slot(Plane plane, int mcuRow) =>
        plane.Samples.AsSpan((mcuRow & 1) * plane.RowsPerMcu * plane.Stride, plane.RowsPerMcu * plane.Stride);

    // decompress_onepass: only the blocks inside the component's own block area are transformed.
    private static void Idct(JpegCoefficientStore store, Plane plane, int mcuRow, Span<byte> slot)
    {
        JpegComponent component = plane.Component;
        ReadOnlySpan<short> multipliers = store.Multipliers(component.Index);
        for (int y = 0; y < component.V; y++)
        {
            int blockRow = (mcuRow * component.V) + y;
            if (blockRow >= component.BlockRows)
                break;
            for (int x = 0; x < component.BlocksPerLine; x++)
                JpegIdct.Islow8x8(
                    store.StoredBlock(component.Index, blockRow, x),
                    multipliers,
                    slot[((y * 8 * plane.Stride) + (x * 8))..],
                    plane.Stride
                );
        }
    }

    private void EmitBand(int band, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        JpegTestHooks.OnMcuRow?.Invoke("output");
        int top = band * _bandHeight;
        int count = Math.Min(_bandHeight, _frame.Height - top);
        int width = _frame.Width;
        for (int i = 0; i < count; i++)
        {
            Span<byte> output = _band.AsSpan(i * _rowBytes, _rowBytes);
            int y = top + i;
            if (_colorSpace == JpegColorSpace.Gray)
            {
                Upsample(_planes[0], y)[..width].CopyTo(output);
                continue;
            }
            ReadOnlySpan<byte> c0 = Upsample(_planes[0], y)[..width];
            ReadOnlySpan<byte> c1 = Upsample(_planes[1], y)[..width];
            ReadOnlySpan<byte> c2 = Upsample(_planes[2], y)[..width];
            if (_colorSpace == JpegColorSpace.YCbCr)
            {
                JpegColor.YCbCrToRgb(c0, c1, c2, output, width, RgbLayout.Rgb);
                continue;
            }
            for (int x = 0; x < width; x++)
            {
                output[3 * x] = c0[x];
                output[(3 * x) + 1] = c1[x];
                output[(3 * x) + 2] = c2[x];
            }
        }
        _sink.WriteRows(0, top, count, _band.AsSpan(0, count * _rowBytes), _rowBytes);
    }

    // One output row of a component, at least the image's width.
    private ReadOnlySpan<byte> Upsample(Plane plane, int y)
    {
        int width = plane.Width;
        Span<byte> output = plane.Upsampled;
        switch (plane.Method)
        {
            case Upsampling.Full:
                return SampleRow(plane, y);
            case Upsampling.H2V1Fancy:
                JpegResample.UpsampleH2V1Fancy(SampleRow(plane, y)[..width], width, output);
                return output;
            case Upsampling.H1V2Fancy:
            case Upsampling.H2V2Fancy:
            {
                int row = y / 2;
                bool lower = (y & 1) == 1;
                int neighbour = Math.Clamp(lower ? row + 1 : row - 1, 0, plane.Height - 1);
                ReadOnlySpan<byte> nearer = SampleRow(plane, row)[..width];
                ReadOnlySpan<byte> further = SampleRow(plane, neighbour)[..width];
                if (plane.Method == Upsampling.H1V2Fancy)
                    JpegResample.UpsampleH1V2Fancy(nearer, further, width, lower, output);
                else
                    JpegResample.UpsampleH2V2Fancy(nearer, further, width, output);
                return output;
            }
            default:
                JpegResample.UpsampleBox(SampleRow(plane, y / plane.VExpand)[..width], width, plane.HExpand, output);
                return output;
        }
    }

    // A sample row of the two MCU rows held, or the row just above them.
    private ReadOnlySpan<byte> SampleRow(Plane plane, int row)
    {
        int mcuRow = row / plane.RowsPerMcu;
        int within = row - (mcuRow * plane.RowsPerMcu);
        int latest = _nextRow - 1;
        if (mcuRow == latest || mcuRow == latest - 1)
            return plane.Samples.AsSpan((((mcuRow & 1) * plane.RowsPerMcu) + within) * plane.Stride, plane.Stride);
        if (mcuRow == latest - 2 && within == plane.RowsPerMcu - 1)
            return plane.Above;
        throw new InvalidOperationException($"Sample row {row} is not held.");
    }

    private static long DivRoundUp(long value, long divisor) => (value + divisor - 1) / divisor;
}
