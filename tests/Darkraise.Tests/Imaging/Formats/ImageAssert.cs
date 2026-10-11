using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class PixelMismatchException(string message) : Exception(message);

/// <summary>
/// Byte-exact BGRA comparison. Reports the offending pixel and channel rather than a bare boolean,
/// because a round-trip failure is usually a channel-order or stride bug and the coordinate says which.
/// </summary>
internal static class ImageAssert
{
    public static void PixelExact(byte[] expected, byte[] actual, SizeI size)
    {
        int expectedLength = size.Width * size.Height * 4;
        if (expected.Length != expectedLength || actual.Length != expectedLength)
        {
            throw new PixelMismatchException(
                $"Length mismatch for {size.Width}x{size.Height}: expected {expectedLength} bytes, "
                    + $"got {expected.Length} and {actual.Length}."
            );
        }

        for (int i = 0; i < expectedLength; i++)
        {
            if (expected[i] != actual[i])
            {
                int pixel = i / 4;
                throw new PixelMismatchException(
                    $"Pixel ({pixel % size.Width},{pixel / size.Width}) channel {i % 4}: "
                        + $"expected {expected[i]}, got {actual[i]}."
                );
            }
        }
    }
}
