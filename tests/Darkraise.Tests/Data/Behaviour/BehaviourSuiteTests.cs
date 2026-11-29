using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

// The host of the behaviour suite: one test per announced server and behaviour test, skipped where no server is announced.
public sealed class BehaviourSuiteTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    public static IEnumerable<TheoryDataRow<string, string>> Rows() =>
        from row in BehaviourRows.For(DatabaseServers.FromEnvironment(), BehaviourSuite.All)
        select new TheoryDataRow<string, string>(row.Server, row.Test) { Skip = row.Skip };

    [Theory]
    [Trait("Category", "Database")]
    [MemberData(nameof(Rows))]
    public async Task Runs(string server, string test)
    {
        DatabaseAnnouncement announcement = DatabaseServers.FromEnvironment();
        BehaviourRow row = BehaviourRows
            .For(announcement, BehaviourSuite.All)
            .Single(row => row.Server == server && row.Test == test);
        if (row.Fail is not null)
            Assert.Fail(row.Fail);

        await BehaviourRunner.RunAsync(
            BehaviourSuite.All.Single(behaviour => behaviour.Name == test),
            announcement.Servers.Single(listed => listed.Id == server),
            Limit,
            TestContext.Current.CancellationToken
        );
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
