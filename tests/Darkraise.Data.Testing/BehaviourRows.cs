namespace Darkraise.Data.Testing;

/// <summary>One line of a behaviour run: a test against a server, or the one line that says why there is none.</summary>
public sealed record BehaviourRow(string Server, string Test, string? Skip, string? Fail);

public static class BehaviourRows
{
    /// <summary>
    /// The variable that narrows a run: comma-separated substrings, and a test runs when its name contains one of them.
    /// Unset or empty runs every test; a value that matches no test is one failing row. No CI workflow sets it.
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
        // A misspelt filter would otherwise run nothing and pass.
        if (names.Length > 0 && !tests.Any(test => names.Any(name => test.Name.Contains(name, StringComparison.Ordinal))))
            return [new BehaviourRow("-", "-", null, $"{FilterVariable} matches no behaviour test")];
        BehaviourRow[] rows =
        [
            .. from server in announcement.Servers
            from test in tests
            where test.AppliesTo(server)
            where names.Length == 0 || names.Any(name => test.Name.Contains(name, StringComparison.Ordinal))
            select new BehaviourRow(server.Id, test.Name, null, null),
        ];
        // Likewise a filter naming only tests of a provider no announced server runs.
        if (names.Length > 0 && rows.Length == 0)
            return [new BehaviourRow("-", "-", null, $"{FilterVariable} matches no behaviour test an announced server runs")];
        return rows;
    }
}
