using System.Text.RegularExpressions;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed partial class SimpleManifestGuardTests
{
    private const string RegisterPath = "docs/dforge/registers/2026-12-07-simple-formats.md";

    private static readonly Dictionary<string, string[]> WarningCodes = new(StringComparer.Ordinal)
    {
        ["bmp"] = ["bmp.truncated", "bmp.corrupt-rle"],
        ["ico"] = ["ico.truncated", "ico.corrupt-entry"],
        ["tga"] = ["tga.truncated", "tga.corrupt-rle"],
        ["pnm"] = ["pnm.truncated", "pnm.corrupt-sample"],
        ["qoi"] = ["qoi.truncated"],
    };

    public static TheoryData<string> Formats() => [.. SimpleCorpus.Formats.Where(SimpleCorpus.HasManifest)];

    public static TheoryData<string, string> Groups()
    {
        var data = new TheoryData<string, string>();
        foreach (string format in SimpleCorpus.Formats.Where(SimpleCorpus.HasManifest))
        foreach (string group in SimpleCorpus.Groups(format))
            data.Add(format, group);
        return data;
    }

    [Theory]
    [MemberData(nameof(Groups))]
    public void Every_group_has_a_case(string format, string group)
    {
        bool inManifest = SimpleCorpus.LoadManifest(format).Cases.Any(c => c.Groups?.Contains(group) == true);
        bool excluded =
            group.StartsWith("warn-", StringComparison.Ordinal)
            && SimpleCorpus.LoadSource(format).Excluded.Any(e => e.Groups.Contains(group));

        Assert.True(inManifest || excluded, $"conformance/{format}: no case lists the group {group}");
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Generator_only_cases_are_bounded(string format)
    {
        ConformanceManifest manifest = SimpleCorpus.LoadManifest(format);
        SimpleCorpusSource source = SimpleCorpus.LoadSource(format);
        var problems = new List<string>();

        var registered = RegisterRows();
        foreach (var entry in source.GeneratorOracle)
            if (entry.Register is not { } row || !registered.Contains(row))
                problems.Add($"generatorOracle entry {entry.Id} names no row of {RegisterPath}");
        foreach (var entry in source.Excluded)
            if (entry.Register is not { } row || !registered.Contains(row))
                problems.Add($"excluded entry {entry.Id} names no row of {RegisterPath}");

        if (string.IsNullOrWhiteSpace(source.GeneratorOracleRuling))
        {
            int generatorOnly = manifest.Cases.Count(c => c.Oracle == "generator");
            if (generatorOnly * 4 > manifest.Cases.Count)
                problems.Add($"{generatorOnly} of {manifest.Cases.Count} cases have the generator as their oracle");

            // A group whose only cases are excluded ones (a warn- group) has no manifest case to check.
            string[] generatorOnlyGroups =
            [
                .. SimpleCorpus
                    .Groups(format)
                    .Where(group =>
                    {
                        var cases = manifest.Cases.Where(c => c.Groups?.Contains(group) == true).ToArray();
                        return cases.Length > 0 && cases.All(c => c.Oracle is not null && c.OracleCheck is null);
                    }),
            ];
            if (generatorOnlyGroups.Length > 0)
                problems.Add($"the groups {string.Join(", ", generatorOnlyGroups)} are vouched for by the generator alone");
        }

        Assert.True(problems.Count == 0, $"conformance/{format}: {string.Join("; ", problems)}");
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Warning_codes_in_the_manifest_are_the_format_codes(string format)
    {
        string[] codes = WarningCodes[format];
        var problems = new List<string>();
        foreach (ConformanceCase row in SimpleCorpus.LoadManifest(format).Cases.Where(c => c.Warnings is { Count: > 0 }))
        {
            if (row.Outcome != "decode")
                problems.Add($"{row.Id} has warnings and the outcome {row.Outcome}");
            foreach (string code in row.Warnings!.Where(code => !codes.Contains(code)))
                problems.Add($"{row.Id} expects the warning {code}, which is no {format} code");
        }

        Assert.True(problems.Count == 0, $"conformance/{format}: {string.Join("; ", problems)}");
    }

    // The runner compares a field only where the row carries it, so a row without one would pass unchecked.
    [Theory]
    [MemberData(nameof(Formats))]
    public void Decode_rows_carry_what_the_runner_compares(string format)
    {
        var problems = new List<string>();
        foreach (ConformanceCase row in SimpleCorpus.LoadManifest(format).Cases.Where(c => c.Outcome == "decode"))
        {
            if (row.PixelFormat is null)
                problems.Add($"{row.Id} has no pixelFormat");
            if (row.Warnings is null)
                problems.Add($"{row.Id} has no warnings");
            if (row.Frames is not null && row.FrameSizes is null)
                problems.Add($"{row.Id} has frames and no frameSizes");
        }

        Assert.True(problems.Count == 0, $"conformance/{format}: {string.Join("; ", problems)}");
    }

    private static HashSet<int> RegisterRows()
    {
        string repository = Path.GetFullPath(Path.Combine(VerificationAssets.LocateRoot(), "..", "..", ".."));
        string register = Path.Combine(repository, RegisterPath.Replace('/', Path.DirectorySeparatorChar));
        return
        [
            .. File.ReadLines(register)
                .Select(line => RegisterRow().Match(line))
                .Where(m => m.Success)
                .Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)),
        ];
    }

    [GeneratedRegex(@"^\|\s*(\d+)\s*\|")]
    private static partial Regex RegisterRow();
}
