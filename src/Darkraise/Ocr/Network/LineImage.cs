namespace Darkraise.Ocr.Network;

/// <summary>A grey picture, a byte for each pixel and row after row.</summary>
internal sealed record LineImage(int Width, int Height, byte[] Pixels)
{
    internal LineImage(int width, int height)
        : this(width, height, new byte[checked(width * height)]) { }

    internal ReadOnlySpan<byte> Row(int y) => Pixels.AsSpan(y * Width, Width);

    internal Span<byte> WritableRow(int y) => Pixels.AsSpan(y * Width, Width);

    internal LineImage Invert() => new(Width, Height, Array.ConvertAll(Pixels, pixel => (byte)~pixel));
}
