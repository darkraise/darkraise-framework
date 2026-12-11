using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class PushEncodeTests
{
    private const int Width = 64;
    private const int Height = 48;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // codecs.Encode's output for each row, captured before the push sessions existed.
    private static readonly Dictionary<(string Kind, int Frames), string> PullHashes = new()
    {
        [("webp-lossy", 2)] = "b61144340536fcd3eaceea044c2348f3998d2ba963da1adb79207b539ab57f03",
        [("webp-lossy", 3)] = "b9dbd38bbb3dc34edf4c5d3ef1cb97fe8e02b962a4a9fedd7f5b65d540647cdb",
        [("webp-lossy", 7)] = "b10e2722276b24a532600418385050cc49445b73fae206d1f10258d51b77aea9",
        [("webp-lossless", 2)] = "b1922e74a18c77d5f8081c8485cd4b1b741e60eeb18c4e22fb3f17bfdad3cc4b",
        [("webp-lossless", 3)] = "9f386be1b66212c1f317e64e451cde45170381af5f587270551b34b6ffe7b82d",
        [("webp-lossless", 7)] = "87bc43ec6b6aebdf0f37f7ff4f63da854cb4c4c7da8a56dc6eaa6707e98fa4f8",
        [("gif-local", 2)] = "1670d83e063db111991040c6c5af5aab8a268cf6fe54b0e3d05dac4cb4827c2c",
        [("gif-local", 3)] = "f99b2cc07f393e9500ecefb7bd756f3d0f4a97aadeee0d93eed6841658b36cd7",
        [("gif-local", 7)] = "8d8368c5db6dbcbdd06d5f627fdd668a98ecbe268a05217186e45f2020071407",
    };

    public static TheoryData<string, int> Rows()
    {
        var data = new TheoryData<string, int>();
        foreach (string kind in new[] { "webp-lossy", "webp-lossless", "gif-local" })
        {
            foreach (int frames in new[] { 2, 3, 7 })
                data.Add(kind, frames);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Push_equals_pull_bytes(string kind, int frameCount)
    {
        (string format, EncoderOptions options) = Options(kind);
        string expected = PullHashes[(kind, frameCount)];

        using var pushed = new MemoryStream();
        var codec = (IPushEncodingCodec)CodecRegistry.CreateDefault().Find(format, CodecCapabilities.Encode)!;
        using (IPushEncodeSession session = codec.BeginPush(pushed, options, Ct))
        {
            foreach (EncodeFrame frame in Frames(frameCount))
                session.Add(frame);
            session.Finish();
        }
        Assert.Equal(expected, Hash(pushed));

        using var pulled = new MemoryStream();
        CodecRegistry.CreateDefault().Encode(format, Frames(frameCount), pulled, options, Ct);
        Assert.Equal(expected, Hash(pulled));
    }

    [Theory]
    [InlineData("webp-lossy")]
    [InlineData("webp-lossless")]
    public void Webp_reports_retained_bytes(string kind)
    {
        (_, EncoderOptions options) = Options(kind);
        using var output = new MemoryStream();
        var retained = new List<long>();
        using (IPushEncodeSession session = ((IPushEncodingCodec)new WebPCodec()).BeginPush(output, options, Ct))
        {
            foreach (EncodeFrame frame in Frames(7))
            {
                retained.Add(session.Add(frame));
                Assert.Equal(0, output.Length);
            }
            session.Finish();
        }

        for (int i = 1; i < retained.Count; i++)
            Assert.True(retained[i] > retained[i - 1], $"Add {i} retained {retained[i]} bytes after {retained[i - 1]}.");
        // Everything retained is written: the file is those payloads plus the RIFF, VP8X and ANIM headers (44 bytes) and
        // per frame at most an ANMF header with its fields, an ALPH and an image chunk header and two pad bytes (42).
        Assert.InRange(output.Length - retained[^1], 44, 44 + 42 * retained.Count);
    }

    [Fact]
    public void Gif_reports_lookahead_and_writes_earlier_frames()
    {
        using var output = new MemoryStream();
        var written = new List<long>();
        List<EncodeFrame> frames = Frames(7);
        using (
            IPushEncodeSession session = ((IPushEncodingCodec)new GifCodec()).BeginPush(output, Options("gif-local").Options, Ct)
        )
        {
            foreach (EncodeFrame frame in frames)
            {
                long retained = session.Add(frame);
                Assert.InRange(retained, 0, (long)Width * Height);
                written.Add(output.Length);
            }
            session.Finish();
        }

        Assert.True(written[0] > 0, "The header is written with the first frame.");
        for (int i = 1; i < written.Count; i++)
            Assert.True(written[i] > written[i - 1], $"Frame {i - 1} was not written when frame {i} was added.");
        Assert.True(output.Length > written[^1], "Finish writes the last frame and the trailer.");
        Assert.Equal(0x3B, output.ToArray()[^1]);
    }

    [Fact]
    public void Gif_global_is_not_pushable()
    {
        using var output = new MemoryStream();
        var options = new GifEncoderOptions { Palette = GifPaletteMode.Global };
        Assert.Throws<NotSupportedException>(() => ((IPushEncodingCodec)new GifCodec()).BeginPush(output, options, Ct));
        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData("webp-lossy")]
    [InlineData("webp-lossless")]
    [InlineData("gif-local")]
    public void One_pushed_frame_equals_a_pulled_still(string kind)
    {
        (string format, EncoderOptions options) = Options(kind);
        using var pushed = new MemoryStream();
        var codec = (IPushEncodingCodec)CodecRegistry.CreateDefault().Find(format, CodecCapabilities.Encode)!;
        using (IPushEncodeSession session = codec.BeginPush(pushed, options, Ct))
        {
            session.Add(Frames(1)[0]);
            session.Finish();
        }

        using var pulled = new MemoryStream();
        CodecRegistry.CreateDefault().Encode(format, Frames(1), pulled, options, Ct);
        Assert.Equal(Hash(pulled), Hash(pushed));
    }

    private static (string Format, EncoderOptions Options) Options(string kind) =>
        kind switch
        {
            "webp-lossy" => ("webp", new WebPEncoderOptions { Quality = 75, LoopCount = 3 }),
            "webp-lossless" => ("webp", new WebPEncoderOptions { Lossless = true, LoopCount = 3 }),
            "gif-local" => ("gif", new GifEncoderOptions { LoopCount = 3, Palette = GifPaletteMode.Local }),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    // Seeded 64x48 Rgba8 frames: a gradient that shifts per frame, a moving block of noise, and a transparent band
    // that moves so a later frame clears pixels an earlier one drew. Delays differ per frame and are whole centiseconds.
    private static List<EncodeFrame> Frames(int count)
    {
        var frames = new List<EncodeFrame>(count);
        for (int k = 0; k < count; k++)
        {
            var random = new Random(7919 * (k + 1));
            PixelBuffer buffer = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);
            int blockX = 4 + 6 * k % 40,
                blockY = 2 + 5 * k % 30,
                band = 3 * k % Height;
            for (int y = 0; y < Height; y++)
            {
                Span<byte> row = buffer.GetRow(0, y);
                for (int x = 0; x < Width; x++)
                {
                    int o = 4 * x;
                    bool inBlock = x >= blockX && x < blockX + 16 && y >= blockY && y < blockY + 12;
                    bool clear = y >= band && y < band + 4 && x < Width / 2;
                    if (clear)
                    {
                        row[o] = row[o + 1] = row[o + 2] = row[o + 3] = 0;
                        continue;
                    }
                    row[o] = (byte)(inBlock ? random.Next(256) : (x * 4 + k * 9) & 0xff);
                    row[o + 1] = (byte)(inBlock ? random.Next(256) : (y * 5 + k * 3) & 0xff);
                    row[o + 2] = (byte)(inBlock ? random.Next(256) : (x + y) * 2 & 0xff);
                    row[o + 3] = 255;
                }
            }
            frames.Add(new EncodeFrame(buffer, TimeSpan.FromMilliseconds(40 + 30 * k)));
        }
        return frames;
    }

    private static string Hash(MemoryStream output) => Convert.ToHexStringLower(SHA256.HashData(output.ToArray()));
}
