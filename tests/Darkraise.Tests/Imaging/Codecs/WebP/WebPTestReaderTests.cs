using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// WebPTestReader against a hand-built animation whose structure the builder records.
public sealed class WebPTestReaderTests
{
    [Fact]
    public void Lists_chunks_and_frames()
    {
        // A 5x3 VP8L image: a subtract-green transform, 4 colour-cache bits, one group of lone-symbol codes.
        byte[] lossless = new Vp8LTestStream()
            .Header(5, 3)
            .Bit(true)
            .Bits(2, 2)
            .Bit(false)
            .Bit(true)
            .Bits(4, 4)
            .Bit(false)
            .TrivialGroup(green: 40, red: 30, blue: 20, alpha: 255)
            .ToArray();
        var builder = new WebPStreamBuilder()
            .Vp8X(8, 6, animation: true, alpha: true)
            .Anim(3)
            .BeginAnmf(0, 0, 5, 3, 100)
            .Chunk("VP8L", lossless)
            .EndAnmf()
            .BeginAnmf(2, 2, 4, 4, 250, blend: false, dispose: true)
            .Alph()
            .Vp8(4, 4)
            .EndAnmf();

        WebPListing listing = WebPTestReader.List(builder.Build());

        Assert.Equal((8, 6), (listing.CanvasWidth, listing.CanvasHeight));
        Assert.Equal(0x12u, listing.VP8XFlags);
        Assert.Equal(3, listing.LoopCount);
        Assert.Equal(
            builder.Chunks.Select(chunk => new WebPListedChunk(chunk.FourCc, chunk.Header, (int)chunk.Size)),
            listing.Chunks
        );
        Assert.Equal(
            [
                new WebPListedFrame(0, 0, 5, 3, 100, true, false, true, false, 4, 4, 1),
                new WebPListedFrame(2, 2, 4, 4, 250, false, true, false, true, 0, 0, 0),
            ],
            listing.Frames
        );
    }

    [Fact]
    public void A_still_has_no_loop_count_or_flags()
    {
        byte[] file = new WebPStreamBuilder().Chunk("VP8L", WebPDecodeTests.Solid(2, 2, (1, 2, 3, 255))).Build();

        WebPListing listing = WebPTestReader.List(file);

        Assert.Equal(0u, listing.VP8XFlags);
        Assert.Null(listing.LoopCount);
        Assert.Equal(new WebPListedFrame(0, 0, 2, 2, 0, false, false, true, false, 0, 0, 1), Assert.Single(listing.Frames));
    }
}
