using System.Text.RegularExpressions;
using Darkraise.Data.Testing;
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
        List<string> unreadable = [];
        List<string> scheduler = [];
        List<string> facts =
        [
            .. Facts(File.ReadAllText(Path.Combine(jobs, "Storage", "FileJobStorageTests.cs")), unreadable),
            .. Facts(File.ReadAllText(Path.Combine(jobs, "Storage", "FileJobStorageClaimTests.cs")), unreadable),
            .. Facts(File.ReadAllText(Path.Combine(jobs, "Server", "RecurringJobSchedulerTests.cs")), scheduler)
                .Where(name => name.StartsWith(AdvanceTheory + "(", StringComparison.Ordinal)),
        ];

        Assert.Empty(unreadable);
        Assert.DoesNotContain(scheduler, problem => problem.StartsWith(AdvanceTheory + ":", StringComparison.Ordinal));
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
    public void Every_contract_case_has_its_database_row()
    {
        Assert.Empty(
            RowProblems(
                JobStorageContract.Cases.Select(contractCase => contractCase.Name),
                BehaviourSuite.All.Select(test => test.Name)
            )
        );
    }

    [Fact]
    public void A_case_without_its_database_row_is_reported_and_so_is_a_row_without_its_case()
    {
        Assert.Equal(
            [
                "Jobs_contract_New_theory_second_row: add this method to JobStoreContractRows for the case "
                    + "New_theory(second row), and list it in BehaviourSuite.All",
                "Jobs_contract_Removed: this row of BehaviourSuite.All names no contract case",
            ],
            RowProblems(
                ["Ported", "New_theory(second row)"],
                ["Jobs_contract_Ported", "Jobs_contract_Removed", "Jobs_history_is_returned_in_insertion_order"]
            )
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

                [Fact]
                [Trait("Category", "Timing")]
                public async Task A_fact_with_a_trait() { }

                [Trait("Category", "Timing")]
                [Theory, InlineData("a ] bracket")]
                public static void A_theory_after_a_trait(string row) { }

                [Fact(Skip = "later")]
                // a comment between the attribute lists
                [Trait("Category", "Timing")]
                public void A_skipped_fact() { }

                [Obsolete("not a test")]
                public void Not_a_test() { }

                private static Task Helper(string text) => Task.CompletedTask;
            }
            """;
        List<string> unreadable = [];

        Assert.Equal(
            [
                "A_fact",
                "A_theory(first)",
                "A_theory(second row)",
                "A_fact_with_a_trait",
                "A_theory_after_a_trait(a ] bracket)",
                "A_skipped_fact",
            ],
            Facts(source, unreadable)
        );
        Assert.Empty(unreadable);
    }

    [Fact]
    public void Facts_reports_a_theory_whose_rows_it_cannot_name()
    {
        const string source = """
            public class Sample
            {
                [Theory]
                [MemberData(nameof(Rows))]
                public void A_member_theory(string row) { }

                [Theory]
                [InlineData("a", 2)]
                [InlineData("b")]
                public void A_two_argument_theory(string row, int count = 0) { }

                [Theory]
                [Trait("Category", "Timing")]
                public void A_theory_without_rows(string row) { }

                [Fact]
                public void A_fact() { }
            }
            """;
        List<string> unreadable = [];

        Assert.Equal(["A_two_argument_theory(b)", "A_fact"], Facts(source, unreadable));
        Assert.Equal(
            [
                "A_member_theory: the guard cannot name the rows of [MemberData(nameof(Rows))]",
                "A_two_argument_theory: the guard cannot name the rows of [InlineData(\"a\", 2)]",
                "A_theory_without_rows: the guard found no row of this theory",
            ],
            unreadable
        );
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

    // A contract case's database row, by the rule of the plan's Contracts: every character that is not a letter or a
    // digit becomes an underscore, and a trailing underscore is dropped.
    private static List<string> RowProblems(IEnumerable<string> cases, IEnumerable<string> suite)
    {
        const string prefix = "Jobs_contract_";
        Dictionary<string, string> expected = cases.ToDictionary(
            name => prefix + Regex.Replace(name, "[^A-Za-z0-9]", "_").TrimEnd('_'),
            name => name,
            StringComparer.Ordinal
        );
        HashSet<string> rows = new(suite.Where(row => row.StartsWith(prefix, StringComparison.Ordinal)), StringComparer.Ordinal);
        return
        [
            .. expected
                .Where(row => !rows.Contains(row.Key))
                .Select(row =>
                    $"{row.Key}: add this method to JobStoreContractRows for the case {row.Value}, and list it in BehaviourSuite.All"
                ),
            .. rows.Where(row => !expected.ContainsKey(row))
                .Select(row => $"{row}: this row of BehaviourSuite.All names no contract case"),
        ];
    }

    private const string AttributeList = """\[(?:[^\]"]|"(?:[^"\\]|\\.)*")*\]""";

    private static readonly Regex TestMethod = new(
        $$"""(?<attributes>(?:{{AttributeList}}\s*(?://[^\n]*\s*)*)+)public\s+(?:static\s+)?(?:async\s+)?\S+\s+(?<name>\w+)\("""
    );

    private static readonly Regex OneAttributeList = new(AttributeList);
    private static readonly Regex CommentLine = new(@"^\s*//[^\n]*$", RegexOptions.Multiline);
    private static readonly Regex StringLiteral = new(@"""(?:[^""\\]|\\.)*""");
    private static readonly Regex TestAttribute = new(@"(?<![\w.])\w*(?<kind>Fact|Theory)(?:Attribute)?\s*[\](,]");
    private static readonly Regex RowSource = new(@"(?<![\w.])\w*Data(?:Attribute)?\s*[\](,]");
    private static readonly Regex StringRow = new("""(?<![\w.])InlineData\(\s*"(?<row>[^"\\]*)"\s*\)""");

    // A fact is its method's name; a theory is one name per row, the row's text in parentheses. A test is a public
    // method under a fact or theory attribute, whatever other attribute lists stand beside it. A theory's rows are its
    // single-string InlineData attributes; any other row source cannot be named and is added to unreadable.
    private static List<string> Facts(string source, List<string> unreadable)
    {
        List<string> names = [];
        foreach (Match test in TestMethod.Matches(source))
        {
            string name = test.Groups["name"].Value;
            string attributes = CommentLine.Replace(test.Groups["attributes"].Value, "");
            string[] lists = [.. OneAttributeList.Matches(attributes).Select(list => list.Value)];
            string[] kinds =
            [
                .. lists.SelectMany(list =>
                    TestAttribute.Matches(StringLiteral.Replace(list, "\"\"")).Select(kind => kind.Groups["kind"].Value)
                ),
            ];
            if (kinds.Length == 0)
                continue;
            if (!kinds.Contains("Theory"))
            {
                names.Add(name);
                continue;
            }

            int rows = 0;
            foreach (string list in lists)
            {
                string bare = StringLiteral.Replace(list, "\"\"");
                int sources = RowSource.Count(bare);
                MatchCollection named = StringRow.Matches(list);
                if (sources != named.Count)
                    unreadable.Add($"{name}: the guard cannot name the rows of {list}");
                foreach (Match row in named)
                    names.Add($"{name}({row.Groups["row"].Value})");
                rows += sources;
            }
            if (rows == 0)
                unreadable.Add($"{name}: the guard found no row of this theory");
        }
        return names;
    }
}
