using System.Buffers.Binary;
using System.Globalization;

namespace Darkraise.Imaging.Testing;

// A PFM reference: raw little-endian float rows, top-down, channels interleaved, no header.
public static class FloatRowsFile
{
    public static float[] Read(string path, int width, int height, int channels)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        long expected = (long)width * height * channels * sizeof(float);
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length != expected)
            throw new InvalidDataException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{path} holds {bytes.Length} bytes, not the {expected} of {width}x{height}x{channels} floats"
                )
            );
        var samples = new float[bytes.Length / sizeof(float)];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * sizeof(float)));
        return samples;
    }
}
