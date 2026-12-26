using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// A22: an image sequence is a moov of key-frame-only tracks at a timescale of 1000 that libavif reads with its delays
// and loop count, and that dav1d and libaom decode to the encoder's reconstructions.
public sealed class AvifSequenceTests
{
    private const int Width = 64;
    private const int Height = 48;
    private static readonly int[] Delays = [40, 100, 33];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sequence_reads_back(bool withAlpha)
    {
        var options = new AvifEncoderOptions
        {
            LoopCount = 2,
            Quality = 70,
            Speed = 9,
        };
        AvifEncodeResult result = AvifCodec.EncodeForTest(Frames(withAlpha), options, CancellationToken.None);
        byte[] file = result.File;

        Assert.Equal("avis", Encoding.ASCII.GetString(file, 8, 4));
        Assert.Equal(-1, Find(file, "stss"));
        int stts = Find(file, "stts");
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(stts + 12)));
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(stts + 16 + (8 * i))));
            Assert.Equal((uint)Delays[i], BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(stts + 20 + (8 * i))));
        }
        Assert.Equal(1000u, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(Find(file, "mdhd") + 28)));
        Assert.Equal(withAlpha, Find(file, "auxv") >= 0);
        Assert.Equal(3, result.Colour.Count);
        Assert.Equal(withAlpha ? 3 : null, result.Alpha?.Count);

        string? tool = AvifContainerTests.ReferenceTool();
        if (tool is null)
            Assert.Skip("the AVIF references are not built (python3 tools/conformance/avif_build.py)");
        string directory = Directory.CreateTempSubdirectory("darkraise-avif-sequence-").FullName;
        try
        {
            string avif = Path.Combine(directory, "sequence.avif");
            File.WriteAllBytes(avif, file);
            using JsonDocument info = JsonDocument.Parse(AvifContainerTests.Run(tool, ["info", avif]));
            Assert.Equal(3, info.RootElement.GetProperty("frames").GetInt32());
            Assert.Equal(1, info.RootElement.GetProperty("repetition_count").GetInt32());
            Assert.Equal(Delays, info.RootElement.GetProperty("durations").EnumerateArray().Select(d => d.GetInt32()));
            Assert.Equal(withAlpha, info.RootElement.GetProperty("alpha").GetBoolean());

            foreach (string decoder in new[] { "dav1d", "aom" })
            {
                string y4m = Path.Combine(directory, decoder + ".y4m");
                string alphaY4m = Path.Combine(directory, decoder + ".alpha.y4m");
                string[] arguments = withAlpha
                    ? ["decode", avif, "--decoder", decoder, "--out", y4m, "--alpha", alphaY4m]
                    : ["decode", avif, "--decoder", decoder, "--out", y4m];
                AvifContainerTests.Run(tool, arguments);
                Assert.Equal(Expected(result.Colour), Payload(File.ReadAllBytes(y4m)));
                if (withAlpha)
                    Assert.Equal(Expected(result.Alpha!), Payload(File.ReadAllBytes(alphaY4m)));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(long.MaxValue, uint.MaxValue)]
    [InlineData((uint.MaxValue * 10_000L) - 5_000, uint.MaxValue)]
    [InlineData((uint.MaxValue * 10_000L) - 5_001, uint.MaxValue - 1)]
    [InlineData(-10_000, 0u)]
    public void A_delay_is_rounded_to_milliseconds_and_held_to_32_bits(long ticks, uint milliseconds)
    {
        List<EncodeFrame> frames = Frames(withAlpha: false);
        frames[0] = frames[0] with { Delay = TimeSpan.FromTicks(ticks) };

        AvifEncodeResult result = AvifCodec.EncodeForTest(
            frames,
            new AvifEncoderOptions { Speed = 9 },
            TestContext.Current.CancellationToken
        );

        int stts = Find(result.File, "stts");
        Assert.Equal(milliseconds, BinaryPrimitives.ReadUInt32BigEndian(result.File.AsSpan(stts + 20)));
    }

    // The frames' 8-bit planes in y4m order, each frame behind its FRAME line.
    private static byte[] Expected(IReadOnlyList<Av1Picture> pictures)
    {
        var bytes = new List<byte>();
        foreach (Av1Picture picture in pictures)
        {
            bytes.AddRange("FRAME\n"u8.ToArray());
            foreach (Av1Plane? plane in new[] { picture.Y, picture.U, picture.V })
            {
                if (plane is not null)
                    bytes.AddRange(plane.Samples.Select(s => (byte)s));
            }
        }

        return [.. bytes];
    }

    private static byte[] Payload(byte[] y4m) => y4m[(Array.IndexOf(y4m, (byte)'\n') + 1)..];

    private static int Find(byte[] file, string type) =>
        file.AsSpan().IndexOf(Encoding.ASCII.GetBytes(type)) is var at and >= 0 ? at - 4 : -1;

    private static List<EncodeFrame> Frames(bool withAlpha)
    {
        var frames = new List<EncodeFrame>();
        for (int k = 0; k < 3; k++)
        {
            PixelBuffer buffer = PixelBuffer.Allocate(Width, Height, withAlpha ? PixelFormat.Rgba8 : PixelFormat.Rgb8);
            int channels = withAlpha ? 4 : 3;
            for (int y = 0; y < Height; y++)
            {
                Span<byte> row = buffer.GetRow(0, y);
                for (int x = 0; x < Width; x++)
                {
                    row[x * channels] = (byte)((x * 4) + (k * 30));
                    row[(x * channels) + 1] = (byte)((y * 5) ^ (k * 17));
                    row[(x * channels) + 2] = (byte)((x + y) * (k + 1));
                    if (withAlpha)
                        row[(x * channels) + 3] = (byte)(255 - (x * 3) - k);
                }
            }

            frames.Add(new EncodeFrame(buffer, TimeSpan.FromMilliseconds(Delays[k])));
        }

        return frames;
    }
}
