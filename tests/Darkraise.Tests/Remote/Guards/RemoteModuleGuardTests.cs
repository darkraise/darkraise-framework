using System.Reflection;
using Darkraise.DependencyInjection;
using Darkraise.Tests.Data.Guards;
using Xunit;

namespace Darkraise.Tests.Remote.Guards;

public sealed class RemoteModuleGuardTests
{
    private static readonly Assembly Core = typeof(ServiceContainer).Assembly;

    [Fact]
    public void RemoteModule_HasNoViolation()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(Core, RemoteGuardRules.Production);

        Assert.True(found.Count == 0, string.Join("\n", found));
        Assert.Contains("Darkraise.Remote.RemoteException", GuardScanner.Scanned(Core, RemoteGuardRules.Production));
    }

    [Fact]
    public void AllowLists_StartEmpty()
    {
        GuardRules production = RemoteGuardRules.Production;

        Assert.Empty(production.CompileAllowed);
        Assert.Empty(production.InvokeAllowed);
        Assert.Empty(production.SuppressAllowed);
        Assert.Equal(
            ["Darkraise.Remote.Ssh.Keys.Parsers.TraditionalPemKey -> System.Security.Cryptography.MD5"],
            production.FrameworkAllowed.Keys
        );
        Assert.Equal("DRREMOTE001", production.ExperimentalId);
        Assert.Equal(["Cryptography"], production.NoPublicTypeNamespaces);
    }

    [Fact]
    public void EveryFixtureRoot_IsCoveredByATest()
    {
        const string prefix = RemoteGuardRules.FixtureRoot + ".";

        IEnumerable<string> roots = typeof(RemoteGuardRules)
            .Assembly.GetTypes()
            .Select(type => type.Namespace)
            .OfType<string>()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(name => name[prefix.Length..].Split('.')[0]);

        Assert.Equal(
            ["Allowed", "Api", "Core", "Framework", "Layers", "Members", "Positions", "Surface"],
            roots.Distinct().Order(StringComparer.Ordinal)
        );
    }
}
