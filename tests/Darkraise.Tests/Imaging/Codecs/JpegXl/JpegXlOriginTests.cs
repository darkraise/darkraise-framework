using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// JPEG XL D14: every C# file of the JPEG XL codec and of the metadata module's JPEG XL folder is in
// PortedFileHeaderTests.Ported, which checks its origin header and notices, or stands in Written with the reason it
// ports nothing, so a new file with neither fails.
public sealed class JpegXlOriginTests
{
    private static readonly string[] Folders = ["Imaging/Codecs/JpegXl", "Imaging/Metadata/Jxl"];

    private static readonly Dictionary<string, string> Written = new()
    {
        ["Imaging/Codecs/JpegXl/Bitstream/JxlBitReader.cs"] = "an LSB-first bit reader written from ISO/IEC 18181-1 §B",
        ["Imaging/Codecs/JpegXl/Bitstream/JxlFields.cs"] = "the bundle field reader, written from ISO/IEC 18181-1 §A",
        ["Imaging/Codecs/JpegXl/Bitstream/JxlReadLimits.cs"] = "the limits record the shared readers take",
        ["Imaging/Codecs/JpegXl/Container/JxlBoxes.cs"] = "the box walk, written from ISO/IEC 18181-2 §9",
        ["Imaging/Codecs/JpegXl/Container/JxlCodestream.cs"] = "the codestream's parts read as one run of bytes",
        ["Imaging/Codecs/JpegXl/Encoding/Bitstream/JxlTokenBuffer.cs"] = "the token list of one section",
        ["Imaging/Codecs/JpegXl/Encoding/JxlEncodeSession.cs"] = "the encode session over the ported frame encoder",
        ["Imaging/Codecs/JpegXl/Encoding/Modular/JxlModularStream.cs"] = "one modular stream's channels and tree contexts",
        ["Imaging/Codecs/JpegXl/Encoding/Simd/JxlFloat8.cs"] = "Highway's float operations as one eight-lane .NET vector",
        ["Imaging/Codecs/JpegXl/Encoding/VarDct/JxlXybImage.cs"] = "three float planes padded to whole blocks",
        ["Imaging/Codecs/JpegXl/Frames/JxlDecodeBudget.cs"] = "the running MaxDecompressedBytes total of D10",
        ["Imaging/Codecs/JpegXl/JpegXlCodec.cs"] = "the codec's public surface over the ported readers",
        ["Imaging/Codecs/JpegXl/JpegXlColorEncoding.cs"] = "the public colour encoding record",
        ["Imaging/Codecs/JpegXl/JpegXlEncoderOptions.cs"] = "the public encoder options",
        ["Imaging/Codecs/JpegXl/JpegXlExtraChannel.cs"] = "the public decoded extra channel",
        ["Imaging/Codecs/JpegXl/JpegXlExtraChannelInfo.cs"] = "the public extra channel record",
        ["Imaging/Codecs/JpegXl/JpegXlInfo.cs"] = "the public ReadInfo record",
        ["Imaging/Codecs/JpegXl/JxlCheckpoints.cs"] = "the named cancellation checks of D11",
        ["Imaging/Codecs/JpegXl/Simd/JxlLanes.cs"] = "Highway's float operations as .NET vector lanes (D13)",
        ["Imaging/Codecs/JpegXl/Simd/JxlSimd.cs"] = "the kernels' vector width, forcible per thread (D13)",
        ["Imaging/Metadata/Jxl/JxlHeaderWriter.cs"] = "the metadata module's header rewrite, written from ISO/IEC 18181-1",
        ["Imaging/Metadata/Jxl/JxlMetadataLimits.cs"] = "MetadataLimits mapped to the shared readers' limits",
    };

    [Fact]
    public void Every_file_is_ported_with_its_header_or_written_here()
    {
        string source = Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", "..", "src", "Darkraise"));
        var ported = PortedFileHeaderTests.Ported.Select(row => row.Path).ToHashSet(StringComparer.Ordinal);
        var convictions = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string folder in Folders)
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(source, folder), "*.cs", SearchOption.AllDirectories))
            {
                string path = Path.GetRelativePath(source, file).Replace('\\', '/');
                seen.Add(path);
                if (ported.Contains(path) && Written.ContainsKey(path))
                    convictions.Add($"{path}: in Ported and in Written");
                else if (!ported.Contains(path) && !Written.ContainsKey(path))
                    convictions.Add($"{path}: neither in PortedFileHeaderTests.Ported nor in Written");
            }
        }

        convictions.AddRange(Written.Keys.Where(path => !seen.Contains(path)).Select(path => $"{path}: in Written, not on disk"));
        Assert.True(convictions.Count == 0, string.Join("\n", convictions));
        Assert.True(seen.Count >= 9, $"{seen.Count} files scanned");
    }
}
