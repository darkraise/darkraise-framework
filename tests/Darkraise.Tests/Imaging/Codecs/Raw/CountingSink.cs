using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

// Counts the rows of a picture, which is not held, and tells whether the pixels of a raw one differ.
internal sealed class CountingSink : IPixelSink
{
    private ulong? _first;

    public SizeI Size { get; private set; }

    public int Rows { get; private set; }

    public bool IsVaried { get; private set; }

    private bool _isRawPicture;

    public void Begin(ImageHeader header) => (Size, _isRawPicture) = (header.Size, header.Format == PixelFormat.Bgra16);

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        Assert.Equal(Rows, y);
        Rows += rowCount;
        if (!_isRawPicture)
            return;
        ReadOnlySpan<ulong> pixels = MemoryMarshal.Cast<byte, ulong>(rows[..(Size.Width * sizeof(ulong))]);
        _first ??= pixels[0];
        IsVaried |= pixels.ContainsAnyExcept(_first.Value);
    }
}
