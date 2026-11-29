namespace Darkraise.Data.Testing;

/// <summary>One line of a behaviour run: a test against a server, or the one line that says why there is none.</summary>
public sealed record BehaviourRow(string Server, string Test, string? Skip, string? Fail);

public static class BehaviourRows
{
    public static IReadOnlyList<BehaviourRow> For(DatabaseAnnouncement announcement, IReadOnlyList<BehaviourTest> tests)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        if (!announcement.Announced)
            return [new BehaviourRow("-", "-", DatabaseServers.NotAnnounced, null)];
        if (announcement.Servers.Count == 0)
            return [new BehaviourRow("-", "-", null, "no usable database server: see Announcement_is_usable")];
        return
        [
            .. from server in announcement.Servers
            from test in tests
            where test.AppliesTo(server)
            select new BehaviourRow(server.Id, test.Name, null, null),
        ];
    }
}
