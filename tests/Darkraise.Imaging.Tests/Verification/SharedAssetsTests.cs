using System.Security.Cryptography;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

// darkfoto keeps its own copies of a few assets these tests also read (spec §3.4). Both repositories
// record the same hashes, so a regeneration on one side fails here until the other side follows.
public sealed class SharedAssetsTests
{
    [Fact]
    public void SharedAssets_MatchTheirRecordedHashes()
    {
        string root = VerificationAssets.Locate().Root;
        var lines = File.ReadAllLines(Path.Combine(root, "shared-assets.sha256"))
            .Where(l => l.Length > 0)
            .ToList();
        Assert.Equal(5, lines.Count);
        foreach (string line in lines)
        {
            string recorded = line[..64];
            string relative = line[66..];
            string actual = Convert.ToHexStringLower(
                SHA256.HashData(File.ReadAllBytes(Path.Combine(root, relative)))
            );
            Assert.True(
                recorded == actual,
                $"{relative} changed: recorded {recorded}, now {actual}. Update the copy and "
                    + "shared-assets.sha256 in both darkfoto and darkraise-framework."
            );
        }
    }
}
