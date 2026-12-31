namespace Darkraise.Video.H264.Encoding;

/// <summary>What the levels of H.264 allow (ITU-T H.264, tables A-1 and A-6 and A.3.3).</summary>
/// <param name="Number">Ten times the level.</param>
/// <param name="Rate">How many macroblocks a second has.</param>
/// <param name="Size">How many a picture has.</param>
/// <param name="Held">How many the pictures have that a player keeps.</param>
/// <param name="Bits">How many thousand bits a second has; the High profile may have a quarter more.</param>
/// <param name="Down">How many pixels vectors lead up or down.</param>
internal readonly record struct H264Level(int Number, int Rate, int Size, int Held, int Bits, int Down)
{
    private static readonly H264Level[] s_all =
    [
        new(10, 1485, 99, 396, 64, 64),
        new(11, 3000, 396, 900, 192, 128),
        new(12, 6000, 396, 2376, 384, 128),
        new(13, 11880, 396, 2376, 768, 128),
        new(20, 11880, 396, 2376, 2000, 128),
        new(21, 19800, 792, 4752, 4000, 256),
        new(22, 20250, 1620, 8100, 4000, 256),
        new(30, 40500, 1620, 8100, 10_000, 256),
        new(31, 108_000, 3600, 18_000, 14_000, 512),
        new(32, 216_000, 5120, 20_480, 20_000, 512),
        new(40, 245_760, 8192, 32_768, 20_000, 512),
        new(41, 245_760, 8192, 32_768, 50_000, 512),
        new(42, 522_240, 8704, 34_816, 50_000, 512),
        new(50, 589_824, 22_080, 110_400, 135_000, 512),
        new(51, 983_040, 36_864, 184_320, 240_000, 512),
        new(52, 2_073_600, 36_864, 184_320, 240_000, 512),
        new(60, 4_177_920, 139_264, 696_320, 240_000, 8192),
        new(61, 8_355_840, 139_264, 696_320, 480_000, 8192),
        new(62, 16_711_680, 139_264, 696_320, 800_000, 8192),
    ];

    /// <summary>Finds the lowest level for a video, or null when its pictures are too large for all.</summary>
    /// <param name="columns">How many macroblocks a row has.</param>
    /// <param name="rows">How many rows there are.</param>
    /// <param name="pictures">How many pictures a second has.</param>
    /// <param name="bits">How many bits a second has; 0 when that is not known.</param>
    internal static H264Level? Find(int columns, int rows, double pictures, double bits)
    {
        const int LeastKept = 4;
        int size = columns * rows;
        H264Level? last = null;
        foreach (H264Level level in s_all)
        {
            int side = (int)Math.Sqrt(8.0 * level.Size);
            if (size > level.Size || columns > side || rows > side || level.Held < LeastKept * size)
                continue;
            last = level;
            if (size * pictures <= level.Rate && bits <= level.Bits * 1250.0)
                return level;
        }

        return last;
    }
}
