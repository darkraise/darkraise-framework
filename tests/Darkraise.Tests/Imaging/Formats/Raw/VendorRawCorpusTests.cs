using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using Darkraise.Tests.Imaging.Formats.Raw.MediumFormat;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// Every cut of conformance/raw-vendor-<part>, found by its content as RawDecoder finds a file.
public class VendorRawCorpusTests
{
    // The cuts whose samples only a decoder of Formats/Raw/LibRaw reads.
    private static readonly HashSet<string> s_laterParts = ["libraw", "crx"];

    private static readonly string[] s_parts =
    [
        "canon",
        "nikon-sony",
        "fujifilm",
        "compact",
        "medium",
        "gopro",
        "legacy",
        "sigma",
        "libraw",
        "crx",
    ];

    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach (string part in s_parts)
            {
                // The reader refuses the levels of a camera of 14 bits in a stream of 8, which CrxCorpusTests decodes.
                foreach (VendorCase item in VendorCase.Load(part).Where(item => item.Id != "canon-powershot-sx70-hs--one-plane"))
                    cases.Add(part, item.Id);
            }

            return cases;
        }
    }

    [Fact]
    public void Every_part_is_listed() => Assert.Equal(s_parts.Order(), VendorCorpusTests.Parts.Select(row => row.Data).Order());

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_cut_has_the_samples_and_the_facts_of_the_reference(string part, string id)
    {
        Assert.SkipUnless(LaterFolder.IsPresent || !s_laterParts.Contains(part), "The build has none of LibRaw's decoders.");
        LaterFolder.SkipWithout(id);
        VendorCase item = Assert.Single(VendorCase.Load(part), item => item.Id == id);
        using IByteSource source = item.Open();
        IRawFormatReader reader = RawFormats.Resolve(source);
        using RawFrame frame = reader.ReadFrame(source, CameraStream.Context(workers: 4));

        item.AssertSamples(frame);
        // The derived streams of this part keep the facts of the camera they were made from.
        if (part != "crx" || !id.Contains("--", StringComparison.Ordinal))
            VendorReference.AssertFacts(item, frame);

        RawFrameFacts facts = frame.Facts;
        if (facts.PictureCorrections.Count == 0)
            Assert.Equal(new SizeI(facts.Crop.Width, facts.Crop.Height), reader.ReadSize(source, CameraStream.Context()));
        if (reader is PhaseOneReader)
        {
            using RawPicture picture = MediumCorpusTests.Corrected(frame, workers: 4);
            item.AssertCorrected(picture);
        }
    }
}
