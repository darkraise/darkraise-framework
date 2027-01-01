namespace Darkraise.Imaging.Effects;

/// <summary>Coverage from 0 to 65535 over a rectangle of pixels.</summary>
internal sealed class CoverField(int width, int height)
{
    private readonly ushort[] _samples = new ushort[width * height];

    public int Width { get; } = width;
    public int Height { get; } = height;

    public ushort this[int x, int y] => _samples[(y * Width) + x];

    public Span<ushort> Row(int x, int y, int count) => _samples.AsSpan((y * Width) + x, count);
}
