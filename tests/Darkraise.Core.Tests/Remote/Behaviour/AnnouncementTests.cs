using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public class AnnouncementTests
{
    [Fact(Timeout = 60000)]
    public void Announcement_is_usable()
    {
        RemoteAnnouncement announcement = AnnouncedServers.Announcement;
        if (!announcement.Announced)
            Assert.Skip(RemoteServers.NotAnnounced);

        Assert.True(announcement.Problems.Count == 0, string.Join("\n", announcement.Problems));
    }
}
