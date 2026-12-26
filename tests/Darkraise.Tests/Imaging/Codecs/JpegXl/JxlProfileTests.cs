using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// D5 and D6 with owner choice 1: Identify's profile is the embedded one (equal to djxl's original.icc) or the profile
// libjxl synthesises, compared with reference.icc under D6's tolerance when 0.11.2 wrote that reference, and tag by
// tag when an older libjxl did (the suite's synthesised references).
[Trait("Category", "Conformance")]
public sealed class JxlProfileTests
{
    public static TheoryData<string, string> Rows() => JxlIdentifyTests.Rows();

    [Theory]
    [MemberData(nameof(Rows))]
    public void Identify_gives_the_files_own_profile(string corpusName, string id)
    {
        var corpus = JxlCorpus.Load(corpusName);
        var row = corpus.Cases.Single(candidate => JxlCorpus.Id(candidate) == id);
        var file = corpus.Read(row, "input.jxl");
        if (file.Data is null)
            Assert.Skip(file.SkipReason!);

        var codec = new JpegXlCodec();
        using IByteSource source = ByteSource.FromMemory(file.Data);
        byte[] profile = Assert.IsType<byte[]>(
            codec.Identify(source, DecodeLimits.Default, TestContext.Current.CancellationToken).IccProfile
        );
        if (codec.ReadInfo(source, DecodeLimits.Default, TestContext.Current.CancellationToken).ColorEncoding.HasIccProfile)
        {
            Assert.Equal(corpus.Read(row, "original.icc").Data, profile);
            return;
        }

        byte[] reference = corpus.Read(row, "reference.icc").Data!;
        string? difference = JxlProfileComparison.WrittenByLibjxl0112(reference)
            ? JxlProfileComparison.Compare(profile, reference)
            : JxlProfileComparison.CompareTagByTag(profile, reference);
        Assert.True(difference is null, $"{id}: {difference}");
    }
}
