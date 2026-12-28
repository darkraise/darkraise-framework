using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// D2 and A8: every C# file of the AVIF codec and the shared HEIF layer opens with its origin header or stands in
// Original with the reason it ports nothing, so a new file with neither fails. PortedFileHeaderTests checks each header's
// form and notices.
public sealed class AvifPortOriginTests
{
    private static readonly string[] Folders = ["Imaging/Codecs/Avif", "Imaging/Codecs/Heif"];

    private static readonly Dictionary<string, string> Original = new()
    {
        ["Imaging/Codecs/Avif/Av1/Av1Picture.cs"] = "plane and picture holders shaped for this codec's allocation hook",
        ["Imaging/Codecs/Avif/Av1/Av1Rows.cs"] = "a loop over rows on several threads",
        ["Imaging/Codecs/Avif/Av1/Decoding/DecodedFrame.cs"] = "records of a frame and of what the frames behind it need",
        ["Imaging/Codecs/Avif/Av1/Decoding/InterModes.cs"] = "enums of the specification's modes",
        ["Imaging/Codecs/Avif/Av1/Decoding/MotionVector.cs"] = "a pair of numbers",
        ["Imaging/Codecs/Avif/AvifCheckpoints.cs"] = "the codec's cancellation sites, a contract of this framework",
        ["Imaging/Codecs/Avif/AvifCodec.cs"] = "the IImageCodec entry points that join the ported parts",
        ["Imaging/Codecs/Avif/AvifEncoderOptions.cs"] = "the framework's public encode options",
        ["Imaging/Codecs/Avif/AvifMatrix.cs"] = "a public enum of CICP matrix code points",
        ["Imaging/Codecs/Avif/AvifPushSession.cs"] = "the framework's push-encode session over the ported writers",
        ["Imaging/Codecs/Heif/HeifDecodeBudget.cs"] = "the MaxDecompressedBytes ledger of this framework's limits",
        ["Imaging/Codecs/Heif/HeifImageDescription.cs"] = "records of what the ported reader finds",
        ["Imaging/Codecs/Heif/HeifTransforms.cs"] = "a record of the clean aperture and orientation",
        ["Imaging/Codecs/Heif/YuvPlanes.cs"] = "the decoded-planes record the shared layer's contract passes",
    };

    [Fact]
    public void Every_file_has_an_origin_header_or_a_reason()
    {
        string source = Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", "..", "src", "Darkraise"));
        var convictions = new List<string>();
        var seen = new HashSet<string>();
        foreach (string folder in Folders)
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(source, folder), "*.cs", SearchOption.AllDirectories))
            {
                string path = Path.GetRelativePath(source, file).Replace('\\', '/');
                seen.Add(path);
                bool header = File.ReadLines(file).FirstOrDefault()?.StartsWith("// Origin: ", StringComparison.Ordinal) == true;
                if (header && Original.ContainsKey(path))
                    convictions.Add($"{path}: has an origin header and stands in Original");
                else if (!header && !Original.ContainsKey(path))
                    convictions.Add($"{path}: no origin header and no reason in Original");
            }
        }

        convictions.AddRange(
            Original.Keys.Where(path => !seen.Contains(path)).Select(path => $"{path}: in Original, not on disk")
        );
        Assert.True(convictions.Count == 0, string.Join("\n", convictions));
        Assert.True(seen.Count >= 80, $"{seen.Count} files scanned");
    }
}
