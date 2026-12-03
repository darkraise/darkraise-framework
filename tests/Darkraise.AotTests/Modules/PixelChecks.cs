using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

internal static class PixelChecks
{
    private const int Width = 53;

    private static readonly (string Name, PixelFormat From, PixelFormat To, bool Lossless)[] Pairs =
    [
        ("Rgba8 to Bgra8", PixelFormat.Rgba8, PixelFormat.Bgra8, true),
        ("Bgra8 to Rgba8", PixelFormat.Bgra8, PixelFormat.Rgba8, true),
        ("Rgba16 to Bgra16", PixelFormat.Rgba16, PixelFormat.Bgra16, true),
        ("Bgra16 to Rgba16", PixelFormat.Bgra16, PixelFormat.Rgba16, true),
        ("Rgba8 to Rgba16", PixelFormat.Rgba8, PixelFormat.Rgba16, true),
        ("Bgra8 to Bgra16", PixelFormat.Bgra8, PixelFormat.Bgra16, true),
        ("Rgba16 to Rgba8", PixelFormat.Rgba16, PixelFormat.Rgba8, false),
        ("Bgra16 to Bgra8", PixelFormat.Bgra16, PixelFormat.Bgra8, false),
    ];

    internal static void Register(List<Check> checks)
    {
        foreach ((string name, PixelFormat from, PixelFormat to, bool lossless) in Pairs)
            checks.Add(new("Imaging/Pixels", "PixelConverter " + name, c => Convert(c, from, to, lossless)));
        checks.Add(new("Imaging/Pixels", "PixelBuffer rows address a padded stride", PaddedRows));
    }

    private static void Convert(CheckContext context, PixelFormat from, PixelFormat to, bool lossless)
    {
        context.Require(PixelConverter.CanConvert(from, to), "the pair cannot convert");
        byte[] source = new byte[from.MinStride(0, Width)];
        context.Random(20).NextBytes(source);
        byte[] converted = new byte[to.MinStride(0, Width)];
        PixelConverter.ConvertRows(from, source, source.Length, to, converted, converted.Length, Width, 1);

        for (int x = 0; x < Width; x++)
        {
            for (int channel = 0; channel < 4; channel++)
            {
                int fromChannel = channel is 0 or 2 && IsBgra(from) != IsBgra(to) ? 2 - channel : channel;
                int expected = Channel(source, from, x, fromChannel);
                int wide = Is16(from) ? expected : expected * 257;
                int want = Is16(to) ? wide : (wide + 128) / 257;
                int got = Channel(converted, to, x, channel);
                context.Require(got == want, $"pixel {x} channel {channel}: {got}, expected {want}");
            }
        }

        if (!lossless)
            return;
        byte[] back = new byte[source.Length];
        PixelConverter.ConvertRows(to, converted, converted.Length, from, back, back.Length, Width, 1);
        context.Require(back.AsSpan().SequenceEqual(source), "the conversion back differs");
    }

    private static void PaddedRows(CheckContext context)
    {
        const int height = 5;
        const byte padding = 0xA5;
        int rowBytes = PixelFormat.Rgba8.MinStride(0, Width);
        int stride = rowBytes + 12;
        byte[] memory = new byte[stride * height];
        Array.Fill(memory, padding);
        using PixelBuffer buffer = PixelBuffer.Wrap(memory, Width, height, PixelFormat.Rgba8, stride);
        context.Require(buffer.GetStride(0) == stride, $"the stride is {buffer.GetStride(0)}, expected {stride}");
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            context.Require(row.Length == rowBytes, $"row {y} is {row.Length} bytes, expected {rowBytes}");
            row.Fill((byte)(y + 1));
        }

        for (int y = 0; y < height; y++)
        {
            for (int i = 0; i < stride; i++)
            {
                byte want = i < rowBytes ? (byte)(y + 1) : padding;
                context.Require(memory[(y * stride) + i] == want, $"byte {i} of row {y} is wrong");
            }
        }
    }

    private static bool IsBgra(PixelFormat format) => format == PixelFormat.Bgra8 || format == PixelFormat.Bgra16;

    private static bool Is16(PixelFormat format) => format == PixelFormat.Rgba16 || format == PixelFormat.Bgra16;

    private static int Channel(byte[] row, PixelFormat format, int x, int channel) =>
        Is16(format) ? BitConverter.ToUInt16(row, ((x * 4) + channel) * 2) : row[(x * 4) + channel];
}
