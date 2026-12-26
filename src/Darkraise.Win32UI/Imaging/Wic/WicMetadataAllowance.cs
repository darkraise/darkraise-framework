using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Win32UI.Imaging;

// What one read of a frame may allocate for its profile and metadata blocks together. Their sizes come from the file.
internal sealed class WicMetadataAllowance(DecodeLimits limits)
{
    private long _left = limits.MaxMetadataBytes;

    public byte[] Allocate(ulong bytes, string what)
    {
        if (bytes > (ulong)Math.Clamp(_left, 0, Array.MaxLength))
        {
            throw new ImageLimitExceededException(
                $"The image's {what} is {bytes} bytes; {_left} are left of the metadata limit of {limits.MaxMetadataBytes} bytes."
            );
        }
        _left -= (long)bytes;
        return new byte[bytes];
    }
}
