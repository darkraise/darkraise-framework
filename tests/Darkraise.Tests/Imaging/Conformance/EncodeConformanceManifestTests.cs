using System.Globalization;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class EncodeConformanceManifestTests
{
    [Fact]
    public void WebP_has_no_pending_case()
    {
        var corpus = WebPEncodeCorpus.Load(VerificationAssets.Path("conformance/webp-encode"));

        Assert.NotEmpty(corpus.Cases);
        Assert.Empty(corpus.Cases.Where(c => c.Pending is not null).Select(c => c.Id));
    }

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

    [Fact]
    public void Gif_encode_manifest_covers_every_group()
    {
        string root = VerificationAssets.LocateRoot();
        string directory = Path.Combine(root, "conformance", "gif-encode");

        var corpus = GifEncodeCorpus.Load(directory);

        Assert.Equal(1, corpus.SchemaVersion);
        Assert.InRange(corpus.Cases.Count, 1, 400);
        string[] ids = corpus.Cases.Select(c => c.Id).ToArray();
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());

        var required = new List<string> { "colours-255", "colours-256", "colours-257", "two-colour", "transparent", "metadata" };
        foreach (string prefix in new[] { "photo", "colours257" })
        foreach (string quantizer in new[] { "mediancut", "wu" })
        foreach (string dither in new[] { "none", "floydsteinberg", "ordered" })
        foreach (int count in new[] { 2, 16, 256 })
            required.Add(string.Create(CultureInfo.InvariantCulture, $"{prefix}-{quantizer}-{dither}-{count}"));
        foreach (string name in new[] { "sprite", "exact-max", "clearing-opaque", "clearing-256" })
        foreach (string palette in new[] { "local", "global" })
            required.Add($"anim-{name}-{palette}");
        foreach (string id in required)
            Assert.True(ids.Contains(id, StringComparer.Ordinal), $"no case {id}");
        Assert.Contains(ids, id => id.StartsWith("size-", StringComparison.Ordinal));
        Assert.Contains(corpus.Cases, c => c.Exact);
        Assert.Contains(corpus.Cases, c => !c.Exact);
        var metadata = corpus.SourceOf(corpus.Cases.Single(c => c.Id == "metadata"));
        Assert.NotNull(metadata.Icc);
        Assert.NotNull(metadata.Xmp);

        // A file is present whether or not its LFS object is fetched: a checkout without LFS holds the pointer.
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in corpus.Sources)
        {
            Assert.NotEmpty(source.Frames);
            Assert.Equal(source.Frames.Count, source.DelaysMs.Count);
            named.UnionWith(source.Frames);
            foreach (string? block in new[] { source.Icc, source.Xmp })
            {
                if (block is not null)
                    named.Add(block);
            }
        }
        Assert.Equal(named.Order(StringComparer.Ordinal), corpus.Files.Order(StringComparer.Ordinal));
        foreach (var c in corpus.Cases)
        {
            Assert.Matches("^[0-9a-f]{64}$", c.Sha256);
            corpus.SourceOf(c);
            named.Add(c.Output);
        }
        foreach (string file in named)
            Assert.True(File.Exists(Path.Combine(directory, file)), $"missing file conformance/gif-encode/{file}");
        long bytes = 0;
        foreach (string sub in new[] { "cases", "references" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(directory, sub), "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
                Assert.True(named.Contains(relative), $"unnamed file conformance/gif-encode/{relative}");
                bytes += new FileInfo(file).Length;
            }
        }
        Assert.InRange(bytes, 1, 4L * 1024 * 1024);

        var asset = AssetRegister.Load(Path.Combine(root, "register.json")).ById("conformance.gif-encode");
        Assert.Equal(AssetGate.Commit, asset.Gate);
        Assert.Equal(AssetStorage.Lfs, asset.Storage);
    }

    private static readonly Lazy<WebPEncodeCorpus> WebPCorpus = new(() =>
        WebPEncodeCorpus.Load(Path.Combine(VerificationAssets.LocateRoot(), "conformance", "webp-encode"))
    );

    // Contracts' case groups of conformance/webp-encode, by id prefix.
    public static TheoryData<string> WebPGroups()
    {
        var groups = new TheoryData<string>();
        foreach (string size in new[] { "1x1", "7x3", "33x65" })
            groups.Add($"size-{size}-");
        foreach (string mode in new[] { "lossy", "lossless" })
        foreach (int quality in new[] { 0, 25, 50, 75, 90, 100 })
            groups.Add(string.Create(CultureInfo.InvariantCulture, $"photo-{mode}-q{quality}-m"));
        groups.Add("pal2-");
        groups.Add("pal256-");
        groups.Add("alpha-");
        groups.Add("exact-0-");
        groups.Add("exact-1-");
        foreach (string animation in new[] { "sprite", "pan", "clear", "identical", "allsame", "cropped-first" })
        foreach (int distance in new[] { 0, 1, 3 })
            groups.Add(string.Create(CultureInfo.InvariantCulture, $"anim-{animation}-k{distance}"));
        groups.Add("meta-");
        groups.Add("rgba-bgra-");
        return groups;
    }

    [Theory]
    [MemberData(nameof(WebPGroups))]
    public void WebP_groups_have_cases(string prefix)
    {
        var corpus = WebPCorpus.Value;

        Assert.Contains(corpus.Cases, c => c.Id.StartsWith(prefix, StringComparison.Ordinal));
        foreach (var c in corpus.Cases)
        {
            if (c.Pending is { } pending)
                Assert.Matches("^webp-codec#2: Task (23|25|26|27|28)$", pending);
        }
    }

    [Fact]
    public void WebP_encode_corpus_is_consistent()
    {
        string root = VerificationAssets.LocateRoot();
        string directory = Path.Combine(root, "conformance", "webp-encode");
        var corpus = WebPCorpus.Value;

        Assert.Equal(1, corpus.SchemaVersion);
        Assert.InRange(corpus.Cases.Count, 1, 600);
        string[] ids = corpus.Cases.Select(c => c.Id).ToArray();
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        foreach (string mode in new[] { "lossy", "lossless" })
        foreach (int effort in Enumerable.Range(0, 7))
        {
            string id = string.Create(CultureInfo.InvariantCulture, $"photo-{mode}-q75-m{effort}");
            Assert.True(ids.Contains(id, StringComparer.Ordinal), $"no case {id}");
        }
        Assert.Contains("anim-allsame-k0", ids);
        Assert.Contains("anim-cropped-first-k0", ids);

        var named = new HashSet<string>(corpus.Files, StringComparer.Ordinal);
        foreach (var c in corpus.Cases)
        {
            Assert.Matches("^[0-9a-f]{64}$", c.Sha256);
            Assert.InRange(c.Orientation, 1, 8);
            Assert.Contains(c.Format, new[] { "Rgba8", "Bgra8" });
            Assert.Equal(c.Sources.Count > 1, c.DurationsMs is not null);
            Assert.True(c.DurationsMs is null || c.DurationsMs.Count == c.Sources.Count, c.Id);
            foreach (string file in c.Files)
                Assert.True(named.Contains(file), $"{c.Id}: {file} is not in files");
            named.Add(c.Output);
        }
        foreach (string file in named)
            Assert.True(File.Exists(Path.Combine(directory, file)), $"missing file conformance/webp-encode/{file}");
        long bytes = 0;
        foreach (string sub in new[] { "sources", "references" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(directory, sub), "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
                Assert.True(named.Contains(relative), $"unnamed file conformance/webp-encode/{relative}");
                bytes += new FileInfo(file).Length;
            }
        }
        Assert.InRange(bytes, 1, 8L * 1024 * 1024);

        var asset = AssetRegister.Load(Path.Combine(root, "register.json")).ById("conformance.webp-encode");
        Assert.Equal(AssetGate.Commit, asset.Gate);
        Assert.Equal(AssetStorage.Lfs, asset.Storage);
    }
}
