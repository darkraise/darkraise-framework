// Origin: https://github.com/gopro/gpr (source/lib/vc5_decoder/decoder.c, dequantize.c; vc5_common/companding.c)
// Version: commit 446c736a38fb14f51343605c0780d347dc602f89, ported to C#.
// Licence: MIT, Copyright 2018 GoPro, Inc. (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.GoPro;

/// <summary>Coefficients that come row by row, from the stream or from the inverse of a wavelet. For one thread.</summary>
internal abstract class Vc5Rows : IDisposable
{
    /// <summary>Writes the next row, as wide as the band.</summary>
    public abstract void Read(Span<short> row);

    public abstract void Dispose();
}

/// <summary>The lowpass band of a component's last wavelet: numbers of one length, one after the other.</summary>
internal sealed class Vc5Lowpass(IByteSource source, Vc5Subband band, RawDecodeContext context) : Vc5Rows
{
    private readonly RawBitReader _reader = Vc5Highpass.Open(source, band, context);

    public override void Read(Span<short> row)
    {
        for (int x = 0; x < row.Length; x++)
            row[x] = (short)_reader.Bits(band.Precision);
    }

    public override void Dispose() => _reader.Dispose();
}

/// <summary>
/// A highpass band: magnitudes with their signs and runs of zeros, which go on from row to row, then the end code. The
/// coefficients come out multiplied by the band's quantizer.
/// </summary>
internal sealed class Vc5Highpass : Vc5Rows
{
    /// <summary>What a band holds beside its window of the file.</summary>
    public const int TableBytes = 2 * Magnitudes * sizeof(short);

    private const int Magnitudes = 256;

    private readonly Vc5Codebook _codebook = Vc5Codebook.Instance;
    private readonly RawBitReader _reader;

    // By twice the magnitude, plus 1 for a negative one.
    private readonly short[] _values = AllocationHook.Allocate<short>(2 * Magnitudes);
    private long _left;
    private int _zeros;

    /// <param name="source">The file.</param>
    /// <param name="band">Where the band lies.</param>
    /// <param name="coefficients">How many coefficients it holds.</param>
    /// <param name="context">The decode.</param>
    public Vc5Highpass(IByteSource source, Vc5Subband band, long coefficients, RawDecodeContext context)
    {
        for (int magnitude = 0; magnitude < Magnitudes; magnitude++)
        {
            int value = band.Quantization * Expand(magnitude);
            _values[2 * magnitude] = (short)Math.Min(value, short.MaxValue);
            _values[2 * magnitude + 1] = (short)Math.Max(-value, short.MinValue);
        }

        _left = coefficients;
        _reader = Open(source, band, context);
    }

    public static RawBitReader Open(IByteSource source, Vc5Subband band, RawDecodeContext context) =>
        new(source, band.Offset, band.Length, RawBitOrder.Bytes, skipZeroAfterFF: false, context);

    /// <exception cref="MalformedFileException">The band ends before or after its last coefficient.</exception>
    public override void Read(Span<short> row)
    {
        _left -= row.Length;
        int x = 0;
        while (true)
        {
            int zeros = Math.Min(_zeros, row.Length - x);
            row.Slice(x, zeros).Clear();
            _zeros -= zeros;
            x += zeros;
            if (x == row.Length)
                break;

            x = ReadUpToRun(row, x);
        }

        if (_left == 0 && (_zeros != 0 || _codebook.Next(_reader) != Vc5Codebook.End))
            throw new MalformedFileException("A VC-5 subband holds more coefficients than its size.");
    }

    public override void Dispose() => _reader.Dispose();

    private int ReadUpToRun(Span<short> row, int x)
    {
        RawBitReader reader = _reader;
        short[] values = _values;
        for (; x < row.Length; x++)
        {
            int symbol = _codebook.Next(reader);
            if (symbol < 0)
            {
                if (symbol == Vc5Codebook.End)
                    throw new MalformedFileException("A VC-5 subband ends before its last coefficient.");
                _zeros = -symbol;
                break;
            }

            row[x] = symbol == 0 ? (short)0 : values[2 * symbol + (int)reader.Bits(1)];
        }

        return x;
    }

    // The inverse of the encoder's cubic companding, which maps 0-1023 to 0-255.
    private static int Expand(int magnitude) =>
        magnitude + (int)((long)magnitude * magnitude * magnitude * 768 / (255 * 255 * 255));
}
