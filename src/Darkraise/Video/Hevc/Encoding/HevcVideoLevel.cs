namespace Darkraise.Video.Hevc.Encoding;

/// <summary>What the levels of HEVC allow (ITU-T H.265, tables A.8 and A.9).</summary>
/// <param name="Number">Thirty times the level.</param>
/// <param name="Size">How many pixels a picture has.</param>
/// <param name="Rate">How many pixels a second has.</param>
/// <param name="Bits">How many thousand bits a second has in the Main tier.</param>
/// <param name="HighBits">How many it has in the High tier; 0 where there is none.</param>
internal readonly record struct HevcVideoLevel(int Number, int Size, long Rate, int Bits, int HighBits)
{
    private static readonly HevcVideoLevel[] s_all =
    [
        new(30, 36_864, 552_960, 128, 0),
        new(60, 122_880, 3_686_400, 1500, 0),
        new(63, 245_760, 7_372_800, 3000, 0),
        new(90, 552_960, 16_588_800, 6000, 0),
        new(93, 983_040, 33_177_600, 10_000, 0),
        new(120, 2_228_224, 66_846_720, 12_000, 30_000),
        new(123, 2_228_224, 133_693_440, 20_000, 50_000),
        new(150, 8_912_896, 267_386_880, 25_000, 100_000),
        new(153, 8_912_896, 534_773_760, 40_000, 160_000),
        new(156, 8_912_896, 1_069_547_520, 60_000, 240_000),
        new(180, 35_651_584, 1_069_547_520, 60_000, 240_000),
        new(183, 35_651_584, 2_139_095_040, 120_000, 480_000),
        new(186, 35_651_584, 4_278_190_080, 240_000, 800_000),
    ];

    /// <summary>Finds the lowest level for a video, or null when its pictures are too large for all.</summary>
    /// <param name="width">How wide its pictures are, in whole blocks.</param>
    /// <param name="height">How high they are.</param>
    /// <param name="pictures">How many a second has.</param>
    /// <param name="bits">How many bits a second has; 0 when that is not known.</param>
    /// <param name="isHigh">Whether it takes the High tier.</param>
    internal static HevcVideoLevel? Find(int width, int height, double pictures, double bits, out bool isHigh)
    {
        long size = (long)width * height,
            side = Math.Max(width, height);
        HevcVideoLevel? last = null;
        isHigh = false;
        foreach (HevcVideoLevel level in s_all)
        {
            if (size > level.Size || side * side > 8L * level.Size)
                continue;
            last = level;
            isHigh = bits > level.Bits * 1000.0 && level.HighBits > 0;
            if (size * pictures <= level.Rate && bits <= Math.Max(level.Bits, level.HighBits) * 1000.0)
                return level;
        }

        return last;
    }

    /// <summary>How many pictures of a size a player holds, with the one that it decodes (A.4.2).</summary>
    internal int HeldOf(int width, int height)
    {
        const int Least = 6;
        long size = (long)width * height;
        return size <= Size >> 2 ? 16
            : size <= Size >> 1 ? 2 * Least
            : size <= 3L * Size >> 2 ? 4 * Least / 3
            : Least;
    }
}
