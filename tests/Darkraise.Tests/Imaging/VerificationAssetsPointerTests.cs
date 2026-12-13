using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests;

public sealed class VerificationAssetsPointerTests
{
    private const string Pointer =
        "version https://git-lfs.github.com/spec/v1\n"
        + "oid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\n"
        + "size 12345\n";

    [Fact]
    public void Path_of_a_pointer_file_throws_asset_not_fetched()
    {
        string relative = $"pointer-probe-{Guid.NewGuid():N}.bin";
        string full = System.IO.Path.Combine(VerificationAssets.LocateRoot(), relative);
        File.WriteAllText(full, Pointer);
        try
        {
            var error = Assert.Throws<MissingAssetException>(() => VerificationAssets.Path(relative));
            Assert.Equal(
                $"asset not fetched: tests/assets/verification/{relative} — run git lfs pull --include tests/assets/verification/{relative}",
                error.Message
            );
        }
        finally
        {
            File.Delete(full);
        }
    }

    [Fact]
    public void Path_of_a_real_file_returns_it()
    {
        string path = VerificationAssets.Path("register.json");
        Assert.EndsWith("register.json", path);
    }
}
