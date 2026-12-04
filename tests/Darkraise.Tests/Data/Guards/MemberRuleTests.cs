using Xunit;

namespace Darkraise.Tests.Data.Guards;

public sealed class MemberRuleTests
{
    private const string Forbidden = GuardFixtures.Root + ".Members.Forbidden";
    private const string AllowListed = GuardFixtures.Root + ".Allowed.AllowListed";
    private const string Generated = GuardFixtures.Root + ".Generated.";

    [Fact]
    public void Scan_ReportsEveryForbiddenMemberAndNoNeighbour()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Members"));

        HashSet<GuardViolation> expected =
        [
            Body("G1", "EmitType", "System.Reflection.Emit.DynamicMethod"),
            Body("G1", "MakeGenericType", "System.Type.MakeGenericType"),
            Body("G1", "MakeGenericMethod", "System.Reflection.MethodInfo.MakeGenericMethod"),
            Body("G1", "ActivatorCreateInstanceOfType", "System.Activator.CreateInstance"),
            Body("G1", "TypeGetTypeByName", "System.Type.GetType"),
            Body("G2", "LambdaCompile", "System.Linq.Expressions.LambdaExpression.Compile"),
            Body("G2", "ExpressionOfTCompile", "System.Linq.Expressions.Expression`1.Compile"),
            Body("G3", "PropertyGetValue", "System.Reflection.PropertyInfo.GetValue"),
            Body("G3", "PropertySetValue", "System.Reflection.PropertyInfo.SetValue"),
            Body("G3", "FieldSetValue", "System.Reflection.FieldInfo.SetValue"),
            Body("G3", "MethodInvoke", "System.Reflection.MethodBase.Invoke"),
            Body("G3", "ConstructorInvoke", "System.Reflection.ConstructorInfo.Invoke"),
            Body("G3", "MethodInvokerInvoke", "System.Reflection.MethodInvoker.Invoke"),
            Body("G3", "ConstructorInvokerInvoke", "System.Reflection.ConstructorInvoker.Invoke"),
            Body("G3", "DelegateDynamicInvoke", "System.Delegate.DynamicInvoke"),
            Body("G3", "TypeInvokeMember", "System.Type.InvokeMember"),
            new GuardViolation("G4", Forbidden, "Suppressed", "attribute", "IL2026"),
        ];
        Assert.Equal(17, expected.Count);
        Assert.Equal(expected, found.ToHashSet());
    }

    [Fact]
    public void Scan_AllowListsExcuseOnlyTheirOwnRule()
    {
        var excused = new Dictionary<string, string> { [AllowListed] = "fixture" };
        GuardRules rules = GuardFixtures.Rules("Allowed") with
        {
            CompileAllowed = excused,
            InvokeAllowed = excused,
            SuppressAllowed = new Dictionary<string, string> { [AllowListed + ".Suppressed"] = "fixture" },
        };

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, rules);

        Assert.Equal([new GuardViolation("G1", AllowListed, "MakeGenericType", "body", "System.Type.MakeGenericType")], found);
    }

    [Fact]
    public void Scan_CompileAllowListDoesNotExcuseAnInvoke()
    {
        GuardRules rules = GuardFixtures.Rules("Allowed") with
        {
            CompileAllowed = new Dictionary<string, string> { [AllowListed] = "fixture" },
        };

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, rules);

        HashSet<(string, string)> expected = [("G1", "MakeGenericType"), ("G3", "Invoke"), ("G4", "Suppressed")];
        Assert.Equal(expected, found.Select(violation => (violation.Rule, violation.Member)).ToHashSet());
    }

    [Fact]
    public void Scan_InvokeAllowListDoesNotExcuseACompile()
    {
        GuardRules rules = GuardFixtures.Rules("Allowed") with
        {
            InvokeAllowed = new Dictionary<string, string> { [AllowListed] = "fixture" },
        };

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, rules);

        HashSet<(string, string)> expected = [("G1", "MakeGenericType"), ("G2", "Compile"), ("G4", "Suppressed")];
        Assert.Equal(expected, found.Select(violation => (violation.Rule, violation.Member)).ToHashSet());
    }

    [Fact]
    public void Scan_WithoutAllowLists_ReportsTheAllowListedFixture()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Allowed"));

        HashSet<(string, string)> expected =
        [
            ("G1", "MakeGenericType"),
            ("G2", "Compile"),
            ("G3", "Invoke"),
            ("G4", "Suppressed"),
        ];
        Assert.Equal(expected, found.Select(violation => (violation.Rule, violation.Member)).ToHashSet());
    }

    [Fact]
    public void Scan_AttributesCompilerGeneratedCodeToItsOutermostType()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Generated"));

        foreach (
            string holder in (string[])["LambdaHolder", "AsyncHolder", "IteratorHolder", "NestedHolder", "MethodGroupHolder"]
        )
        {
            GuardViolation[] own = [.. found.Where(violation => violation.Type == Generated + holder)];
            Assert.NotEmpty(own);
            Assert.All(
                own,
                violation =>
                {
                    Assert.Equal("G1", violation.Rule);
                    Assert.Equal("System.Type.MakeGenericType", violation.Target);
                }
            );
        }
        Assert.DoesNotContain(found, violation => violation.Type.Contains('+') || violation.Type.Contains('<'));
    }

    [Fact]
    public void Scan_AllowListCoversCompilerGeneratedCode()
    {
        GuardRules rules = GuardFixtures.Rules("Generated");
        string holder = Generated + "AllowedAsyncHolder";

        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(GuardFixtures.Assembly, rules);
        GuardRules allowing = rules with { InvokeAllowed = new Dictionary<string, string> { [holder] = "fixture" } };
        IReadOnlyList<GuardViolation> excused = GuardScanner.Scan(GuardFixtures.Assembly, allowing);

        Assert.Equal([holder], found.Where(violation => violation.Rule == "G3").Select(violation => violation.Type).Distinct());
        Assert.DoesNotContain(excused, violation => violation.Rule == "G3");
    }

    [Fact]
    public void Production_rules_hold()
    {
        GuardRules production = GuardRules.Production;

        Assert.Contains("System.Reflection.ConstructorInvoker.Invoke", GuardScanner.InvokeMemberNames);
        Assert.Contains(
            Body("G3", "ConstructorInvokerInvoke", "System.Reflection.ConstructorInvoker.Invoke"),
            GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Members"))
        );
        Assert.Equal(
            ["Darkraise.Data.Query.InvokerBinding", "Darkraise.Data.Query.NewShaper`1", "Darkraise.Data.SetDiscovery"],
            production.InvokeAllowed.Keys.Order(StringComparer.Ordinal)
        );
        Assert.All(production.InvokeAllowed.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
        Assert.Contains("spec §3.7", production.InvokeAllowed["Darkraise.Data.Query.InvokerBinding"], StringComparison.Ordinal);
        Assert.Contains("spec §3.7", production.InvokeAllowed["Darkraise.Data.Query.NewShaper`1"], StringComparison.Ordinal);
        Assert.Equal(["Darkraise.Data.Query.ParameterEvaluator"], production.CompileAllowed.Keys);
        Assert.Empty(GuardScanner.Scan(typeof(Darkraise.Data.DbContext).Assembly, production));
    }

    private static GuardViolation Body(string rule, string member, string target) => new(rule, Forbidden, member, "body", target);
}
