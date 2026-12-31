using Darkraise.Remote;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Behaviour;

namespace Darkraise.Tests.Remote.Servers;

public class AnnouncedServersTests
{
    private static readonly RemoteAnnouncement Nothing = new(false, [], []);
    private static readonly RemoteAnnouncement Unusable = new(true, [], ["/run/remote-servers.json: does not exist"]);

    public static TheoryData<string> Announcements => ["two servers", "an id twice", "nothing announced", "none usable"];

    [Theory]
    [MemberData(nameof(Announcements))]
    public void Rows_follow_the_announcement(string announcement)
    {
        (RemoteAnnouncement given, string[] rows) = announcement switch
        {
            "two servers" => (new RemoteAnnouncement(true, [Server("b"), Server("a")], []), new[] { "b", "a" }),
            "an id twice" => (new RemoteAnnouncement(true, [Server("a"), Server("a")], []), ["a"]),
            "nothing announced" => (Nothing, [AnnouncedServers.Placeholder]),
            _ => (Unusable, [AnnouncedServers.Placeholder]),
        };

        Assert.Equal(rows, AnnouncedServers.Rows(given));
    }

    [Fact]
    public void Get_skips_or_fails_on_the_placeholder()
    {
        // Assert.Throws and Record pass a SkipException through, as xUnit's do, so the skip is caught by hand.
        string? skipped = null;
        try
        {
            AnnouncedServers.Get(AnnouncedServers.Placeholder, Nothing);
        }
        catch (SkipException exception)
        {
            skipped = exception.Message;
        }
        Assert.Equal(RemoteServers.NotAnnounced, skipped);

        AssertionFailedException failed = Assert.Throws<AssertionFailedException>(() =>
            AnnouncedServers.Get(AnnouncedServers.Placeholder, Unusable)
        );
        Assert.Contains(nameof(AnnouncementTests.Announcement_is_usable), failed.Message, StringComparison.Ordinal);

        RemoteServer listed = Server("a");
        Assert.Same(listed, AnnouncedServers.Get("a", new RemoteAnnouncement(true, [Server("b"), listed], [])));
    }

    // Where other servers are announced, the placeholder of a kind that is missing skips and does not fail.
    [Fact]
    public void Rows_of_one_kind_leave_the_other_servers_out()
    {
        var both = new RemoteAnnouncement(true, [Server("new"), Server("old") with { IsLegacy = true }], []);
        var single = new RemoteAnnouncement(true, [Server("new")], []);

        Assert.Equal(["new", "old"], AnnouncedServers.Rows(both));
        Assert.Equal(["new"], AnnouncedServers.Rows(both, static server => !server.IsLegacy));
        Assert.Equal(["old"], AnnouncedServers.Rows(both, static server => server.IsLegacy));
        Assert.Equal([AnnouncedServers.Placeholder], AnnouncedServers.Rows(single, static server => server.IsLegacy));

        string? skipped = null;
        try
        {
            AnnouncedServers.Get(AnnouncedServers.Placeholder, single);
        }
        catch (SkipException exception)
        {
            skipped = exception.Message;
        }

        Assert.Contains("none of the announced servers", skipped ?? "", StringComparison.Ordinal);
    }

    private static RemoteServer Server(string id) =>
        new(id, "openssh", "10.6p2", new RemoteEndpoint("127.0.0.1", 49180), "darkraise", "throwaway", "/k", ["ssh-ed25519 A"]);
}
