using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>The size and the samples of the raw picture, all of a form the decoder takes.</summary>
/// <param name="Width">The width of the stored picture.</param>
/// <param name="Height">The height of the stored picture.</param>
/// <param name="Channels">1, or 3 for a linear picture of red, green and blue.</param>
/// <param name="Bits">The stored depth: 8-32 for integers, 16, 24 or 32 for floats.</param>
/// <param name="IsFloat">Whether the samples are floating-point.</param>
/// <param name="IsMosaic">Whether the samples lie under a colour filter array.</param>
internal readonly record struct DngPicture(int Width, int Height, int Channels, int Bits, bool IsFloat, bool IsMosaic)
{
    internal const long ColorFilterArray = 32803;
    internal const long LinearRaw = 34892;

    /// <summary>
    /// Whether the frame holds floats: for floats, and for integers over 16 bits, whose white level may be far below the
    /// depth's largest number.
    /// </summary>
    public bool FrameIsFloat => IsFloat || Bits > 16;

    /// <summary>The bytes of the frame that holds the samples: 16 bits for an integer of up to 16, 32 for any other sample.</summary>
    public Int128 FrameBytes => (Int128)Width * Height * Channels * (FrameIsFloat ? sizeof(float) : sizeof(ushort));

    /// <summary>Whether the samples are colours rather than grey.</summary>
    public bool HasColor => IsMosaic || Channels == 3;

    /// <exception cref="UnsupportedFormatException">The samples are of a form the decoder does not take.</exception>
    /// <exception cref="LimitExceededException">The picture passes a limit.</exception>
    public static DngPicture Read(DngDirectory raw, DecodeLimits limits)
    {
        long width = raw.Integer(DngTags.ImageWidth) ?? 0;
        long height = raw.Integer(DngTags.ImageLength) ?? 0;
        if (width < 1 || height < 1)
            throw new MalformedFileException($"The raw picture is {width}x{height} pixels.");
        if (width > int.MaxValue || height > int.MaxValue)
        {
            throw new LimitExceededException(
                $"The raw picture is {width}x{height} pixels; the limit is {limits.MaxWidth}x{limits.MaxHeight}."
            );
        }

        limits.CheckImage((int)width, (int)height);

        bool mosaic = raw.Integer(DngTags.Photometric) == ColorFilterArray;
        long channels = raw.Integer(DngTags.SamplesPerPixel) ?? 1;
        if (channels != 1 && (mosaic || channels != 3))
        {
            throw new UnsupportedFormatException(
                $"A {(mosaic ? "colour filter array" : "linear raw picture")} of {channels} samples a pixel is not supported."
            );
        }

        long planar = raw.Integer(DngTags.PlanarConfiguration) ?? 1;
        if (planar != 1 && channels != 1)
            throw new UnsupportedFormatException($"PlanarConfiguration {planar} is not supported.");

        long bits = Uniform(raw, DngTags.BitsPerSample, channels);
        long format = Uniform(raw, DngTags.SampleFormat, channels);
        bool supported = format switch
        {
            1 => bits is >= 8 and <= 32,
            3 => bits is 16 or 24 or 32,
            _ => false,
        };
        if (!supported)
            throw new UnsupportedFormatException($"Raw samples of {bits} bits and SampleFormat {format} are not supported.");

        return new DngPicture((int)width, (int)height, (int)channels, (int)bits, format == 3, mosaic);
    }

    // One value stands for every channel, as it does when a writer states it once; TIFF's default is 1.
    private static long Uniform(DngDirectory raw, ushort tag, long channels)
    {
        long[] values = raw.Integers(tag, channels);
        if (values.Length == 0)
            return 1;

        return values.AsSpan().ContainsAnyExcept(values[0])
            ? throw new UnsupportedFormatException($"The channels differ in tag {tag}: {string.Join(", ", values)}.")
            : values[0];
    }
}
