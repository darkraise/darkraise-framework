using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.WebP;

/// <summary>
/// Encodes one still WebP image. The host supplies it (the framework carries no WebP bitstream encoder).
/// </summary>
public interface IWebPEncoder
{
    /// <summary>
    /// Encodes <paramref name="bgraStraight"/>, straight (non-premultiplied) BGRA8 of exactly
    /// <paramref name="size"/>, top-down with stride <c>Width * 4</c>, and returns a complete still
    /// <c>.webp</c> file. Throws when encoding fails.
    /// </summary>
    byte[] Encode(ReadOnlySpan<byte> bgraStraight, SizeI size, bool lossless, int quality);
}
