using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Testing;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

public class RawCorpusTests
{
    [Fact]
    public void Every_reference_has_the_samples_its_header_names()
    {
        int references = 0;
        foreach (RawCorpusCase sample in RawCorpusCase.All)
        {
            foreach (RawReference reference in sample.References.Where(reference => reference.Stage != "facts"))
            {
                RawStage stage = reference.Read();
                Assert.Equal(stage.Width * stage.Height * stage.Channels * (stage.IsFloat ? 4 : 2), stage.Data.Length);
                references++;
            }

            Assert.Equal(sample.Refuse, sample.References.Count == 0);
        }

        Assert.True(references >= 95, $"{references} references");
    }

    [Fact]
    public void No_reference_allows_more_than_the_corpus_may()
    {
        double most = VerificationAssets.Locate().Tolerances.For("conformance", "raw-dng", BitDepth.Sixteen).MaxPerChannelDelta;

        Assert.Equal(most, RawCorpusCase.All.SelectMany(sample => sample.References).Max(reference => reference.Tolerance));
    }

    [Fact]
    public void An_uncompressed_case_stores_the_samples_of_its_reference()
    {
        RawCorpusCase sample = RawCorpusCase.Get("none-16-le");

        Assert.Equal(sample.Read("samples").Integers.ToArray(), sample.StoredSamples());
        Assert.Equal(96 * 80, RawCorpusCase.Get("levels-float32").StoredFloats().Length);
    }

    [Theory]
    [InlineData(new byte[] { 0, 1, 1, 2 }, true)]
    [InlineData(new byte[] { 1, 0, 2, 1 }, true)]
    [InlineData(new byte[] { 1, 2, 0, 1 }, true)]
    [InlineData(new byte[] { 2, 1, 1, 0 }, true)]
    [InlineData(new byte[] { 0, 1, 2, 1 }, false)]
    [InlineData(new byte[] { 0, 1, 1, 0 }, false)]
    public void Only_the_four_arrangements_are_bayer(byte[] colors, bool bayer) =>
        Assert.Equal(bayer, new RawMosaic(2, 2, colors).IsBayer);

    [Fact]
    public void A_mosaic_repeats_on_both_sides_of_its_origin()
    {
        var mosaic = new RawMosaic(2, 2, [0, 1, 1, 2]);

        Assert.Equal(1, mosaic.ColorAt(-1, 2));
        Assert.Equal(2, mosaic.ColorAt(-1, -3));
    }

    // dng_validate gives the picture of the same samples stored without the trim.
    [Fact]
    public void A_trimmed_picture_keeps_its_pattern_at_the_new_corner()
    {
        byte[] samples = Darkraise.Imaging.Codecs.CodecBuffers.Rent(4 * 3 * 2);
        var whole = new RawPicture(samples, 0, 8, 4, 3, 1, new RawMosaic(2, 2, [0, 1, 1, 2]));
        for (int y = 0; y < 3; y++)
        {
            for (int x = 0; x < 4; x++)
                whole.Row(y)[x] = (ushort)(10 * y + x);
        }

        using RawPicture part = whole.Trim(new RectI(1, 1, 2, 2));

        Assert.Equal([11, 12], part.Row(0).ToArray());
        Assert.Equal([21, 22], part.Row(1).ToArray());
        Assert.Equal(0, part.Mosaic!.ColorAt(0, 0));
        Assert.Throws<ObjectDisposedException>(() => whole.Row(0).Length);
    }
}
