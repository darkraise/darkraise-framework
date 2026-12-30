using System.Reflection;
using Darkraise.Data.Testing;
using Darkraise.Data.Testing.Sqlite;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

public sealed class LocalChecksTests
{
    [Fact]
    public void Every_sqlite_engine_check_is_listed_once_for_sqlite_alone()
    {
        IEnumerable<string> declared =
            from method in typeof(SqliteEngineChecks).GetMethods(
                BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly
            )
            select method.Name;
        BehaviourTest[] listed = [.. LocalChecks.All.Where(check => check.Providers.Contains("sqlite"))];

        Assert.NotEmpty(listed);
        Assert.Equal(declared.Order(StringComparer.Ordinal), listed.Select(check => check.Name).Order(StringComparer.Ordinal));
        Assert.All(listed, check => Assert.Equal(["sqlite"], check.Providers));
    }

    // The data-jit and data-aot legs of SQLite have no server that would leave the other providers' checks out.
    [Fact]
    public void Naming_drivers_leaves_the_checks_of_the_others_out()
    {
        BehaviourTest[] neutral = [.. LocalChecks.All.Where(check => check.Providers.Count == 0)];
        BehaviourTest[] sqlite = [.. LocalChecks.All.Where(check => check.Providers.Contains("sqlite"))];
        BehaviourTest[] postgres = [.. LocalChecks.All.Where(check => check.Providers.Contains("postgres"))];
        Assert.NotEmpty(postgres);

        Assert.Equal(Names([.. neutral, .. sqlite]), Names(LocalChecks.ForDrivers("sqlite")));
        Assert.Equal(Names(neutral), Names(LocalChecks.ForDrivers("mysql")));
        Assert.Equal(Names(LocalChecks.All), Names(LocalChecks.ForDrivers(" postgres , sqlite,mysql")));
        Assert.Equal(LocalChecks.All, LocalChecks.ForDrivers(null));
        Assert.Equal(LocalChecks.All, LocalChecks.ForDrivers(""));
    }

    [Fact]
    public void A_misspelt_driver_is_refused()
    {
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
            LocalChecks.ForDrivers("postgres,sqlight")
        );

        Assert.Equal("DARKRAISE_DATA_DRIVERS names the unknown driver sqlight", refused.Message);
    }

    private static IEnumerable<string> Names(IEnumerable<BehaviourTest> checks) =>
        checks.Select(check => check.Name).Order(StringComparer.Ordinal);
}
