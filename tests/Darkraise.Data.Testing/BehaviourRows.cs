namespace Darkraise.Data.Testing;

/// <summary>One line of a behaviour run: a test against a server, or the one line that says why there is none.</summary>
public sealed record BehaviourRow(string Server, string Test, string? Skip, string? Fail);

public static class BehaviourRows
{
    /// <summary>
    /// The variable that narrows a run: comma-separated substrings, and a test runs when its name contains one of them.
    /// Unset or empty runs every test. No CI workflow sets it.
    /// </summary>
    public const string FilterVariable = "DARKRAISE_DATA_TESTS";

    public static IReadOnlyList<BehaviourRow> For(DatabaseAnnouncement announcement, IReadOnlyList<BehaviourTest> tests) =>
        For(announcement, tests, Environment.GetEnvironmentVariable(FilterVariable));

    public static IReadOnlyList<BehaviourRow> For(
        DatabaseAnnouncement announcement,
        IReadOnlyList<BehaviourTest> tests,
        string? filter
    )
    {
        ArgumentNullException.ThrowIfNull(announcement);
        string[] names = filter?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (!announcement.Announced)
            return [new BehaviourRow("-", "-", DatabaseServers.NotAnnounced, null)];
        if (announcement.Servers.Count == 0)
            return [new BehaviourRow("-", "-", null, "no usable database server: see Announcement_is_usable")];
        return
        [
            .. from server in announcement.Servers
            from test in tests
            where test.AppliesTo(server)
            where names.Length == 0 || names.Any(name => test.Name.Contains(name, StringComparison.Ordinal))
            select new BehaviourRow(server.Id, test.Name, null, null),
        ];
    }
}
