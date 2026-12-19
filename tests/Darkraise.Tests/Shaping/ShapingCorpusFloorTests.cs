using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// The shaping corpora keep what the text shaping plan's D14 promises: a running case, over the commit and nightly
/// sets together, for each shaper of D7, each lookup type of D8, each <c>kern</c> format the corpus holds (owner
/// choice 1: OpenType format 2 and Apple format 3 have no HarfBuzz case and go to <c>KernTableTests</c>), feature
/// variations, VariationIndex deltas, vertical text and the fallbacks; and each group's running cases as phase 1 left
/// them.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class ShapingCorpusFloorTests
{
    private static readonly string[] Floor =
    [
        "shaper:default",
        "shaper:arabic",
        "shaper:hebrew",
        "shaper:indic",
        "shaper:khmer",
        "shaper:myanmar",
        "shaper:use",
        "shaper:thai",
        "shaper:hangul",
        "GSUB-1",
        "GSUB-2",
        "GSUB-3",
        "GSUB-4",
        "GSUB-5",
        "GSUB-6",
        "GSUB-7",
        "GSUB-8",
        "GPOS-1",
        "GPOS-2",
        "GPOS-3",
        "GPOS-4",
        "GPOS-5",
        "GPOS-6",
        "GPOS-7",
        "GPOS-8",
        "GPOS-9",
        "kern-0-0",
        "kern-1-0",
        "kern-1-2",
        "feature-variations",
        "variation-index",
        "vertical",
        "fallback-positioning",
        "fallback-spaces",
        "arabic-fallback",
        "vowel-constraints",
    ];

    // Phase 1's running cases per group (2026-12-18).
    internal static readonly Dictionary<string, int[]> PinnedGroups = new(StringComparer.Ordinal)
    {
        [ShapingCorpus.Commit] = [3698, 147, 173, 136, 10, 36, 12],
        [ShapingCorpus.Nightly] = [12, 13, 18, 158, 151, 278, 452],
    };

    [Fact]
    public void Every_promised_shaper_lookup_type_and_fallback_has_a_running_case()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (ShapingCase row in ShapingCorpus.AllCases.Where(ShapingCorpus.IsRunning))
        {
            if (row.Shaper is not null)
                seen.Add("shaper:" + row.Shaper);
            seen.UnionWith(row.Lookups);
            seen.UnionWith(row.Uses);
        }
        string[] missing = [.. Floor.Where(item => !seen.Contains(item))];
        Assert.True(missing.Length == 0, "no running case for " + string.Join(", ", missing));
    }

    [Fact]
    public void Each_group_keeps_its_running_cases()
    {
        var problems = new List<string>();
        foreach (ShapingSet set in ShapingCorpus.Sets)
        {
            for (int i = 0; i < ShapingCorpus.Groups.Length; i++)
            {
                string group = ShapingCorpus.Groups[i];
                int count = set.Cases.Count(row => row.Group == group && ShapingCorpus.IsRunning(row));
                if (count != PinnedGroups[set.Corpus][i])
                    problems.Add($"{set.Corpus} {group}: {count} running cases, phase 1 pinned {PinnedGroups[set.Corpus][i]}");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Every_running_case_has_a_shaper_and_a_group()
    {
        string[] missing =
        [
            .. ShapingCorpus
                .AllCases.Where(row => ShapingCorpus.IsRunning(row) && (row.Shaper is null || row.Group is null))
                .Select(row => row.Id),
        ];
        Assert.True(missing.Length == 0, "no shaper or group: " + string.Join(", ", missing.Take(20)));
    }
}
