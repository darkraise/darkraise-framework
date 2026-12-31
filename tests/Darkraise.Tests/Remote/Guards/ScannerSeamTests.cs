using Darkraise.Tests.Data.Guards;
using Xunit;

namespace Darkraise.Tests.Remote.Guards;

// The values a module hands the shared scanner through its rules, each checked over the data module's own fixtures.
public sealed class ScannerSeamTests
{
    private const string Experimental = GuardFixtures.Root + ".Experimental";

    private static readonly Dictionary<string, string> Renamed = new()
    {
        ["G1"] = "X1",
        ["G2"] = "X1",
        ["G3"] = "X2",
        ["G4"] = "X3",
    };

    [Fact]
    public void RuleNames_RenameWhatTheScanReports()
    {
        GuardRules rules = GuardFixtures.Rules("Members");

        IReadOnlyList<GuardViolation> plain = GuardScanner.Scan(GuardFixtures.Assembly, rules);
        IReadOnlyList<GuardViolation> renamed = GuardScanner.Scan(GuardFixtures.Assembly, rules with { RuleNames = Renamed });

        Assert.Equal(["G1", "G2", "G3", "G4"], plain.Select(violation => violation.Rule).Distinct());
        Assert.Equal(17, renamed.Count);
        Assert.Equal(7, renamed.Count(violation => violation.Rule == "X1"));
        Assert.Equal(9, renamed.Count(violation => violation.Rule == "X2"));
        Assert.Equal(1, renamed.Count(violation => violation.Rule == "X3"));
        Assert.Equal(
            plain.Select(violation => violation with { Rule = Renamed[violation.Rule] }).ToHashSet(),
            renamed.ToHashSet()
        );
    }

    [Fact]
    public void ExperimentalId_ComesFromTheRules()
    {
        GuardRules rules = GuardFixtures.Rules("Experimental") with { ExperimentalId = "OTHER001" };

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, rules);

        Assert.Equal(
            [
                new GuardViolation("G6", Experimental + ".Marked", "", "", "DRDATA001"),
                new GuardViolation("G6", Experimental + ".Unmarked", "", "", ""),
            ],
            found
        );
    }

    [Fact]
    public void Layers_AnswerComesFromTheRules()
    {
        GuardRules rules = GuardFixtures.Rules("Layers");

        IReadOnlyList<GuardViolation> plain = GuardScanner.Scan(GuardFixtures.Assembly, rules);
        IReadOnlyList<GuardViolation> open = GuardScanner.Scan(GuardFixtures.Assembly, rules with { Layers = new Open() });

        Assert.Equal(
            138,
            plain
                .Where(violation => violation.Rule == "G5" && violation.Type.EndsWith(".Calls", StringComparison.Ordinal))
                .Select(violation => (violation.Type, violation.Member))
                .Distinct()
                .Count()
        );
        Assert.DoesNotContain(open, violation => violation.Rule == "G5");
    }

    [Fact]
    public void Scanned_ListsTheOutermostTypesUnderTheRoot()
    {
        IReadOnlyList<string> scanned = GuardScanner.Scanned(GuardFixtures.Assembly, GuardFixtures.Rules("Experimental"));

        Assert.Equal(
            [Experimental + ".Hidden", Experimental + ".Marked", Experimental + ".Unmarked", Experimental + ".WrongId"],
            scanned
        );
        Assert.All(
            scanned,
            name =>
            {
                Assert.StartsWith(Experimental + ".", name, StringComparison.Ordinal);
                Assert.DoesNotContain('+', name);
            }
        );
    }

    private sealed class Open : ILayerTable
    {
        public bool Allows(GuardRules rules, Type source, Type target) => true;

        public bool AllowsName(GuardRules rules, Type source, string typeName) => true;
    }
}
