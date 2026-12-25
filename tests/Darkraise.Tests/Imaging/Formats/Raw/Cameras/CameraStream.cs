using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.IO;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

// What the tests of the shared stream readers have in common.
internal static class CameraStream
{
    public static RawDecodeContext Context(int workers = 1, DecodeLimits? limits = null, CancellationToken token = default) =>
        new(limits ?? DecodeLimits.Default, workers, token);

    public static IByteSource Source(ReadOnlySpan<byte> bytes) => ByteSource.FromMemory(bytes.ToArray());

    public static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));

    // Bytes that repeat in no short period, the same on every run.
    public static byte[] Noise(int length, int seed)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // Filled, so that a sample nobody writes shows.
    public static RawFrame Frame(int width, int height, ushort fill = 0x7777)
    {
        var whole = new RectI(0, 0, width, height);
        var facts = new RawFrameFacts
        {
            ActiveArea = whole,
            Crop = whole,
            Levels = new RawLevels { Black = [0], White = [65535] },
            Color = CameraColorBuilder.WithoutMatrix([], "", ""),
        };
        RawFrame frame = RawFrame.Create(width, height, 1, false, facts, DecodeLimits.Default);
        for (int y = 0; y < height; y++)
            frame.Row(y).Fill(fill);
        return frame;
    }
}
