using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// A4: Identify and DecodeFrames agree on every sequence case, frames from a later start included; an inter-coded
// sequence is a still with warning avif.inter-sequence (decision 1), so both report one frame and no animation.
public sealed class AvifSequenceDecodeTests
{
    private const string InterSequence = "avif.inter-sequence";

    public static TheoryData<string> Sequences()
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        return
        [
            .. corpus
                .Cases.Where(c =>
                    c.GetProperty("expected").GetProperty("outcome").GetString() == "decode"
                    && c.TryGetProperty("facts", out JsonElement facts)
                    && facts.ValueKind == JsonValueKind.Object
                    && facts.TryGetProperty("frames", out JsonElement frames)
                    && frames.GetInt32() > 1
                )
                .Select(c => c.GetProperty("id").GetString()!),
        ];
    }

    [Theory]
    [MemberData(nameof(Sequences))]
    public void Identify_and_DecodeFrames_agree(string id)
    {
        byte[] file = File(id, out int libavifFrames);
        var codec = new AvifCodec();

        ImageInfo identified = codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);
        var frames = new Frames();
        ImageInfo decoded = codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, CancellationToken.None);

        Assert.Equal(
            (identified.Width, identified.Height, identified.PixelFormat, identified.BitsPerSample, identified.FrameCount),
            (decoded.Width, decoded.Height, decoded.PixelFormat, decoded.BitsPerSample, decoded.FrameCount)
        );
        Assert.Equal(
            (identified.Animation, identified.Orientation, identified.Cicp),
            (decoded.Animation, decoded.Orientation, decoded.Cicp)
        );
        Assert.Equal(identified.Warnings.Select(w => w.Code), decoded.Warnings.Select(w => w.Code));
        Assert.Equal(identified.IccProfile, decoded.IccProfile);
        int count = identified.FrameCount ?? 1;
        Assert.Equal(Enumerable.Range(0, count), frames.Indexes);
        Assert.All(
            frames.Sinks,
            sink => Assert.Equal((identified.Width, identified.Height), (sink.Size.Width, sink.Size.Height))
        );
        if (identified.Warnings.Any(w => w.Code == InterSequence))
        {
            Assert.Equal(1, count);
            Assert.Null(identified.Animation);
            Assert.Equal([TimeSpan.Zero], frames.Delays);
            return;
        }

        Assert.Equal(libavifFrames, count);
        Assert.NotNull(identified.Animation);
        Assert.Equal(identified.Animation.FrameDelays, frames.Delays);

        var later = new Frames();
        codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest { Frame = 1 }, later, CancellationToken.None);
        Assert.Equal(Enumerable.Range(1, count - 1), later.Indexes);
        Assert.Equal(frames.Sinks.Skip(1).Select(s => s.Pixels), later.Sinks.Select(s => s.Pixels));
    }

    [Fact]
    public void An_inter_sequence_is_a_still_with_its_warning()
    {
        byte[] file = File("gen-sequence-inter", out _);

        ImageInfo info = new AvifCodec().Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(1, info.FrameCount);
        Assert.Null(info.Animation);
        Assert.Contains(info.Warnings, w => w.Code == InterSequence);
    }

    private static byte[] File(string id, out int libavifFrames)
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        var row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        libavifFrames = row.GetProperty("facts").GetProperty("frames").GetInt32();
        return System.IO.File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
    }

    private sealed class Frames : IFrameSink
    {
        public List<int> Indexes { get; } = [];

        public List<TimeSpan> Delays { get; } = [];

        public List<Darkraise.Imaging.Testing.MemoryPixelSink> Sinks { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Indexes.Add(index);
            Delays.Add(delay);
            var sink = new Darkraise.Imaging.Testing.MemoryPixelSink();
            Sinks.Add(sink);
            return sink;
        }
    }
}
