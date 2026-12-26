using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.Imaging.Formats.Raw.Nikon;
using Darkraise.Imaging.Formats.Raw.Olympus;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.Imaging.Formats.Raw.Pentax;
using Darkraise.Imaging.Formats.Raw.Samsung;
using Darkraise.Imaging.Formats.Raw.Sony;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

// The colour a reader finds for its camera by the name in the file, against LibRaw's.
public class VendorColorCorpusTests
{
    private static readonly IRawFormatReader[] s_readers =
    [
        new CanonCr2Reader(),
        new CanonCrwReader(),
        new NikonReader(),
        new SonyReader(),
        new OlympusOrfReader(),
        new PanasonicRw2Reader(),
        new PentaxPefReader(),
        new SamsungSrwReader(),
    ];

    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach (string part in (string[])["canon", "compact", "nikon-sony"])
            {
                foreach (VendorCase item in VendorCase.Load(part))
                    cases.Add(part, item.Id);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_matrix_and_the_daylight_gains_are_the_references(string part, string id)
    {
        Assert.SkipUnless(CameraTable.TryFind("Kodak", "PIXPRO AZ901", out _), "The build has no rows of LibRaw's table.");
        VendorCase item = Assert.Single(VendorCase.Load(part), row => row.Id == id);
        using IByteSource source = item.Open();
        RawFileKind kind = RawSniffer.IdentifyRaw(source);
        IRawFormatReader reader = Assert.Single(s_readers, reader => reader.Kinds.Contains(kind));

        RawCameraColor color = reader.ReadColor(source, CameraStream.Context());

        AssertNear("rgbCam", color.RgbCam);
        AssertNear("preMul", color.PreMul);

        void AssertNear(string fact, float[] actual)
        {
            double[] expected = [.. item.Facts.GetProperty(fact).EnumerateArray().Select(value => value.GetDouble())];
            Assert.Equal(expected.Length, actual.Length);
            for (int i = 0; i < expected.Length; i++)
                Assert.Equal(expected[i], actual[i], 1e-5);
        }
    }
}
