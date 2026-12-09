using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

/// <summary>The rows of every behaviour theory: one per announced server, or the placeholder when there is none.</summary>
public static class AnnouncedServers
{
    public const string Placeholder = "(none)";

    private static readonly Lazy<RemoteAnnouncement> Environment = new(Announce);

    public static RemoteAnnouncement Announcement => Environment.Value;

    // Built when the registry is, so it never throws: a broken announcement becomes the placeholder row, and
    // AnnouncementTests reports what is wrong with it.
    public static TheoryData<string> Ids => [.. Rows(Announcement)];

    public static IReadOnlyList<string> Rows(RemoteAnnouncement announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        string[] ids = [.. announcement.Servers.Select(server => server.Id).Distinct(StringComparer.Ordinal)];
        return ids.Length == 0 ? [Placeholder] : ids;
    }

    public static RemoteServer Get(string id) => Get(id, Announcement);

    /// <summary>The server a row names; skips when nothing is announced and fails when the announcement is unusable.</summary>
    public static RemoteServer Get(string id, RemoteAnnouncement announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        if (id == Placeholder && !announcement.Announced)
            Assert.Skip(RemoteServers.NotAnnounced);
        RemoteServer? server = announcement.Servers.FirstOrDefault(server => server.Id == id);
        if (server is null)
            Assert.Fail(
                $"no usable server for the row {id}; {nameof(AnnouncementTests)}.{nameof(AnnouncementTests.Announcement_is_usable)} lists the announcement's problems"
            );
        return server!;
    }

    private static RemoteAnnouncement Announce()
    {
        try
        {
            return RemoteServers.FromEnvironment();
        }
        catch (Exception exception)
        {
            return new RemoteAnnouncement(true, [], [$"the announcement cannot be read: {exception.Message}"]);
        }
    }
}
