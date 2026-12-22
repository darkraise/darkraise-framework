using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// Both TIFF sets through a registry that holds TiffCodec, which the default registry does not hold yet. A row of one
// page that the codec decodes (chunky strips in no compression, PackBits, LZW or Deflate, neither YCbCr nor Lab) runs
// with its pending mark set aside, so it must match libtiff; every other row runs as ConformanceTests runs it. The
// push run leaves the class out: ConformanceTests runs the same rows there.
[Trait("Category", "Corpus")]
public sealed class TiffCorpusTests
{
    private static readonly CodecRegistry Registry = new CodecRegistryBuilder().Add(new TiffCodec()).Build();

    private static readonly Lazy<VerificationAssets> Assets = new(VerificationAssets.Locate);

    private static readonly ConformanceGates Gates = ConformanceGates.Parse(
        Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES")
    );

    public static TheoryData<string, string> Rows() => TiffCorpus.Rows(_ => true);

    [Theory]
    [MemberData(nameof(Rows))]
    public void A_row_agrees_with_libtiff(string set, string id)
    {
        ConformanceCase row = TiffCorpus.Case(set, id);
        if (row.Outcome == "decode" && Decoded(set, row))
            row = row with { Pending = null };

        ConformanceVerdict verdict = ConformanceRunner.Evaluate(
            Registry,
            row,
            VerificationAssets.Path(Path.Combine("conformance", set)),
            Assets.Value.Tolerances,
            Assets.Value.Register.ById($"conformance.{set}").Gate,
            Gates
        );
        switch (verdict)
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }

    // Read from the row's file, because the public files' groups do not name their layout. A file that is not there,
    // or not yet fetched, is left to the runner, which skips or fails it.
    private static bool Decoded(string set, ConformanceCase row)
    {
        string path = TiffCorpus.PathOf(set, row.Input);
        if (row.Frames is not null || !File.Exists(path))
            return false;
        try
        {
            using IByteSource source = ByteSource.FromFile(path);
            TiffChain chain = TiffChain.Read(source, DecodeLimits.Default, CancellationToken.None);
            TiffPage page = TiffPage.Read(chain.Reader, chain.First, 0, DecodeLimits.Default);
            return !page.Tiled
                && !page.Planar
                && page.Compression is 1 or 5 or 8 or 32773 or 32946
                && page.Model is not (TiffModel.YCbCr or TiffModel.Lab);
        }
        catch (FileFormatException)
        {
            return false;
        }
    }
}
