using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// The animation encoder against libwebp's WebPAnimEncoder: the corpus's anim- cases pin the bytes (the encode theory),
// these tests the structure libwebp gives and what a decoder reads back.
public sealed class WebPAnimEncoderTests
{
    private const uint AlphaFlag = 0x10;
    private const uint AnimationFlag = 0x02;

    private static readonly Lazy<WebPEncodeCorpus> Corpus = new(() =>
        WebPEncodeCorpus.Load(VerificationAssets.Path("conformance/webp-encode"))
    );

    public static TheoryData<string> AnimCases() =>
        new(Corpus.Value.Cases.Where(c => c.Id.StartsWith("anim-", StringComparison.Ordinal)).Select(c => c.Id));

    [Theory]
    [MemberData(nameof(AnimCases))]
    public void Listing_matches_libwebp(string id)
    {
        string directory = VerificationAssets.Path("conformance/webp-encode");
        WebPEncodeCase row = Corpus.Value.Cases.Single(c => c.Id == id);
        byte[] reference = File.ReadAllBytes(Path.Combine(directory, "references", $"{id}.webp"));
        if (reference.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Skip($"{id}: the reference's LFS object is not fetched");

        WebPListing expected = WebPTestReader.List(reference);
        WebPListing actual = WebPTestReader.List(WebPEncodeCorpus.Encode(directory, row, TestContext.Current.CancellationToken));

        Assert.Equal((expected.CanvasWidth, expected.CanvasHeight), (actual.CanvasWidth, actual.CanvasHeight));
        Assert.Equal(expected.VP8XFlags, actual.VP8XFlags);
        Assert.Equal(expected.LoopCount, actual.LoopCount);
        Assert.Equal(expected.Frames, actual.Frames);
    }

    // A 10x10 sprite moving over a static 64x64 background, 8 lossless frames.
    [Fact]
    public void Sprite_animation()
    {
        byte[][] frames = [.. Enumerable.Range(0, 8).Select(k => Sprite(6 * k, 5 * k))];
        var lossless = new WebPEncoderOptions { Lossless = true };
        byte[] file = Encode(frames, 64, 64, [.. Enumerable.Repeat(100, 8)], lossless);

        WebPListing listing = WebPTestReader.List(file);
        Assert.Equal(8, listing.Frames.Count);
        Assert.All(listing.Frames.Skip(1), f => Assert.True(f.Width * f.Height < 64 * 64, $"{f}"));
        (ImageInfo _, List<(byte[] Rgba, TimeSpan Delay)> decoded) = Decode(file);
        Assert.Equal(frames, decoded.Select(d => d.Rgba));

        // Two identical consecutive frames of 40 and 60 ms are one frame of 100 ms.
        WebPListing merged = WebPTestReader.List(Encode([frames[0], frames[0], frames[1]], 64, 64, [40, 60, 50], lossless));
        Assert.Equal([100, 50], merged.Frames.Select(f => f.DurationMs));

        // With MaxKeyframeDistance 3 at most 2 frames lie between frames written full-canvas without blending.
        WebPListing keyed = WebPTestReader.List(
            Encode(frames, 64, 64, [.. Enumerable.Repeat(100, 8)], lossless with { MaxKeyframeDistance = 3 })
        );
        int[] keys =
        [
            .. keyed
                .Frames.Select((f, i) => (f, i))
                .Where(p => (p.f.X, p.f.Y, p.f.Width, p.f.Height, p.f.Blend) == (0, 0, 64, 64, false))
                .Select(p => p.i),
            keyed.Frames.Count,
        ];
        Assert.Equal(0, keys[0]);
        Assert.All(
            keys.Zip(keys.Skip(1)),
            pair => Assert.True(pair.Second - pair.First - 1 <= 2, $"keys {string.Join(",", keys)}")
        );
    }

    // Each row's frames carry its delay, except the middle one's 1.9 ms, which is written as 1 ms.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(65_535, 16_777_215)]
    public void Loop_and_delays_round_trip(int loopCount, int delayMs)
    {
        byte[][] frames = [Solid(10), Solid(20), Solid(30)];
        var options = new WebPEncoderOptions { Lossless = true, LoopCount = loopCount };
        TimeSpan[] delays = [TimeSpan.FromMilliseconds(delayMs), TimeSpan.FromTicks(19_000), TimeSpan.FromMilliseconds(delayMs)];

        (ImageInfo info, List<(byte[] Rgba, TimeSpan Delay)> decoded) = Decode(Encode(frames, 16, 16, delays, options));

        Assert.Equal(loopCount, info.Animation!.LoopCount);
        TimeSpan[] expected =
        [
            TimeSpan.FromMilliseconds(delayMs),
            TimeSpan.FromMilliseconds(1),
            TimeSpan.FromMilliseconds(delayMs),
        ];
        Assert.Equal(expected, info.Animation.FrameDelays);
        Assert.Equal(expected, decoded.Select(d => d.Delay));
        Assert.Equal(frames, decoded.Select(d => d.Rgba));
    }

    [Fact]
    public void All_identical_frames_become_a_still()
    {
        byte[] file = Encode(
            [Solid(40), Solid(40), Solid(40), Solid(40)],
            16,
            16,
            [100, 100, 100, 100],
            new WebPEncoderOptions()
        );

        WebPListing listing = WebPTestReader.List(file);
        Assert.Single(listing.Frames);
        Assert.DoesNotContain(listing.Chunks, c => c.FourCc is "ANIM" or "ANMF");
        Assert.Null(Decode(file).Info.Animation);
    }

    // A source that rewrites its one buffer after each pull: the encode keeps each frame as it was pulled.
    [Fact]
    public void Buffer_rewritten_between_frames()
    {
        byte[][] expected = [Solid(10), Solid(20), Solid(30), Solid(40)];
        var buffer = EnginePixelBuffer.Allocate(16, 16, PixelFormat.Rgba8);
        try
        {
            IEnumerable<EncodeFrame> Frames()
            {
                foreach (byte[] frame in expected)
                {
                    Fill(buffer, frame);
                    yield return new EncodeFrame(buffer, TimeSpan.FromMilliseconds(100));
                }
                Fill(buffer, Solid(99));
            }

            using var output = new MemoryStream();
            new WebPCodec().Encode(Frames(), output, new WebPEncoderOptions { Lossless = true }, CancellationToken.None);

            Assert.Equal(expected, Decode(output.ToArray()).Frames.Select(d => d.Rgba));
        }
        finally
        {
            buffer.Dispose();
        }
    }

    // One EncodeFrame check per frame, one EncodeCandidate check per candidate encode, numbered from 0; a token
    // cancelled at the first EncodeFrame check ends the encode before a byte is written.
    [Fact]
    public void Encoder_cancellation()
    {
        byte[][] frames = [Sprite(0, 0), Sprite(20, 10), Sprite(40, 30)];
        var options = new WebPEncoderOptions { Lossless = true };
        var checks = new List<(WebPCheckpoint Checkpoint, long Value)>();
        WebPCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint is WebPCheckpoint.EncodeFrame or WebPCheckpoint.EncodeCandidate)
                checks.Add((checkpoint, value));
        };
        try
        {
            Encode(frames, 64, 64, [100, 100, 100], options);
            Assert.Equal([0L, 1, 2], checks.Where(c => c.Checkpoint == WebPCheckpoint.EncodeFrame).Select(c => c.Value));
            long[] candidates = [.. checks.Where(c => c.Checkpoint == WebPCheckpoint.EncodeCandidate).Select(c => c.Value)];
            Assert.True(candidates.Length >= frames.Length, $"{candidates.Length} candidates");
            Assert.Equal(Enumerable.Range(0, candidates.Length).Select(i => (long)i), candidates);

            using var cancellation = new CancellationTokenSource();
            WebPCheckpoints.Hook = (checkpoint, _) =>
            {
                if (checkpoint == WebPCheckpoint.EncodeFrame)
                    cancellation.Cancel();
            };
            using var output = new MemoryStream();
            Assert.Throws<OperationCanceledException>(() =>
                new WebPCodec().Encode(Wrap(frames, 64, 64, [100, 100, 100]), output, options, cancellation.Token)
            );
            Assert.Equal(0, output.Length);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
    }

    // RIFF, VP8X, ANIM (libwebp's white background, then the loop count), then one ANMF per frame; the RIFF size counts
    // the rest of the file, whose length is even.
    [Fact]
    public void Container_layout()
    {
        byte[] file = Encode(
            [Solid(10), Solid(20), Solid(30)],
            16,
            16,
            [33, 34, 33],
            new WebPEncoderOptions { Lossless = true, LoopCount = 7 }
        );

        WebPListing listing = WebPTestReader.List(file);
        Assert.Equal(["VP8X", "ANIM", "ANMF", "VP8L", "ANMF", "VP8L", "ANMF", "VP8L"], listing.Chunks.Select(c => c.FourCc));
        Assert.Equal((uint)(file.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4)));
        Assert.Equal(0, file.Length % 2);
        Assert.Equal(AnimationFlag, listing.VP8XFlags);
        Assert.Equal((16, 16), (listing.CanvasWidth, listing.CanvasHeight));
        WebPListedChunk anim = listing.Chunks[1];
        Assert.Equal([0xff, 0xff, 0xff, 0xff, 7, 0], file.AsSpan((int)anim.Offset + 8, anim.Size).ToArray());
        Assert.Equal([33, 34, 33], listing.Frames.Select(f => f.DurationMs));
    }

    // A lossy frame with alpha is its ALPH and VP8 chunks inside the ANMF, without a VP8X of its own.
    [Fact]
    public void Lossy_frames_with_alpha()
    {
        byte[][] frames = [Solid(10, alpha: 128), Solid(200, alpha: 128)];
        byte[] file = Encode(frames, 16, 16, [50, 50], new WebPEncoderOptions { Quality = 80 });

        WebPListing listing = WebPTestReader.List(file);
        Assert.Equal(["VP8X", "ANIM", "ANMF", "ALPH", "VP8 ", "ANMF", "ALPH", "VP8 "], listing.Chunks.Select(c => c.FourCc));
        Assert.Equal(AnimationFlag | AlphaFlag, listing.VP8XFlags);
        Assert.All(listing.Frames, f => Assert.True(f.HasAlph && !f.Lossless, $"{f}"));
        Assert.Equal(2, Decode(file).Frames.Count);
    }

    // The file follows whatever the stream already holds, and the encoder needs no seeking.
    [Fact]
    public void Forward_only_stream_after_existing_bytes()
    {
        byte[][] frames = [Solid(10), Solid(20)];
        var options = new WebPEncoderOptions { Lossless = true };
        byte[] alone = Encode(frames, 16, 16, [40, 40], options);
        List<EncodeFrame> wrapped = Wrap(frames, 16, 16, [40, 40]);
        try
        {
            using var inner = new MemoryStream();
            inner.Write([9, 9, 9]);
            new WebPCodec().Encode(wrapped, new ForwardOnlyStream(inner), options, CancellationToken.None);

            Assert.Equal([9, 9, 9, .. alone], inner.ToArray());
        }
        finally
        {
            foreach (EncodeFrame frame in wrapped)
                frame.Buffer.Dispose();
        }
    }

    // The 64x64 background (a gradient) with a 10x10 sprite at (x, y), clipped to the canvas.
    private static byte[] Sprite(int sx, int sy)
    {
        var rgba = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int o = 4 * (y * 64 + x);
                bool sprite = x >= sx && x < sx + 10 && y >= sy && y < sy + 10;
                rgba[o] = sprite ? (byte)250 : (byte)(4 * x);
                rgba[o + 1] = sprite ? (byte)20 : (byte)(4 * y);
                rgba[o + 2] = sprite ? (byte)(25 * (x - sx)) : (byte)(2 * (x + y));
                rgba[o + 3] = 255;
            }
        }
        return rgba;
    }

    // A 16x16 frame of one grey level and one alpha.
    private static byte[] Solid(byte level, byte alpha = 255)
    {
        byte[] rgba = Enumerable.Repeat(level, 16 * 16 * 4).ToArray();
        for (int o = 3; o < rgba.Length; o += 4)
            rgba[o] = alpha;
        return rgba;
    }

    private static byte[] Encode(byte[][] frames, int width, int height, int[] delaysMs, WebPEncoderOptions options) =>
        Encode(frames, width, height, [.. delaysMs.Select(d => TimeSpan.FromMilliseconds(d))], options);

    private static byte[] Encode(byte[][] frames, int width, int height, TimeSpan[] delays, WebPEncoderOptions options)
    {
        List<EncodeFrame> wrapped = Wrap(frames, width, height, delays);
        try
        {
            using var output = new MemoryStream();
            new WebPCodec().Encode(wrapped, output, options, CancellationToken.None);
            return output.ToArray();
        }
        finally
        {
            foreach (EncodeFrame frame in wrapped)
                frame.Buffer.Dispose();
        }
    }

    private static List<EncodeFrame> Wrap(byte[][] frames, int width, int height, int[] delaysMs) =>
        Wrap(frames, width, height, [.. delaysMs.Select(d => TimeSpan.FromMilliseconds(d))]);

    private static List<EncodeFrame> Wrap(byte[][] frames, int width, int height, TimeSpan[] delays)
    {
        var wrapped = new List<EncodeFrame>();
        for (int k = 0; k < frames.Length; k++)
        {
            var buffer = EnginePixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
            Fill(buffer, frames[k]);
            wrapped.Add(new EncodeFrame(buffer, delays[k]));
        }
        return wrapped;
    }

    private static void Fill(EnginePixelBuffer buffer, byte[] rgba)
    {
        int rowBytes = buffer.Width * 4;
        for (int y = 0; y < buffer.Height; y++)
            rgba.AsSpan(y * rowBytes, rowBytes).CopyTo(buffer.GetRow(0, y));
    }

    private static (ImageInfo Info, List<(byte[] Rgba, TimeSpan Delay)> Frames) Decode(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        var sink = new Frames();
        ImageInfo info = new WebPCodec().DecodeFrames(source, new DecodeRequest(), sink, CancellationToken.None);
        return (info, sink.Decoded);
    }

    private sealed class Frames : IFrameSink
    {
        public List<(byte[] Rgba, TimeSpan Delay)> Decoded { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new Rows(this, delay);

        private sealed class Rows(Frames owner, TimeSpan delay) : IPixelSink
        {
            private byte[] _rgba = [];
            private int _rowBytes;

            public void Begin(ImageHeader header)
            {
                _rowBytes = header.Extent.Width * 4;
                _rgba = new byte[_rowBytes * header.Extent.Height];
                owner.Decoded.Add((_rgba, delay));
            }

            public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
            {
                for (int r = 0; r < rowCount; r++)
                    rows.Slice(r * stride, _rowBytes).CopyTo(_rgba.AsSpan((y + r) * _rowBytes, _rowBytes));
            }
        }
    }

    private sealed class ForwardOnlyStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }
}
