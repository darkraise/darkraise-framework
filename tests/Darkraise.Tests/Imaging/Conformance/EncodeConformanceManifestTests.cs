using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class EncodeConformanceManifestTests
{
    [Fact]
    public void Manifest_is_consistent()
    {
        string root = VerificationAssets.LocateRoot();
        string directory = Path.Combine(root, "conformance", "jpeg-encode");

        var manifest = EncodeConformanceManifest.Load(directory);

        Assert.Equal(1, manifest.SchemaVersion);
        Assert.NotEmpty(manifest.Cases);
        string[] ids = manifest.Cases.Select(c => c.Id).ToArray();
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());

        // A file is present whether or not its LFS object is fetched: a checkout without LFS holds the pointer.
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in manifest.Sources)
            named.Add(source.File);
        foreach (var c in manifest.Cases)
        {
            named.Add(c.Source);
            named.Add(c.Expected);
            Assert.Equal($"references/{c.Id}.jpg", c.Expected);
            if (c.Metadata is { } metadata)
            {
                foreach (string? block in new[] { metadata.Exif, metadata.Xmp, metadata.Icc, metadata.Iptc })
                {
                    if (block is not null)
                        named.Add(block);
                }
            }
        }
        foreach (string file in named)
            Assert.True(File.Exists(Path.Combine(directory, file)), $"missing file conformance/jpeg-encode/{file}");
        foreach (string sub in new[] { "cases", "references" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(directory, sub), "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
                Assert.True(named.Contains(relative), $"unnamed file conformance/jpeg-encode/{relative}");
            }
        }

        var asset = AssetRegister.Load(Path.Combine(root, "register.json")).ById("conformance.jpeg-encode");
        Assert.Equal(AssetGate.Commit, asset.Gate);
        Assert.Equal(AssetStorage.Lfs, asset.Storage);
    }
}
