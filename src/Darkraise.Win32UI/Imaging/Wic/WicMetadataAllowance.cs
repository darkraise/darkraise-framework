using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Win32UI.Imaging;

// What one read of a frame may allocate for its profile and metadata blocks together. Their sizes come from the file.
internal sealed class WicMetadataAllowance(DecodeLimits limits)
{
    public long Left { get; private set; } = Math.Max(0, limits.MaxMetadataBytes);

    public byte[] Allocate(ulong bytes, string what)
    {
        if (bytes > (ulong)Math.Min(Left, Array.MaxLength))
        {
            throw new ImageLimitExceededException(
                $"The image's {what} is {bytes} bytes; {Left} are left of the metadata limit of {limits.MaxMetadataBytes} bytes."
            );
        }
        Left -= (long)bytes;
        return new byte[bytes];
    }

    // The bytes of a block that was written within what is left.
    public byte[] Take(ReadOnlySpan<byte> block)
    {
        Left -= block.Length;
        return block.ToArray();
    }

    public ImageLimitExceededException Exceeded(string what) =>
        new($"The image's {what} passes the {Left} bytes left of the metadata limit of {limits.MaxMetadataBytes} bytes.");
}
