using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// Every file ported from libjpeg-turbo or RFC 6386 opens with its Origin header, and the notices carry both licences.
public sealed class PortedFileHeaderTests
{
    private const string LibjpegTurboTag = "3.1.4.1";

    private const string LibjpegTurbo = "https://github.com/libjpeg-turbo/libjpeg-turbo/blob/" + LibjpegTurboTag + "/src/";

    private const string Rfc6386 = "https://www.rfc-editor.org/rfc/rfc6386";

    private static readonly (string Path, string Origin, string Version)[] Ported =
    [
        ("IO/Compression/QmDecoder.cs", LibjpegTurbo + "jdarith.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegIdct.cs", LibjpegTurbo + "jidctint.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegIdct.Reduced.cs", LibjpegTurbo + "jidctred.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegIdct.Vector.cs", LibjpegTurbo + "jidctint.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegFdct.cs", LibjpegTurbo + "jfdctint.c", LibjpegTurboTag),
        ("Imaging/Codecs/Dct/JpegFdct.Vector.cs", LibjpegTurbo + "jfdctint.c", LibjpegTurboTag),
        ("Imaging/Pixels/JpegColor.cs", LibjpegTurbo + "jdcolor.c", LibjpegTurboTag),
        ("Imaging/Pixels/JpegColor.Vector.cs", LibjpegTurbo + "jdcolor.c", LibjpegTurboTag),
        ("Imaging/Pixels/JpegResample.cs", LibjpegTurbo + "jdsample.c", LibjpegTurboTag),
        ("Imaging/Pixels/JpegResample.Vector.cs", LibjpegTurbo + "jdsample.c", LibjpegTurboTag),
        ("IO/Compression/BoolDecoder.cs", Rfc6386, "RFC 6386 (November 2011)"),
        ("IO/Compression/BoolEncoder.cs", Rfc6386, "RFC 6386 (November 2011)"),
    ];

    [Fact]
    public void Every_ported_file_carries_its_origin()
    {
        string repository = Repository();
        var convictions = new List<string>();
        foreach ((string path, string origin, string version) in Ported)
        {
            string[] lines = [.. File.ReadLines(Path.Combine(repository, "src", "Darkraise", path)).Take(5)];
            string? fault =
                lines.Length < 5 ? $"{lines.Length} lines"
                : !lines[0].StartsWith($"// Origin: {origin}", StringComparison.Ordinal) ? $"line 1 is '{lines[0]}'"
                : lines[1] != $"// Version: {version}, ported to C#." ? $"line 2 is '{lines[1]}'"
                : !(
                    lines[2].StartsWith("// Licence: ", StringComparison.Ordinal)
                    && lines[2].EndsWith(" (THIRD-PARTY-NOTICES.md).", StringComparison.Ordinal)
                )
                    ? $"line 3 is '{lines[2]}'"
                : lines[3]
                != "// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use"
                    ? $"line 4 is '{lines[3]}'"
                : lines[4] != "// and public NuGet distribution." ? $"line 5 is '{lines[4]}'"
                : null;
            if (fault is not null)
                convictions.Add($"{path}: {fault}");
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions));

        string[] headings = [.. File.ReadLines(Path.Combine(repository, "THIRD-PARTY-NOTICES.md"))];
        Assert.Contains("## libjpeg-turbo", headings);
        Assert.Contains("## RFC 6386 reference code", headings);
    }

    private static string Repository() => Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));
}
