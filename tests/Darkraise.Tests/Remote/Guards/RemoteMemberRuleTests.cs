using Darkraise.Tests.Data.Guards;
using Xunit;

namespace Darkraise.Tests.Remote.Guards;

public sealed class RemoteMemberRuleTests
{
    private const string Forbidden = RemoteGuardRules.FixtureRoot + ".Members.Forbidden";
    private const string AllowListed = RemoteGuardRules.FixtureRoot + ".Allowed.AllowListed";

    [Fact]
    public void Scan_ReportsEveryForbiddenMemberAndNoNeighbour()
    {
        IReadOnlyList<GuardViolation> found = Scan(RemoteGuardRules.Fixture("Members"));

        HashSet<GuardViolation> expected =
        [
            Body("RG1", "EmitType", "System.Reflection.Emit.DynamicMethod"),
            Body("RG1", "MakeGenericType", "System.Type.MakeGenericType"),
            Body("RG1", "MakeGenericMethod", "System.Reflection.MethodInfo.MakeGenericMethod"),
            Body("RG1", "ActivatorCreateInstanceOfType", "System.Activator.CreateInstance"),
            Body("RG1", "TypeGetTypeByName", "System.Type.GetType"),
            Body("RG1", "LambdaCompile", "System.Linq.Expressions.LambdaExpression.Compile"),
            Body("RG1", "ExpressionOfTCompile", "System.Linq.Expressions.Expression`1.Compile"),
            Body("RG2", "PropertyGetValue", "System.Reflection.PropertyInfo.GetValue"),
            Body("RG2", "PropertySetValue", "System.Reflection.PropertyInfo.SetValue"),
            Body("RG2", "FieldSetValue", "System.Reflection.FieldInfo.SetValue"),
            Body("RG2", "MethodInvoke", "System.Reflection.MethodBase.Invoke"),
            Body("RG2", "ConstructorInvoke", "System.Reflection.ConstructorInfo.Invoke"),
            Body("RG2", "MethodInvokerInvoke", "System.Reflection.MethodInvoker.Invoke"),
            Body("RG2", "ConstructorInvokerInvoke", "System.Reflection.ConstructorInvoker.Invoke"),
            Body("RG2", "DelegateDynamicInvoke", "System.Delegate.DynamicInvoke"),
            Body("RG2", "TypeInvokeMember", "System.Type.InvokeMember"),
            new GuardViolation("RG3", Forbidden, "Suppressed", "attribute", "IL2026"),
        ];
        Assert.Equal(17, found.Count);
        Assert.Equal(expected, found.ToHashSet());
        Assert.Equal(
            GuardScanner.InvokeMemberNames.Order(StringComparer.Ordinal),
            found.Where(violation => violation.Rule == "RG2").Select(violation => violation.Target).Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void Scan_AllowListsExcuseRg2AndRg3Only()
    {
        GuardRules rules = RemoteGuardRules.Fixture("Allowed");
        GuardRules allowing = rules with
        {
            InvokeAllowed = new Dictionary<string, string> { [AllowListed] = "fixture" },
            SuppressAllowed = new Dictionary<string, string> { [AllowListed + ".Suppressed"] = "fixture" },
        };

        IReadOnlyList<GuardViolation> excused = Scan(allowing);
        IReadOnlyList<GuardViolation> found = Scan(rules);

        Assert.Equal(
            [
                new GuardViolation("RG1", AllowListed, "Compile", "body", "System.Linq.Expressions.LambdaExpression.Compile"),
                new GuardViolation("RG1", AllowListed, "MakeGenericType", "body", "System.Type.MakeGenericType"),
            ],
            excused
        );
        Assert.Equal(
            [("RG1", "Compile"), ("RG1", "MakeGenericType"), ("RG2", "Invoke"), ("RG3", "Suppressed")],
            found.Select(violation => (violation.Rule, violation.Member))
        );
    }

    private static IReadOnlyList<GuardViolation> Scan(GuardRules rules) =>
        GuardScanner.Scan(typeof(RemoteGuardRules).Assembly, rules);

    private static GuardViolation Body(string rule, string member, string target) => new(rule, Forbidden, member, "body", target);
}
