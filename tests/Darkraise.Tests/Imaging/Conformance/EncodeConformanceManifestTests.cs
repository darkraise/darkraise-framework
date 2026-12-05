using Darkraise.Imaging.Codecs.Png;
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

    private static readonly (PngColorType Type, int Depth)[] LegalForms =
    [
        (PngColorType.Gray, 1),
        (PngColorType.Gray, 2),
        (PngColorType.Gray, 4),
        (PngColorType.Gray, 8),
        (PngColorType.Gray, 16),
        (PngColorType.Rgb, 8),
        (PngColorType.Rgb, 16),
        (PngColorType.Palette, 1),
        (PngColorType.Palette, 2),
        (PngColorType.Palette, 4),
        (PngColorType.Palette, 8),
        (PngColorType.GrayAlpha, 8),
        (PngColorType.GrayAlpha, 16),
        (PngColorType.Rgba, 8),
        (PngColorType.Rgba, 16),
    ];

    // Every form spec section 5's automatic choice can write: each gray and palette depth, palette with tRNS, RGB with
    // and without a key at both depths, gray-alpha and RGBA at both depths.
    private static readonly PngWrittenForm[] AutomaticForms =
    [
        new(PngColorType.Gray, 1, false),
        new(PngColorType.Gray, 2, false),
        new(PngColorType.Gray, 4, false),
        new(PngColorType.Gray, 8, false),
        new(PngColorType.Gray, 16, false),
        new(PngColorType.Palette, 1, false),
        new(PngColorType.Palette, 2, false),
        new(PngColorType.Palette, 8, false),
        new(PngColorType.Palette, 4, true),
        new(PngColorType.Rgb, 8, false),
        new(PngColorType.Rgb, 16, false),
        new(PngColorType.Rgb, 8, true),
        new(PngColorType.Rgb, 16, true),
        new(PngColorType.GrayAlpha, 8, false),
        new(PngColorType.GrayAlpha, 16, false),
        new(PngColorType.Rgba, 8, false),
        new(PngColorType.Rgba, 16, false),
    ];

    [Fact]
    public void PngEncode_GuardCoversForms()
    {
        string root = VerificationAssets.LocateRoot();
        string directory = Path.Combine(root, "conformance", "png-encode");

        var corpus = PngEncodeCorpus.Load(directory);

        Assert.Equal(1, corpus.SchemaVersion);
        Assert.InRange(corpus.Cases.Count, 1, 600);
        string[] ids = corpus.Cases.Select(c => c.Id).ToArray();
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());

        // A file is present whether or not its LFS object is fetched: a checkout without LFS holds the pointer.
        var named = new HashSet<string>(corpus.Sources, StringComparer.Ordinal);
        foreach (var c in corpus.Cases)
        {
            Assert.NotNull(c.Sha256);
            Assert.Contains(c.HashMode, new[] { "file", "inflated" });
            Assert.NotNull(c.Written);
            Assert.Equal($"references/{c.Id}.png", c.Output);
            var frames = PngEncodeCorpus.FrameFiles(directory, c.Source);
            Assert.True(frames.Count > 0, $"{c.Id}: no {c.Source}-0.pam");
            Assert.Equal(c.DelaysMs?.Count ?? 1, frames.Count);
            named.UnionWith(frames);
            named.Add(c.Output);
            foreach (string? block in new[] { c.Icc, c.Exif, c.Xmp })
            {
                if (block is not null)
                    named.Add(block);
            }
        }
        foreach (string file in named)
            Assert.True(File.Exists(Path.Combine(directory, file)), $"missing file conformance/png-encode/{file}");
        foreach (string sub in new[] { "cases", "references" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(directory, sub), "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
                Assert.True(named.Contains(relative), $"unnamed file conformance/png-encode/{relative}");
            }
        }

        foreach (bool interlace in new[] { false, true })
        {
            var cases = corpus.Cases.Where(c => c.Interlace == interlace).ToArray();
            foreach (var (type, depth) in LegalForms)
                Assert.True(
                    cases.Any(c => c.Written!.ColorType == type && c.Written.BitDepth == depth),
                    $"no case writes {type} {depth} with interlace {interlace}"
                );
            Assert.True(
                cases.Any(c => c.Written is { ColorType: PngColorType.Palette, Trns: true }),
                $"no palette with tRNS, interlace {interlace}"
            );
            foreach (int depth in new[] { 8, 16 })
                Assert.True(
                    cases.Any(c =>
                        c.Written is { ColorType: PngColorType.Gray or PngColorType.Rgb, Trns: true } w && w.BitDepth == depth
                    ),
                    $"no {depth}-bit tRNS key, interlace {interlace}"
                );
        }
        var automatic = corpus.Cases.Where(c => c.ColorType is null && c.BitDepth is null).Select(c => c.Written).ToHashSet();
        foreach (var form in AutomaticForms)
            Assert.True(automatic.Contains(form), $"no automatic case writes {form}");
        Assert.Contains(corpus.Cases, c => c.DelaysMs is { Count: 3 } && c.LoopCount is not null);
        Assert.Contains(corpus.Cases, c => c is { Icc: not null, Exif: not null, Xmp: not null });

        var asset = AssetRegister.Load(Path.Combine(root, "register.json")).ById("conformance.png-encode");
        Assert.Equal(AssetGate.Commit, asset.Gate);
        Assert.Equal(AssetStorage.Lfs, asset.Storage);
    }
}
