using System.Reflection;

namespace Darkraise.Acceptance.Tests;

public sealed class AcceptanceNamingTests
{
    [Fact]
    public void Every_test_class_name_says_Acceptance()
    {
        const BindingFlags flags =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.DeclaredOnly;
        string[] offenders = typeof(AcceptanceNamingTests)
            .Assembly.GetTypes()
            .Where(type => type.GetMethods(flags).Any(method => method.GetCustomAttributes<FactAttribute>(inherit: true).Any()))
            .Select(type => type.FullName!)
            .Where(name => !name.Contains("Acceptance", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.True(
            offenders.Length == 0,
            "test classes without Acceptance in their full names: " + string.Join(", ", offenders)
        );
    }
}
