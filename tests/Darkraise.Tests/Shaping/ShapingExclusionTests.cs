using System.Security.Cryptography;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// The shaping corpus excludes only what the text shaping plan's D14 allows: each by-design reason derived again from
/// the case and its face's recorded tables, the recorded tables checked against the fonts present, and the counts
/// pinned at phase 1, which only fall.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class ShapingExclusionTests
{
    // Phase 1's counts (2026-12-18).
    private static readonly Dictionary<string, int> PinnedCounts = new(StringComparer.Ordinal)
    {
        ["disabled-upstream"] = 330,
        ["system-font"] = 145,
        ["dfont"] = 1,
        ["option-not-offered"] = 2,
        ["hinted-funcs"] = 3,
        ["extents"] = 2,
        ["aat"] = 182,
        [ShapingCorpus.Deviation] = 0,
    };

    private const int MaxDeviations = 20;
    private const int MaxDeviationsInOneFile = 2;

    [Fact]
    public void Every_exclusion_is_derived_from_its_case_or_a_bounded_deviation()
    {
        var problems = new List<string>();
        var ids = ShapingCorpus.AllCases.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        foreach (string id in ShapingCorpus.Exclusions.Keys.Where(id => !ids.Contains(id)))
            problems.Add($"{id}: excluded, but no case has the id");

        foreach (ShapingCase row in ShapingCorpus.AllCases)
        {
            string? derived = ShapingCorpus.Derive(row, ShapingCorpus.RecordedTables(row));
            string? listed = ShapingCorpus.Exclusions.GetValueOrDefault(row.Id);
            if (listed == ShapingCorpus.Deviation)
            {
                if (derived is not null)
                    problems.Add($"{row.Id}: a deviation, but the case is excluded by design ({derived})");
            }
            else if (listed != derived)
            {
                problems.Add($"{row.Id}: listed as {listed ?? "running"}, derived as {derived ?? "running"}");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(40)));
    }

    [Fact]
    public void Reasons_are_closed_and_counts_only_fall()
    {
        var problems = new List<string>();
        var counts = ShapingCorpus.Exclusions.Values.GroupBy(reason => reason).ToDictionary(g => g.Key, g => g.Count());
        foreach ((string reason, int count) in counts)
        {
            if (!PinnedCounts.TryGetValue(reason, out int pinned))
                problems.Add($"{reason}: not a reason D14 allows ({count} cases)");
            else if (count > pinned)
                problems.Add($"{reason}: {count} cases, above phase 1's {pinned}");
        }

        var deviations = ShapingCorpus
            .AllCases.Where(row => ShapingCorpus.Exclusions.GetValueOrDefault(row.Id) == ShapingCorpus.Deviation)
            .ToList();
        if (deviations.Count > MaxDeviations)
            problems.Add($"{deviations.Count} deviations, above {MaxDeviations}");
        foreach (var file in deviations.GroupBy(row => $"{row.Set}/{row.File}"))
        {
            if (file.Count() > MaxDeviationsInOneFile)
                problems.Add($"{file.Key}: {file.Count()} deviations, above {MaxDeviationsInOneFile}");
            if (file.Key.EndsWith("/emoji-clusters.tests", StringComparison.Ordinal))
                problems.Add($"{file.Key}: no deviation is allowed in it");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    public static TheoryData<string, string> Fonts()
    {
        var data = new TheoryData<string, string>();
        foreach (ShapingSet set in ShapingCorpus.Sets)
        foreach (string font in set.Fonts.Keys)
            data.Add(set.Corpus, font);
        return data;
    }

    [Theory]
    [MemberData(nameof(Fonts))]
    public void Recorded_tables_match_the_font(string corpus, string font)
    {
        ShapingCorpus.Require(corpus, font);
        ShapingCorpusFont entry = ShapingCorpus.Sets.Single(set => set.Corpus == corpus).Fonts[font];
        byte[] data = File.ReadAllBytes(ShapingCorpus.Path(corpus, font));
        Assert.Equal(entry.Sha256, Convert.ToHexStringLower(SHA256.HashData(data)));
        foreach ((int face, IReadOnlySet<string>? tables) in entry.Faces)
        {
            if (tables is null)
                continue;
            Assert.Equal(
                tables.Order(StringComparer.Ordinal),
                ShapingCorpus.ReadTables(data, face).Order(StringComparer.Ordinal)
            );
        }
    }
}
