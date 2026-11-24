using System.Text;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Gif;

public enum GifLoop
{
    Forever,
    Once,
}

/// <summary>
/// Writes a GIF89a frame by frame from straight BGRA8. Every frame is full-canvas with its own palette and
/// disposal 2 (restore to background), so a transparent pixel never shows the previous frame through it.
/// Disposing never writes the trailer and never closes the stream: call <see cref="Finish"/>.
/// </summary>
public sealed class GifAnimationWriter : IDisposable
{
    private readonly Stream _output;
    private readonly SizeI _size;
    private readonly bool _dither;
    private int _frames;
    private bool _finished;
    private bool _disposed;

    public GifAnimationWriter(Stream output, SizeI size, GifLoop loop, bool dither)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (size.Width is < 1 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(size), size, "A GIF side must be 1 to 65,535 pixels.");
        if (size.Height is < 1 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(size), size, "A GIF side must be 1 to 65,535 pixels.");
        _output = output;
        _size = size;
        _dither = dither;

        _output.Write("GIF89a"u8);
        WriteU16(size.Width);
        WriteU16(size.Height);
        // No global table; the 0x70 marks 8-bit source colour depth.
        _output.Write([0x70, 0, 0]);
        if (loop == GifLoop.Forever)
        {
            _output.Write([0x21, 0xFF, 11]);
            _output.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            _output.Write([3, 1, 0, 0, 0]);
        }
    }

    public void AddFrame(ReadOnlySpan<byte> bgraStraight, int delayCentiseconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished)
            throw new InvalidOperationException("The GIF is already finished.");
        if (bgraStraight.Length != _size.Width * _size.Height * 4)
            throw new ArgumentException($"Expected {_size.Width * _size.Height * 4} bytes of BGRA.", nameof(bgraStraight));
        ArgumentOutOfRangeException.ThrowIfNegative(delayCentiseconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(delayCentiseconds, ushort.MaxValue);

        GifIndexed frame = GifQuantizer.Quantize(bgraStraight, _size, _dither);
        bool transparent = frame.TransparentIndex >= 0;
        _output.Write([0x21, 0xF9, 4, (byte)(transparent ? 0x09 : 0x08)]);
        WriteU16(delayCentiseconds);
        _output.Write([(byte)(transparent ? frame.TransparentIndex : 0), 0]);

        int entries = frame.PaletteRgb.Length / 3;
        int bits = 1;
        while ((1 << bits) < entries)
            bits++;
        _output.WriteByte(0x2C);
        WriteU16(0);
        WriteU16(0);
        WriteU16(_size.Width);
        WriteU16(_size.Height);
        _output.WriteByte((byte)(0x80 | (bits - 1)));
        var table = new byte[(1 << bits) * 3];
        frame.PaletteRgb.CopyTo(table, 0);
        _output.Write(table);

        int minCodeSize = Math.Max(2, bits);
        _output.WriteByte((byte)minCodeSize);
        GifLzw.Encode(frame.Indices, minCodeSize, _output);
        _frames++;
    }

    public void Finish()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished)
            throw new InvalidOperationException("The GIF is already finished.");
        if (_frames == 0)
            throw new InvalidOperationException("A GIF needs at least one frame.");
        _output.WriteByte(0x3B);
        _finished = true;
    }

    public void Dispose() => _disposed = true;

    private void WriteU16(int value)
    {
        _output.WriteByte((byte)value);
        _output.WriteByte((byte)(value >> 8));
    }
}
