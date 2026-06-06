using Darkraise.Games.SpaceRanger.Res.Bitmaps;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

/// <summary>
/// Encoding options for GiEncoder. Type chooses which encoder path runs. Masks chooses the
/// pixel layout for layer data (Bgra32 = 32-bit, Rgb565 = 16-bit). StartX/StartY end up in
/// the image header so the consumer knows where to blit.
/// </summary>
public sealed record GiEncodingOptions(GiType Type, BitMasks Masks, int StartX = 0, int StartY = 0)
{
    public static GiEncodingOptions Default { get; } = new(GiType.Uncompressed, BitMasks.Bgra32, 0, 0);
}
