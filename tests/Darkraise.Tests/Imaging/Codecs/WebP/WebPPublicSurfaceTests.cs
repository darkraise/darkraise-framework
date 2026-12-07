using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// The old container reader and animation writer are gone: WebP's public surface is the codec and its options.
public sealed class WebPPublicSurfaceTests
{
    private static readonly string[] RemovedTypes = ["WebPContainer", "WebPContainerInfo", "WebPFrame", "WebPAnimationWriter"];

    [Fact]
    public void Only_codec_and_options_are_public()
    {
        string[] exported =
        [
            .. typeof(WebPCodec)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace is "Darkraise.Imaging.Codecs.WebP" or "Darkraise.Imaging.Formats.WebP")
                .Select(t => t.FullName!)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(["Darkraise.Imaging.Codecs.WebP.WebPCodec", "Darkraise.Imaging.Codecs.WebP.WebPEncoderOptions"], exported);
    }

    [Fact]
    public void Changelog_names_the_replacement()
    {
        string root = Path.GetFullPath(Path.Combine(VerificationAssets.LocateRoot(), "..", "..", ".."));
        string[] lines = File.ReadAllLines(Path.Combine(root, "CHANGELOG.md"));
        int first = Array.FindIndex(lines, l => l.StartsWith("## ", StringComparison.Ordinal));
        int next = Array.FindIndex(lines, first + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
        string[] section = lines[first..(next < 0 ? lines.Length : next)];
        int removed = Array.IndexOf(section, "### Removed");
        Assert.True(removed >= 0, "the first version section has no ### Removed heading");
        int end = Array.FindIndex(section, removed + 1, l => l.StartsWith("### ", StringComparison.Ordinal));

        // The entry is the bullet (with its continuation lines) that names every removed type.
        string[] entries = string.Join("\n", section[(removed + 1)..(end < 0 ? section.Length : end)])
            .Split("\n- ", StringSplitOptions.RemoveEmptyEntries);
        string entry = Assert.Single(entries, e => RemovedTypes.All(t => e.Contains($"`{t}`", StringComparison.Ordinal)));
        Assert.Contains("`WebPCodec.Encode`", entry, StringComparison.Ordinal);
    }
}
