namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// Table A.8 of ITU-T H.265: the smallest level whose picture size limits hold a coded picture. The size is all it covers,
// as in the files libheif writes with x265: the slice of a noisy picture at a low QP can have more bits than the level's
// coded picture buffer, 350,000 at level 1. The largest pictures can pass the buffer of every level's Main tier.
internal static class HevcLevels
{
    internal const int MaxSamples = 35_651_584;

    // The largest side of level 6.2: the largest multiple of eight not above the square root of 8 * MaxSamples.
    internal const int MaxSide = 16_888;

    // general_level_idc, thirty times the level. width and height are pic_width_in_luma_samples and
    // pic_height_in_luma_samples: the picture's, each rounded up to a multiple of eight.
    internal static int For(int width, int height)
    {
        ReadOnlySpan<int> samples = [36_864, 122_880, 245_760, 552_960, 983_040, 2_228_224, 8_912_896, MaxSamples];
        ReadOnlySpan<byte> levels = [30, 60, 63, 90, 93, 120, 150, 180];
        long side = Math.Max(width, height);
        for (int i = 0; i < samples.Length; i++)
        {
            if ((long)width * height <= samples[i] && side * side <= 8L * samples[i])
                return levels[i];
        }

        throw new ArgumentException($"No HEVC level holds a picture of {width}x{height} samples.");
    }
}
