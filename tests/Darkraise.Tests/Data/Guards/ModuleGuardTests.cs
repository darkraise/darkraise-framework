using System.Reflection;
using Darkraise.DependencyInjection;
using Xunit;

namespace Darkraise.Tests.Data.Guards;

// The guards as they apply to the shipped assembly, and the rules that read no method body.
public sealed class ModuleGuardTests
{
    private static readonly Assembly Core = typeof(ServiceContainer).Assembly;

    [Fact]
    public void Scan_ReportsPublicTypesWithoutTheExperimentalMarking()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Experimental"));

        Assert.Equal(
            [
                new GuardViolation("G6", GuardFixtures.Root + ".Experimental.Unmarked", "", "", ""),
                new GuardViolation("G6", GuardFixtures.Root + ".Experimental.WrongId", "", "", "OTHER001"),
            ],
            found
        );
    }

    [Fact]
    public void Scan_ReportsAnAssemblyLevelSuppressionThatTargetsTheRoot()
    {
        const string target = "M:" + GuardFixtures.Root + ".Global.Suppressed.Run";
        GuardRules rules = GuardFixtures.Rules("Global");
        GuardRules allowing = rules with { SuppressAllowed = new Dictionary<string, string> { [target] = "fixture" } };

        Assert.Equal([new GuardViolation("G4", "", "", "attribute", "IL2026")], GuardScanner.Scan(GuardFixtures.Assembly, rules));
        Assert.Empty(GuardScanner.Scan(GuardFixtures.Assembly, allowing));
    }

    [Fact]
    public void AssemblyReferences_ReportsNamesOutsideTheSharedFramework()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.AssemblyReferences([
            "System.Runtime",
            "System.Collections",
            "System.Linq.Expressions",
            "Newtonsoft.Json",
            "Microsoft.Extensions.Logging.Abstractions",
        ]);

        Assert.Equal(
            [
                new GuardViolation("G7", "", "", "", "Microsoft.Extensions.Logging.Abstractions"),
                new GuardViolation("G7", "", "", "", "Newtonsoft.Json"),
            ],
            found
        );
    }

    [Fact]
    public void Core_ReferencesOnlyTheSharedFramework()
    {
        IEnumerable<string> names = Core.GetReferencedAssemblies().Select(reference => reference.Name!);

        IReadOnlyList<GuardViolation> found = GuardScanner.AssemblyReferences(names);

        Assert.True(found.Count == 0, string.Join("\n", found.Select(violation => violation.Target)));
    }

    [Fact]
    public void DataModule_HasNoViolation()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(Core, GuardRules.Production);

        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    [Fact]
    public void EveryFixtureRoot_IsCoveredByATest()
    {
        const string prefix = GuardFixtures.Root + ".";

        IEnumerable<string> roots = GuardFixtures
            .Assembly.GetTypes()
            .Select(type => type.Namespace)
            .OfType<string>()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(name => name[prefix.Length..].Split('.')[0]);

        Assert.Equal(
            [
                "Allowed",
                "CompilerOwn",
                "Core",
                "Experimental",
                "Generated",
                "Global",
                "Layers",
                "LayersOther",
                "Members",
                "Positions",
            ],
            roots.Distinct().Order(StringComparer.Ordinal)
        );
    }
}
