using Darkraise.Imaging.Testing;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

public class CddlHeaderTests
{
    // The folder is the only one with code under this licence, and each of its files has to say so.
    [Fact]
    public void Every_file_of_the_folder_names_its_origin_and_licence()
    {
        string root = Path.Combine(VerificationAssets.LocateRoot(), "..", "..", "..");
        string[] files = Directory.GetFiles(Path.Combine(root, "src/Darkraise/Imaging/Formats/Raw/LibRaw"), "*.cs");

        Assert.NotEmpty(files);
        Assert.Empty(files.Where(file => !HasHeader([.. File.ReadLines(file).Take(3)])).Select(Path.GetFileName));
    }

    private static bool HasHeader(string[] lines) =>
        lines is [var origin, var version, var licence]
        && origin.StartsWith("// Origin: https://www.libraw.org LibRaw/", StringComparison.Ordinal)
        && version.StartsWith("// Version: ", StringComparison.Ordinal)
        && licence.StartsWith("// Licence: ", StringComparison.Ordinal)
        && licence.Contains("CDDL-1.0 of its two licences", StringComparison.Ordinal);
}
