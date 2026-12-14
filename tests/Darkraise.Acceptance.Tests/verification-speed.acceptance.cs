using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Acceptance.Tests;

// Acceptance tests of the verification-speed spec's C# statement A10, written from its text. Its second half, a focused
// run with assets unfetched, is in tools/tests/test_verification_speed_qa_acceptance.py.
public sealed class VerificationSpeedAcceptance
{
    private const string Pointer =
        "version https://git-lfs.github.com/spec/v1\n"
        + "oid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\n"
        + "size 12345\n";

    private static string RelativeToAssets(string file) => Path.GetRelativePath(VerificationAssets.LocateRoot(), file);

    [Fact]
    public void a10_a_pointer_file_read_through_VerificationAssets_Path_fails_with_asset_not_fetched_naming_the_path()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("verification-speed-");
        try
        {
            string file = Path.Combine(directory.FullName, "pointer.bin");
            File.WriteAllText(file, Pointer);
            string relative = RelativeToAssets(file);

            Exception thrown = Assert.ThrowsAny<Exception>(() => VerificationAssets.Path(relative));

            Assert.Contains("asset not fetched:", thrown.Message, StringComparison.Ordinal);
            Assert.Contains(relative.Replace('\\', '/'), thrown.Message, StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void a10_a_fetched_file_and_a_pointer_free_register_resolve_without_error()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("verification-speed-");
        try
        {
            string file = Path.Combine(directory.FullName, "real.bin");
            File.WriteAllBytes(file, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A]);

            Assert.Equal(file, Path.GetFullPath(VerificationAssets.Path(RelativeToAssets(file))));
            Assert.True(File.Exists(VerificationAssets.Path("register.json")));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
