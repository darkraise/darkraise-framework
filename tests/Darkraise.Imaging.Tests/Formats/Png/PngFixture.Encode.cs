namespace Darkraise.Imaging.Tests.Formats.Png;

// A reference PNG encoder for every colour type, bit depth and interlace mode, written from the PNG
// specification. It shares nothing with the engine's filters or its Adam7 table, so the decoder is never
// tested against its own arithmetic.
internal static partial class PngFixture
{
    private static readonly (int X0, int Y0, int Dx, int Dy)[] InterlacePasses =
    [
        (0, 0, 8, 8),
        (4, 0, 8, 8),
        (0, 4, 4, 8),
        (2, 0, 4, 4),
        (0, 2, 2, 4),
        (1, 0, 2, 2),
        (0, 1, 1, 2),
    ];

    private static readonly (int X0, int Y0, int Dx, int Dy)[] OnePass = [(0, 0, 1, 1)];

    public static int Channels(int colorType) =>
        colorType switch
        {
            0 or 3 => 1,
            4 => 2,
            2 => 3,
            _ => 4,
        };

    // samples holds one int per channel sample, row-major, in PNG channel order (grey; grey, alpha; R, G, B;
    // R, G, B, A; or a palette index). filter null cycles the five filter types row by row.
    public static byte[] Encode(
        int width,
        int height,
        int depth,
        int colorType,
        bool interlaced,
        int[] samples,
        int? filter = null,
        byte[]? palette = null,
        byte[]? transparency = null,
        IEnumerable<byte[]>? extra = null,
        int idatChunks = 1
    )
    {
        byte[] compressed = Zlib(Scanlines(width, height, depth, colorType, interlaced, samples, filter));
        var chunks = new List<byte[]> { Ihdr(width, height, depth, colorType, interlaced) };
        if (extra is not null)
            chunks.AddRange(extra);
        if (palette is not null)
            chunks.Add(Chunk("PLTE", palette));
        if (transparency is not null)
            chunks.Add(Chunk("tRNS", transparency));
        int perChunk = (compressed.Length + idatChunks - 1) / idatChunks;
        for (int offset = 0; offset < compressed.Length; offset += perChunk)
            chunks.Add(Chunk("IDAT", compressed[offset..Math.Min(compressed.Length, offset + perChunk)]));
        chunks.Add(Iend());
        return File([.. chunks]);
    }

    // The filtered scanlines before compression, for tests that damage the stream themselves.
    public static byte[] Scanlines(
        int width,
        int height,
        int depth,
        int colorType,
        bool interlaced,
        int[] samples,
        int? filter = null
    )
    {
        int channels = Channels(colorType);
        int unit = Math.Max(1, channels * depth / 8);
        using var raw = new MemoryStream();
        int rowIndex = 0;
        foreach (var (x0, y0, dx, dy) in interlaced ? InterlacePasses : OnePass)
        {
            int passWidth = width > x0 ? (width - x0 + dx - 1) / dx : 0;
            int passHeight = height > y0 ? (height - y0 + dy - 1) / dy : 0;
            if (passWidth == 0 || passHeight == 0)
                continue;
            int rowBytes = ((passWidth * channels * depth) + 7) / 8;
            var previous = new byte[rowBytes];
            for (int py = 0; py < passHeight; py++)
            {
                var packed = new byte[rowBytes];
                for (int px = 0; px < passWidth; px++)
                for (int c = 0; c < channels; c++)
                {
                    int value = samples[((((y0 + (py * dy)) * width) + x0 + (px * dx)) * channels) + c];
                    int index = (px * channels) + c;
                    if (depth == 16)
                    {
                        packed[index * 2] = (byte)(value >> 8);
                        packed[(index * 2) + 1] = (byte)value;
                    }
                    else if (depth == 8)
                    {
                        packed[index] = (byte)value;
                    }
                    else
                    {
                        int bit = index * depth;
                        packed[bit / 8] |= (byte)(value << (8 - depth - (bit % 8)));
                    }
                }

                int type = filter ?? (rowIndex % 5);
                raw.WriteByte((byte)type);
                for (int i = 0; i < rowBytes; i++)
                {
                    int left = i >= unit ? packed[i - unit] : 0;
                    int up = previous[i];
                    int upLeft = i >= unit ? previous[i - unit] : 0;
                    int predicted = type switch
                    {
                        0 => 0,
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        _ => ReferencePaeth(left, up, upLeft),
                    };
                    raw.WriteByte((byte)(packed[i] - predicted));
                }
                previous = packed;
                rowIndex++;
            }
        }
        return raw.ToArray();
    }

    private static int ReferencePaeth(int left, int up, int upLeft)
    {
        int estimate = left + up - upLeft;
        int toLeft = Math.Abs(estimate - left);
        int toUp = Math.Abs(estimate - up);
        int toUpLeft = Math.Abs(estimate - upLeft);
        if (toLeft <= toUp && toLeft <= toUpLeft)
            return left;
        return toUp <= toUpLeft ? up : upLeft;
    }

    // Deterministic samples that use the whole range of the bit depth and differ per channel.
    public static int[] Samples(int width, int height, int depth, int colorType)
    {
        int channels = Channels(colorType);
        var samples = new int[width * height * channels];
        int range = 1 << depth;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        for (int c = 0; c < channels; c++)
            samples[(((y * width) + x) * channels) + c] = ((x * 7919) + (y * 104729) + (c * 15485) + 7) % range;
        return samples;
    }

    public static byte[] Palette(int entries)
    {
        var palette = new byte[entries * 3];
        for (int i = 0; i < palette.Length; i++)
            palette[i] = (byte)((i * 37) + 11);
        return palette;
    }

    // A palette image gets at most 200 entries, so an 8-bit one also holds indices past its palette.
    public static byte[]? PaletteFor(int colorType, int depth) => colorType == 3 ? Palette(Math.Min(1 << depth, 200)) : null;

    // A tRNS chunk that makes at least one pixel of Samples transparent: a colour key taken from the image
    // for grey and RGB, and for a palette either three entries ("partial") or one per entry ("full").
    public static byte[] Transparency(int colorType, string kind, int[] samples, byte[]? palette) =>
        colorType switch
        {
            0 => [(byte)(samples[5] >> 8), (byte)samples[5]],
            2 =>
            [
                (byte)(samples[12] >> 8),
                (byte)samples[12],
                (byte)(samples[13] >> 8),
                (byte)samples[13],
                (byte)(samples[14] >> 8),
                (byte)samples[14],
            ],
            _ when kind == "partial" => [0, 128, 255],
            _ => [.. Enumerable.Range(0, palette!.Length / 3).Select(i => (byte)(i * 13))],
        };
}
