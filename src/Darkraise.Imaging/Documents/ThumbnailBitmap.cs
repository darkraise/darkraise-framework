namespace Darkraise.Imaging.Documents;

public sealed class ThumbnailBitmap
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required ReadOnlyMemory<byte> Bgra { get; init; } // straight alpha
    public required bool HasContent { get; init; }

    public static ThumbnailBitmap Glyph { get; } =
        new()
        {
            Width = 0,
            Height = 0,
            Bgra = ReadOnlyMemory<byte>.Empty,
            HasContent = false,
        };
}
