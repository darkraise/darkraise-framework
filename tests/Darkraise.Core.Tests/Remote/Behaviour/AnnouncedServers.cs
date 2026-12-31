using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

/// <summary>
/// The rows of every behaviour theory: one per announced server of the kind it is about, or the placeholder when there is none.
/// </summary>
public static class AnnouncedServers
{
    public const string Placeholder = "(none)";

    private static readonly Lazy<RemoteAnnouncement> Environment = new(Announce);

    public static RemoteAnnouncement Announcement => Environment.Value;

    // All of them are built when the registry is, so they never throw: a broken announcement becomes the placeholder row, and
    // AnnouncementTests reports what is wrong with it.

    /// <summary>The rows of a theory about what a server of today has: every server but the old ones.</summary>
    public static TheoryData<string> Ids => [.. Rows(Announcement, static server => !server.IsLegacy)];

    /// <summary>The rows of a theory that holds for the old servers too, each under the profile that it needs.</summary>
    public static TheoryData<string> AllIds => [.. Rows(Announcement)];

    /// <summary>The rows of a theory about the old servers.</summary>
    public static TheoryData<string> LegacyIds => [.. Rows(Announcement, static server => server.IsLegacy)];

    /// <summary>The rows of a theory about what only OpenSSH has: Dropbear knows no certificates.</summary>
    public static TheoryData<string> OpenSshIds => [.. Rows(Announcement, static server => server.Software == "openssh")];

    /// <summary>
    /// The rows of a theory about a server that announces the signature algorithms its settings leave. OpenSSH 8.9 announces all
    /// that it has.
    /// </summary>
    public static TheoryData<string> SettledOpenSshIds =>
        [.. Rows(Announcement, static server => server.Software == "openssh" && server.Id != "openssh-8.9")];

    /// <summary>The announced servers that <paramref name="which"/> takes, or all without it.</summary>
    public static IReadOnlyList<string> Rows(RemoteAnnouncement announcement, Func<RemoteServer, bool>? which = null)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        string[] ids =
        [
            .. announcement
                .Servers.Where(server => which is null || which(server))
                .Select(server => server.Id)
                .Distinct(StringComparer.Ordinal),
        ];
        return ids.Length == 0 ? [Placeholder] : ids;
    }

    public static RemoteServer Get(string id) => Get(id, Announcement);

    /// <summary>
    /// The server a row names. Skips when nothing is announced or no server of the kind the row's theory is about, and fails when
    /// the announcement is unusable.
    /// </summary>
    public static RemoteServer Get(string id, RemoteAnnouncement announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        if (id == Placeholder && !announcement.Announced)
        {
            Assert.Skip(RemoteServers.NotAnnounced);
        }

        if (id == Placeholder && announcement.Servers.Count > 0)
        {
            Assert.Skip("none of the announced servers is of the kind that this test is about");
        }

        RemoteServer? server = announcement.Servers.FirstOrDefault(server => server.Id == id);
        if (server is null)
        {
            Assert.Fail(
                $"no usable server for the row {id}; {nameof(AnnouncementTests)}.{nameof(AnnouncementTests.Announcement_is_usable)} lists the announcement's problems"
            );
        }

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
