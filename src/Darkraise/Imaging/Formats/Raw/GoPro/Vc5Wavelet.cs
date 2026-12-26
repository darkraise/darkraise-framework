// Origin: https://github.com/gopro/gpr (source/lib/vc5_decoder/inverse.c, wavelet.c)
// Version: commit 446c736a38fb14f51343605c0780d347dc602f89, ported to C#.
// Licence: MIT, Copyright 2018 GoPro, Inc. (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Formats.Raw.GoPro;

/// <summary>
/// The inverse of one spatial wavelet: from a lowpass band and three highpass bands it gives rows twice as wide, and twice as
/// many. It holds three rows of its bands, never a band.
/// </summary>
internal sealed class Vc5Wavelet : Vc5Rows
{
    /// <summary>The fewest rows and columns of a band: the filters of the borders use three.</summary>
    public const int LeastSide = 3;

    // Three rows of each of the bands that the vertical filter runs over, one of each of the two others, the vertical
    // filter's four results, and an output row of two bands' width.
    private const int RowsHeld = 3 + 3 + 1 + 1 + 4 + 2;

    private readonly Vc5Rows _low;
    private readonly Vc5Rows _lowHigh;
    private readonly Vc5Rows _highLow;
    private readonly Vc5Rows _highHigh;
    private readonly int _width;
    private readonly int _height;
    private readonly bool _isPrescaled;
    private byte[]? _buffer;
    private int _row;
    private bool _holdsOdd;

    /// <param name="low">The lowpass band. The wavelet disposes it, and the others.</param>
    /// <param name="lowHigh">The band that is highpass across and lowpass down.</param>
    /// <param name="highLow">The band that is lowpass across and highpass down.</param>
    /// <param name="highHigh">The band that is highpass both ways.</param>
    /// <param name="width">The bands' width, at least <see cref="LeastSide"/>.</param>
    /// <param name="height">The bands' height, likewise.</param>
    /// <param name="isPrescaled">Whether the encoder scaled the wavelet's input down.</param>
    public Vc5Wavelet(Vc5Rows low, Vc5Rows lowHigh, Vc5Rows highLow, Vc5Rows highHigh, int width, int height, bool isPrescaled)
    {
        _low = low;
        _lowHigh = lowHigh;
        _highLow = highLow;
        _highHigh = highHigh;
        _width = width;
        _height = height;
        _isPrescaled = isPrescaled;
        _buffer = CodecBuffers.Rent(BufferBytes(width));
    }

    /// <summary>What a wavelet of so wide bands rents.</summary>
    public static int BufferBytes(int width) => RowsHeld * width * sizeof(short);

    /// <summary>Writes the next output row, of twice the bands' width or one column less.</summary>
    public override void Read(Span<short> row)
    {
        if (_holdsOdd)
        {
            Held(12)[..row.Length].CopyTo(row);
            _holdsOdd = false;
            return;
        }

        LoadBands();
        Span<short> evenLow = Held(8);
        Span<short> oddLow = Held(9);
        Span<short> evenHigh = Held(10);
        Span<short> oddHigh = Held(11);
        Combine(0, Held(6), evenLow, oddLow);
        Combine(3, Held(7), evenHigh, oddHigh);
        _row++;

        Span<short> odd = Held(12);
        if (_isPrescaled)
        {
            Vc5Filter.WidenPrescaled(evenLow, evenHigh, row);
            Vc5Filter.WidenPrescaled(oddLow, oddHigh, odd[..row.Length]);
        }
        else
        {
            Vc5Filter.Widen(evenLow, evenHigh, row);
            Vc5Filter.Widen(oddLow, oddHigh, odd[..row.Length]);
        }

        _holdsOdd = true;
    }

    public override void Dispose()
    {
        _low.Dispose();
        _lowHigh.Dispose();
        _highLow.Dispose();
        _highHigh.Dispose();
        if (_buffer is null)
            return;

        CodecBuffers.Return(_buffer);
        _buffer = null;
    }

    // The three rows around the current one, or at a border the three nearest to it.
    private void LoadBands()
    {
        if (_row == 0)
        {
            for (int i = 0; i < 3; i++)
                Load(i);
        }
        else if (_row > 1 && _row < _height - 1)
        {
            Load((_row + 1) % 3);
        }

        _highLow.Read(Held(6)[.._width]);
        _highHigh.Read(Held(7)[.._width]);
    }

    private void Load(int slot)
    {
        _low.Read(Held(slot)[.._width]);
        _lowHigh.Read(Held(3 + slot)[.._width]);
    }

    private void Combine(int first, ReadOnlySpan<short> high, Span<short> even, Span<short> odd)
    {
        int middle = Math.Clamp(_row, 1, _height - 2);
        ReadOnlySpan<short> above = Held(first + (middle - 1) % 3);
        ReadOnlySpan<short> center = Held(first + middle % 3);
        ReadOnlySpan<short> below = Held(first + (middle + 1) % 3);
        if (_row == 0)
            Vc5Filter.First(above, center, below, high, even, odd);
        else if (_row == _height - 1)
            Vc5Filter.Last(above, center, below, high, even, odd);
        else
            Vc5Filter.Middle(above, center, below, high, even, odd);
    }

    // Row 12 is the output row, which is as long as two.
    private Span<short> Held(int row) =>
        MemoryMarshal
            .Cast<byte, short>(_buffer.AsSpan(0, BufferBytes(_width)))
            .Slice(row * _width, row == 12 ? 2 * _width : _width);
}
