using System.Runtime.CompilerServices;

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

    /// <summary>The server of every server-less check's row.</summary>
    public const string LocalServer = "local";

    public static IReadOnlyList<BehaviourRow> For(DatabaseAnnouncement announcement, IReadOnlyList<BehaviourTest> tests) =>
        For(announcement, tests, [], Environment.GetEnvironmentVariable(FilterVariable));

    // Preferred over the overload with local checks when the third argument is a null literal.
    [OverloadResolutionPriority(1)]
    public static IReadOnlyList<BehaviourRow> For(
        DatabaseAnnouncement announcement,
        IReadOnlyList<BehaviourTest> tests,
        string? filter
    ) => For(announcement, tests, [], filter);

    public static IReadOnlyList<BehaviourRow> For(
        DatabaseAnnouncement announcement,
        IReadOnlyList<BehaviourTest> tests,
        IReadOnlyList<BehaviourTest> local
    ) => For(announcement, tests, local, Environment.GetEnvironmentVariable(FilterVariable));

    /// <summary>
    /// One row per server-less check the filter keeps, first, then the rows of the server tests. A check that names a
    /// provider is left out where servers are announced and none is that provider's: a build with the other drivers alone
    /// does not hold it, and runs against the same servers must list the same rows.
    /// </summary>
    public static IReadOnlyList<BehaviourRow> For(
        DatabaseAnnouncement announcement,
        IReadOnlyList<BehaviourTest> tests,
        IReadOnlyList<BehaviourTest> local,
        string? filter
    )
    {
        ArgumentNullException.ThrowIfNull(announcement);
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(local);
        string[] names = filter?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
        bool Kept(BehaviourTest test) =>
            names.Length == 0 || names.Any(name => test.Name.Contains(name, StringComparison.Ordinal));

        BehaviourRow[] localRows =
        [
            .. from check in local
            where Kept(check)
            where announcement.Servers.Count == 0 || announcement.Servers.Any(check.AppliesTo)
            select new BehaviourRow(LocalServer, check.Name, null, null),
        ];
        if (!announcement.Announced)
            return [.. localRows, new BehaviourRow("-", "-", DatabaseServers.NotAnnounced, null)];
        if (announcement.Servers.Count == 0)
            return [.. localRows, new BehaviourRow("-", "-", null, "no usable database server: see Announcement_is_usable")];
        // A misspelt filter would otherwise run nothing and pass.
        if (names.Length > 0 && !local.Any(Kept) && !tests.Any(Kept))
            return [new BehaviourRow("-", "-", null, $"{FilterVariable} matches no behaviour test")];
        BehaviourRow[] rows =
        [
            .. from server in announcement.Servers
            from test in tests
            where test.AppliesTo(server)
            where Kept(test)
            select new BehaviourRow(server.Id, test.Name, null, null),
        ];
        // Likewise a filter naming only tests of a provider no announced server runs.
        if (names.Length > 0 && rows.Length == 0 && localRows.Length == 0)
            return [new BehaviourRow("-", "-", null, $"{FilterVariable} matches no behaviour test an announced server runs")];
        return [.. localRows, .. rows];
    }

    /// <summary>The test a row runs and the server it runs against: <see cref="DatabaseServers.Local"/> for a server-less check.</summary>
    public static (BehaviourTest Test, DatabaseServer Server) Resolve(
        BehaviourRow row,
        DatabaseAnnouncement announcement,
        IReadOnlyList<BehaviourTest> tests,
        IReadOnlyList<BehaviourTest> local
    )
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(announcement);
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(local);
        return row.Server == LocalServer
            ? (local.First(check => check.Name == row.Test), DatabaseServers.Local)
            : (tests.First(test => test.Name == row.Test), announcement.Servers.First(server => server.Id == row.Server));
    }
}
