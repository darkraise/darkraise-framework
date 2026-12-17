using System.Buffers.Binary;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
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
        // AVIF has no pull path of its own to pin before the push path: its rows compare push with pull.
        data.Add("avif", 2);
        data.Add("avif", 3);
        return data;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Push_equals_pull_bytes(string kind, int frameCount)
    {
        (string format, EncoderOptions options) = Options(kind);
        string? pinned = PullHashes.GetValueOrDefault((kind, frameCount));

        using var pushed = new MemoryStream();
        var codec = (IPushEncodingCodec)CodecRegistry.CreateDefault().Find(format, CodecCapabilities.Encode)!;
        using (IPushEncodeSession session = codec.BeginPush(pushed, options, Ct))
        {
            foreach (EncodeFrame frame in Frames(frameCount))
                session.Add(frame);
            session.Finish();
        }
        using var pulled = new MemoryStream();
        CodecRegistry.CreateDefault().Encode(format, Frames(frameCount), pulled, options, Ct);
        string expected = pinned ?? Hash(pulled);
        Assert.Equal(expected, Hash(pushed));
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

    public static TheoryData<int, string> PngRows()
    {
        var data = new TheoryData<int, string>();
        foreach (int frames in new[] { 2, 3, 7 })
        {
            foreach (string format in new[] { "Rgba8", "Rgb8", "Gray8" })
                data.Add(frames, format);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(PngRows))]
    public void Png_push_decodes_to_the_same_frames(int frameCount, string formatName)
    {
        PixelFormat format = formatName switch
        {
            "Rgba8" => PixelFormat.Rgba8,
            "Rgb8" => PixelFormat.Rgb8,
            _ => PixelFormat.Gray8,
        };
        List<EncodeFrame> frames = [.. Frames(frameCount).Select(f => new EncodeFrame(InFormat(f.Buffer, format), f.Delay))];
        var options = new PngEncoderOptions { LoopCount = 3 };

        using var pushed = new MemoryStream();
        using (IPushEncodeSession session = ((IPushEncodingCodec)new PngCodec()).BeginPush(pushed, options, Ct))
        {
            foreach (EncodeFrame frame in frames)
                Assert.Equal(0, session.Add(frame));
            session.Finish();
        }
        using var pulled = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", frames, pulled, options, Ct);

        (List<PixelBuffer> pushedFrames, List<TimeSpan> pushedDelays, ImageInfo pushedInfo) = DecodePng(pushed.ToArray());
        (List<PixelBuffer> pulledFrames, List<TimeSpan> pulledDelays, ImageInfo pulledInfo) = DecodePng(pulled.ToArray());
        Assert.Equal(frameCount, pushedFrames.Count);
        Assert.Equal(pulledDelays, pushedDelays);
        Assert.Equal(3, pushedInfo.Animation!.LoopCount);
        Assert.Equal(pulledInfo.Animation!.LoopCount, pushedInfo.Animation.LoopCount);
        for (int k = 0; k < frameCount; k++)
            Assert.True(SamePixels(pulledFrames[k], pushedFrames[k]), $"frame {k} decodes differently");

        List<(string Type, byte[] Body)> chunks = PngChunks(pushed.ToArray());
        Assert.Equal(frameCount, BinaryPrimitives.ReadInt32BigEndian(chunks.Single(c => c.Type == "acTL").Body));
        byte[][] fctl = [.. chunks.Where(c => c.Type == "fcTL").Select(c => c.Body)];
        Assert.Equal(frameCount, fctl.Length);
        for (int k = 1; k < frameCount; k++)
        {
            RectI expected = PngFrameBuffer.Changed(frames[k - 1].Buffer, frames[k].Buffer, Ct);
            byte[] body = fctl[k];
            var region = new RectI(
                BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(12)),
                BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(16)),
                BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(4)),
                BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(8))
            );
            Assert.Equal(expected, region);
        }
    }

    [Fact]
    public void Png_push_needs_a_seekable_output()
    {
        using var output = new ForwardOnly();
        var codec = (IPushEncodingCodec)new PngCodec();
        ArgumentException thrown = Assert.Throws<ArgumentException>(() => codec.BeginPush(output, new PngEncoderOptions(), Ct));
        Assert.Equal("output", thrown.ParamName);
    }

    private static PixelBuffer InFormat(PixelBuffer rgba, PixelFormat format)
    {
        PixelBuffer converted = PixelBuffer.Allocate(rgba.Width, rgba.Height, format);
        int channels = format.ChannelCount;
        for (int y = 0; y < rgba.Height; y++)
        {
            ReadOnlySpan<byte> source = rgba.GetRow(0, y);
            Span<byte> target = converted.GetRow(0, y);
            for (int x = 0; x < rgba.Width; x++)
            {
                int o = 4 * x;
                if (channels == 1)
                {
                    target[x] = (byte)((source[o] + source[o + 1] + source[o + 2]) / 3);
                    continue;
                }
                source.Slice(o, channels).CopyTo(target.Slice(channels * x, channels));
            }
        }
        return converted;
    }

    private static (List<PixelBuffer> Frames, List<TimeSpan> Delays, ImageInfo Info) DecodePng(byte[] file)
    {
        var sink = new CollectingFrames();
        ImageInfo info = new PngCodec().DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), sink, Ct);
        return (sink.Take(), sink.Delays, info);
    }

    private static bool SamePixels(PixelBuffer a, PixelBuffer b)
    {
        if (a.Format != b.Format || a.Width != b.Width || a.Height != b.Height)
            return false;
        int rowBytes = a.Format.MinStride(0, a.Width);
        for (int y = 0; y < a.Height; y++)
        {
            if (!a.GetRow(0, y)[..rowBytes].SequenceEqual(b.GetRow(0, y)[..rowBytes]))
                return false;
        }
        return true;
    }

    private static List<(string Type, byte[] Body)> PngChunks(byte[] file)
    {
        var chunks = new List<(string, byte[])>();
        for (int at = 8; at + 12 <= file.Length; )
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            string type = System.Text.Encoding.ASCII.GetString(file, at + 4, 4);
            chunks.Add((type, file.AsSpan(at + 8, length).ToArray()));
            at += 12 + length;
        }
        return chunks;
    }

    private sealed class CollectingFrames : IFrameSink
    {
        private readonly List<BufferSink> _sinks = [];

        public List<TimeSpan> Delays { get; } = [];

        public IPixelSink BeginFrame(int index, TimeSpan delay)
        {
            Delays.Add(delay);
            var sink = new BufferSink();
            _sinks.Add(sink);
            return sink;
        }

        public List<PixelBuffer> Take()
        {
            var buffers = new List<PixelBuffer>();
            foreach (BufferSink sink in _sinks)
            {
                buffers.Add(sink.TakeBuffer());
                sink.Dispose();
            }
            return buffers;
        }
    }

    // A writable stream that cannot seek.
    private sealed class ForwardOnly : MemoryStream
    {
        public override bool CanSeek => false;
    }

    private static (string Format, EncoderOptions Options) Options(string kind) =>
        kind switch
        {
            "webp-lossy" => ("webp", new WebPEncoderOptions { Quality = 75, LoopCount = 3 }),
            "webp-lossless" => ("webp", new WebPEncoderOptions { Lossless = true, LoopCount = 3 }),
            "gif-local" => ("gif", new GifEncoderOptions { LoopCount = 3, Palette = GifPaletteMode.Local }),
            "avif" => ("avif", new AvifEncoderOptions { LoopCount = 3, Speed = 9 }),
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
