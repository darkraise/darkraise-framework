using System.Text.RegularExpressions;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

public sealed partial class ApngManifestGuardTests
{
    private static readonly string[] Defects =
    [
        "position",
        "length-fctl",
        "length-fdat",
        "crc-actl",
        "crc-fctl",
        "range-field",
        "range-region",
        "range-frame0",
        "range-op",
        "sequence",
        "count-over",
        "count-under",
        "data-missing",
    ];

    private static readonly (string Colour, int Depth)[] ColourDepths =
    [
        ("gray", 1),
        ("gray", 2),
        ("gray", 4),
        ("gray", 8),
        ("gray", 16),
        ("graya", 8),
        ("graya", 16),
        ("pal", 1),
        ("pal", 2),
        ("pal", 4),
        ("pal", 8),
        ("rgb", 8),
        ("rgb", 16),
        ("rgba", 8),
        ("rgba", 16),
    ];

    [Fact]
    public void Manifest_CoversTheMatrix()
    {
        var manifest = ConformanceManifest.Load(
            VerificationAssets.Path(Path.Combine("conformance", "png-apng", "manifest.json"))
        );
        var animated = new List<Match>();
        foreach (var row in manifest.Cases)
        {
            if (row.Id.StartsWith("fallback-", StringComparison.Ordinal))
            {
                Assert.Equal(["png.animation-ignored"], row.Warnings!);
                Assert.Null(row.Frames);
                continue;
            }
            Assert.NotNull(row.Frames);
            Match match = AnimatedId().Match(row.Id);
            if (match.Success)
                animated.Add(match);
        }

        foreach (var (colour, depth) in ColourDepths)
        foreach (bool interlaced in new[] { false, true })
        {
            Assert.True(
                animated.Any(m =>
                    m.Groups["colour"].Value == colour
                    && m.Groups["depth"].Value == $"{depth}"
                    && m.Groups["i"].Success == interlaced
                ),
                $"no {colour}-{depth}{(interlaced ? "-i" : "")} case"
            );
        }
        foreach (int depth in new[] { 8, 16 })
        foreach (string dispose in new[] { "none", "background", "previous" })
        foreach (string blend in new[] { "source", "over" })
        {
            Assert.True(
                animated.Any(m =>
                    m.Groups["depth"].Value == $"{depth}"
                    && m.Groups["dispose"].Value == dispose
                    && m.Groups["blend"].Value == blend
                ),
                $"no {depth}-bit {dispose}-{blend} case"
            );
        }
        Assert.Contains(animated, m => m.Groups["out"].Success);
        Assert.Contains(animated, m => !m.Groups["out"].Success);
        Assert.Contains(animated, m => m.Groups["one"].Success);
        var ids = manifest.Cases.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        Assert.All(Defects, defect => Assert.Contains($"fallback-{defect}", ids));
    }

    [GeneratedRegex(
        "^(?<colour>gray|graya|pal|rgb|rgba)-(?<depth>1|2|4|8|16)(?<i>-i)?-(?<dispose>none|background|previous)-(?<blend>source|over)(?<out>-idat-out)?(?<one>-one)?$"
    )]
    private static partial Regex AnimatedId();
}
