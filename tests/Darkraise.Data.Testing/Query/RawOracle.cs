#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
namespace Darkraise.Data.Testing.Query;

/// <summary>
/// <see cref="QueryOracle"/>'s schema plus what the raw SQL tests read, every object in the oracle's schema and dropped
/// with it: the view <c>book_stats</c> of <see cref="BookStat"/>, the view <c>patron_rows</c> (every <c>Patrons</c>
/// column in reverse declaration order, the mood enum, date and numeric columns cast to what the driver reads uncast),
/// <c>patron_citext</c> (the same with <c>Email</c> left <c>citext</c>) and the empty table <c>Tickets</c>. On MySQL only
/// <c>book_stats</c> and <c>patron_rows</c>, whose columns the driver reads uncast.
/// </summary>
public static class RawOracle
{
    public static async Task<QueryOracle> CreateAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellationToken).ConfigureAwait(false);
        try
        {
            if (oracle.Scope.Provider == "mysql")
            {
                await oracle.Scope.ExecuteAsync(MySqlPatronView, cancellationToken).ConfigureAwait(false);
                await oracle
                    .Scope.ExecuteAsync(
                        "CREATE VIEW book_stats AS SELECT `Name` AS title_text, `Age` AS `Copies` FROM `Patrons`",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return oracle;
            }
#if DATA_DRIVER_POSTGRES
            string schema = oracle.PostgresScope.Schema;
            string[] statements =
            [
                PatronView(schema, "patron_rows", "\"Email\"::text AS \"Email\""),
                PatronView(schema, "patron_citext", "\"Email\""),
                $"CREATE VIEW {schema}.book_stats AS SELECT \"Name\" AS title_text, \"Age\" AS \"Copies\" FROM {schema}.\"Patrons\"",
                $"CREATE TABLE {schema}.\"Tickets\" (\"Id\" serial PRIMARY KEY, \"Label\" text NOT NULL)",
            ];
            foreach (string statement in statements)
                await oracle.PostgresScope.ExecuteAsync(statement, cancellationToken).ConfigureAwait(false);
#endif
        }
        catch
        {
            await oracle.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return oracle;
    }

    private const string MySqlPatronView =
        "CREATE VIEW patron_rows AS SELECT `Photo`, `ExternalId`, `Email`, `Doc`, `Units`, `Day`, `Stamp`, `Created`, "
        + "`Mood`, `Rank`, `Tier`, `Level`, `IsActive`, `Ratio`, `Score`, `Discount`, `Balance`, `Points`, `Qty`, `Age`, "
        + "`Alias`, `Nickname`, `Name`, `Id` FROM `Patrons`";

#if DATA_DRIVER_POSTGRES
    private static string PatronView(string schema, string name, string email) =>
        $"CREATE VIEW {schema}.{name} AS SELECT \"Photo\", \"ExternalId\", {email}, \"Doc\", "
        + "\"Units\"::integer AS \"Units\", \"Day\"::timestamp AS \"Day\", \"Stamp\", \"Created\", "
        + "\"Mood\"::text AS \"Mood\", \"Rank\", \"Tier\", \"Level\", \"IsActive\", \"Ratio\", \"Score\", \"Discount\", "
        + $"\"Balance\", \"Points\", \"Qty\", \"Age\", \"Alias\", \"Nickname\", \"Name\", \"Id\" FROM {schema}.\"Patrons\"";
#endif
}
#endif
