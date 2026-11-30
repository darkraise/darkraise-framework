using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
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

    // A suppression with no Target covers the whole module, so it cannot be planted in this assembly without every
    // other fixture scan reporting it: each case builds an assembly that holds only the attribute.
    [Theory]
    [InlineData(false, null, true)]
    [InlineData(true, null, true)]
    [InlineData(true, "M:Fixture.Root.Type.Run", true)]
    [InlineData(false, "T:Fixture.Root.Type", true)]
    [InlineData(false, "~M:Fixture.Root.Type.Run", true)]
    [InlineData(true, "~T:Fixture.Root.Type", true)]
    [InlineData(false, "M:Fixture.RootOther.Type.Run", false)]
    [InlineData(false, "~M:Fixture.RootOther.Type.Run", false)]
    [InlineData(true, "~T:Elsewhere.Type", false)]
    public void Scan_ReportsAGlobalSuppressionThatNamesNothingOrTheRoot(bool onModule, string? target, bool reported)
    {
        Assembly assembly = AssemblyWithSuppression(onModule, target);
        GuardRules rules = GuardFixtures.Rules("Global") with { Root = "Fixture.Root" };

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(assembly, rules);

        Assert.Equal(reported ? [new GuardViolation("G4", "", "", "attribute", "IL2026")] : [], found);
    }

    [Theory]
    [InlineData("")]
    [InlineData("~M:Fixture.Root.Type.Run")]
    public void Scan_AllowsAGlobalSuppressionByItsTargetAsWritten(string target)
    {
        Assembly assembly = AssemblyWithSuppression(onModule: false, target.Length == 0 ? null : target);
        GuardRules rules = GuardFixtures.Rules("Global") with
        {
            Root = "Fixture.Root",
            SuppressAllowed = new Dictionary<string, string> { [target] = "fixture" },
        };

        Assert.Empty(GuardScanner.Scan(assembly, rules));
    }

    private static AssemblyBuilder AssemblyWithSuppression(bool onModule, string? target)
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("GuardSuppressionFixture"),
            AssemblyBuilderAccess.Run
        );
        ModuleBuilder module = assembly.DefineDynamicModule("GuardSuppressionFixture");
        Type suppression = typeof(UnconditionalSuppressMessageAttribute);
        var attribute = new CustomAttributeBuilder(
            suppression.GetConstructor([typeof(string), typeof(string)])!,
            ["Trimming", "IL2026"],
            target is null ? [] : [suppression.GetProperty(nameof(UnconditionalSuppressMessageAttribute.Target))!],
            target is null ? [] : [target]
        );
        if (onModule)
            module.SetCustomAttribute(attribute);
        else
            assembly.SetCustomAttribute(attribute);
        return assembly;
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
