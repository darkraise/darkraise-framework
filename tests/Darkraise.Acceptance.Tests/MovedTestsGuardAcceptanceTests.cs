using System.Reflection;
using Darkraise.Tests;
using Darkraise.Tests.Data.Behaviour;
using Darkraise.Tests.Testing.Platform;

namespace Darkraise.Acceptance.Tests;

public sealed class MovedTestsGuardAcceptanceTests
{
    private static readonly Assembly Self = typeof(MovedTestsGuardAcceptanceTests).Assembly;
    private static readonly Assembly Core = typeof(MigrationBaselineTests).Assembly;

    [Fact]
    public void Only_the_behaviour_host_carries_the_database_trait() => DatabaseTraitGuardTests.AssertNoDatabaseTraitIn(Self);

    [Fact]
    public void The_assembly_declares_no_manual_time_provider() => Assert.Empty(ManualClockGuardTests.ManualTimeProviders(Self));

    [Fact]
    public Task Every_baseline_test_runs_on_exactly_one_host() =>
        MigrationBaselineTests.AssertEveryBaselineTestRunsOnOneHost(MigrationBaselineTests.XunitNames(Self, Core));

    [Fact]
    public void No_moved_test_remains_on_xunit() =>
        MigrationBaselineTests.AssertNoMovedTestRemainsOnXunit(MigrationBaselineTests.XunitNames(Self, Core));
}
