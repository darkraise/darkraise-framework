using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

// The host of the behaviour suite: one test per announced server and behaviour test, skipped where no server is announced.
// One collection with DataPostgresDriverAcceptance, whose a33 runs this class in a second process on the same servers:
// rows that count the server's schemas or its sessions in a transaction (a26, a18) fail when the two overlap.
[Collection("DataServers")]
public sealed class BehaviourSuiteTests
{
    public static IEnumerable<TheoryDataRow<string, string>> Rows() =>
        from row in BehaviourRows.For(DatabaseServers.FromEnvironment(), BehaviourSuite.All, LocalChecks.FromEnvironment())
        select new TheoryDataRow<string, string>(row.Server, row.Test) { Skip = row.Skip };

    [Theory]
    [Trait("Category", "Database")]
    [MemberData(nameof(Rows))]
    public async Task Runs(string server, string test)
    {
        DatabaseAnnouncement announcement = DatabaseServers.FromEnvironment();
        BehaviourRow row = BehaviourRows
            .For(announcement, BehaviourSuite.All, LocalChecks.FromEnvironment())
            .Single(row => row.Server == server && row.Test == test);
        if (row.Fail is not null)
            Assert.Fail(row.Fail);

        (BehaviourTest behaviour, DatabaseServer target) = BehaviourRows.Resolve(
            row,
            announcement,
            BehaviourSuite.All,
            LocalChecks.FromEnvironment()
        );
        await BehaviourRunner.RunAsync(behaviour, target, BehaviourRunner.DefaultLimit, TestContext.Current.CancellationToken);
    }

    [Fact]
    [Trait("Category", "Database")]
    public void Announcement_is_usable()
    {
        DatabaseAnnouncement announcement = DatabaseServers.FromEnvironment();
        Assert.SkipUnless(announcement.Announced, DatabaseServers.NotAnnounced);
        if (announcement.Problems.Count > 0)
            Assert.Fail(string.Join(Environment.NewLine, announcement.Problems));
    }
}
