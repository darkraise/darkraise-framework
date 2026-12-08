using System.Text.RegularExpressions;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Data.Jobs;

public sealed class ContractCoverageTests
{
    private const string AdvanceTheory = "TryAdvance_is_refused_when_the_record_moved_or_is_gone";

    [Fact]
    public void Every_file_store_fact_is_a_contract_case_or_file_only()
    {
        string jobs = Path.Combine(CallSiteCensus.RepositoryRoot(), "tests", "Darkraise.Core.Tests", "Jobs");
        List<string> facts =
        [
            .. Facts(File.ReadAllText(Path.Combine(jobs, "Storage", "FileJobStorageTests.cs"))),
            .. Facts(File.ReadAllText(Path.Combine(jobs, "Storage", "FileJobStorageClaimTests.cs"))),
            .. Facts(File.ReadAllText(Path.Combine(jobs, "Server", "RecurringJobSchedulerTests.cs")))
                .Where(name => name.StartsWith(AdvanceTheory + "(", StringComparison.Ordinal)),
        ];

        Assert.Empty(
            Problems(
                facts,
                JobStorageContract.Cases.Select(contractCase => contractCase.Name),
                JobStorageContract.FileOnly.Select(entry => entry.Name)
            )
        );
    }

    [Fact]
    public void A_fact_outside_the_contract_is_reported_with_both_remedies()
    {
        Assert.Equal(
            ["New_fact: add a contract case of this name, or list it in JobStorageContract.FileOnly with its reason"],
            Problems(["Ported", "Theory(row)", "Kept", "New_fact"], ["Ported", "Theory(row)"], ["Kept"])
        );
        Assert.Equal(
            [
                "Removed: this contract case names no fact of the file store's tests",
                "Gone: this JobStorageContract.FileOnly entry names no fact of the file store's tests",
            ],
            Problems(["Ported"], ["Ported", "Removed"], ["Gone"])
        );
    }

    [Fact]
    public void Facts_reads_a_fact_by_its_name_and_a_theory_by_its_rows()
    {
        const string source = """
            public class Sample
            {
                [Fact]
                public async Task A_fact()
                {
                    await Helper("not a fact");
                }

                [Theory]
                [InlineData("first")]
                [InlineData("second row")]
                public void A_theory(string row) { }

                private static Task Helper(string text) => Task.CompletedTask;
            }
            """;

        Assert.Equal(["A_fact", "A_theory(first)", "A_theory(second row)"], Facts(source));
    }

    private static List<string> Problems(IEnumerable<string> facts, IEnumerable<string> cases, IEnumerable<string> fileOnly)
    {
        HashSet<string> known = new(facts, StringComparer.Ordinal);
        HashSet<string> ported = new(cases, StringComparer.Ordinal);
        HashSet<string> kept = new(fileOnly, StringComparer.Ordinal);
        return
        [
            .. known
                .Where(fact => !ported.Contains(fact) && !kept.Contains(fact))
                .Select(fact =>
                    $"{fact}: add a contract case of this name, or list it in JobStorageContract.FileOnly with its reason"
                ),
            .. ported
                .Where(name => !known.Contains(name))
                .Select(name => $"{name}: this contract case names no fact of the file store's tests"),
            .. kept.Where(name => !known.Contains(name))
                .Select(name => $"{name}: this JobStorageContract.FileOnly entry names no fact of the file store's tests"),
        ];
    }

    // A fact is its method's name; a theory is one name per row, the row's text in parentheses.
    private static List<string> Facts(string source)
    {
        List<string> names = [];
        foreach (
            Match test in Regex.Matches(
                source,
                """\[(?:Fact|Theory)\]\s*(?:\[InlineData\("(?<row>[^"]*)"\)\]\s*)*public\s+(?:async\s+)?\S+\s+(?<name>\w+)\("""
            )
        )
        {
            string name = test.Groups["name"].Value;
            CaptureCollection rows = test.Groups["row"].Captures;
            if (rows.Count == 0)
                names.Add(name);
            foreach (Capture row in rows)
                names.Add($"{name}({row.Value})");
        }
        return names;
    }
}
