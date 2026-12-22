using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// What DecodeFrames delivers beyond the pixels the conformance rows compare.
[Trait("Category", "Conformance")]
public sealed class JxlDeliveryTests
{
    // IImageCodec: the frames from DecodeRequest.Frame onwards, under their own indexes, as decoding from frame 0 gives
    // them (the earlier frames are decoded, since later ones blend over them, and not shown).
    [Fact]
    public void Decodes_the_frames_from_the_one_asked_for()
    {
        var corpus = JxlCorpus.Commit;
        var row = corpus.Cases.Single(candidate => JxlCorpus.Id(candidate) == "synth-crop-empty-canvas");
        var file = corpus.Read(row, "input.jxl");
        if (file.Data is null)
            Assert.Skip(file.SkipReason!);
        var codec = new JpegXlCodec();
        using IByteSource source = ByteSource.FromMemory(file.Data);

        var all = new PngQa.FrameCollector();
        codec.DecodeFrames(source, new DecodeRequest(), all, TestContext.Current.CancellationToken);
        var later = new PngQa.FrameCollector();
        codec.DecodeFrames(source, new DecodeRequest { Frame = 1 }, later, TestContext.Current.CancellationToken);

        Assert.Equal(3, all.Frames.Count);
        Assert.Equal([1, 2], later.Frames.Select(frame => frame.Index));
        Assert.Equal(all.Frames.Skip(1).Select(frame => frame.Pixels), later.Frames.Select(frame => frame.Pixels));
        Assert.Equal(all.Frames.Skip(1).Select(frame => frame.Delay), later.Frames.Select(frame => frame.Delay));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            codec.DecodeFrames(source, new DecodeRequest { Frame = 3 }, later, TestContext.Current.CancellationToken)
        );
    }
}
