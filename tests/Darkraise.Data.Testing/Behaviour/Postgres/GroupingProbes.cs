#if DATA_DRIVER_POSTGRES
using System.Data;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The SQL forms grouping, set operations and subqueries are written in (spec §5), held as rows on every PostgreSQL
// version: each probe runs in one transaction it rolls back, over temporary tables, in the session time zone
// Asia/Ho_Chi_Minh, so a form that read the session's zone instead of UTC would return other rows. Every result column
// is cast to text and a result is compared as rows joined by ';', columns by ',' and NULL written null.
//
// The orders: customer 1 has three (totals 10, 10, 20; notes x, NULL, x), customer 2 one (5, NULL), customer 3 none,
// and two have no customer (7, y; 8, NULL).
public static class GroupingProbes
{
    private const string Seed = """
        CREATE TEMP TABLE "C" ("Id" int PRIMARY KEY, "Name" text NOT NULL);
        INSERT INTO "C" VALUES (1, 'a'), (2, 'b'), (3, 'c');
        CREATE TEMP TABLE "O" ("Id" int PRIMARY KEY, "CustomerId" int NULL, "Total" numeric NOT NULL, "Note" text NULL);
        INSERT INTO "O" VALUES (1, 1, 10, 'x'), (2, 1, 10, NULL), (3, 1, 20, 'x'), (4, 2, 5, NULL), (5, NULL, 7, 'y'), (6, NULL, 8, NULL);
        """;

    public static Task Grouped_selects(DatabaseServer server, CancellationToken cancellation) =>
        ProbeAsync(
            server,
            async probe =>
            {
                Check.Equal(
                    "5,6",
                    await probe.RowsAsync("""SELECT ($1)::text, count(*)::text FROM "O" GROUP BY $1""", 5).ConfigureAwait(false),
                    "a parameter as the whole group key makes one group (Q1)"
                );

                Check.Equal(
                    "2,3;3,1;null,2",
                    await probe
                        .RowsAsync(
                            """
                            SELECT ("CustomerId" + $1)::text, count(*)::text FROM "O"
                            GROUP BY "CustomerId" + $1 ORDER BY "CustomerId" + $1 NULLS LAST
                            """,
                            1
                        )
                        .ConfigureAwait(false),
                    "one placeholder in GROUP BY and the select list (P2b)"
                );
                Check.Equal(
                    "42803",
                    await probe
                        .FailsAsync("""SELECT "CustomerId" + $1, count(*) FROM "O" GROUP BY "CustomerId" + $2""", 1, 1)
                        .ConfigureAwait(false),
                    "two placeholders for one key value (P2b)"
                );

                Check.Equal(
                    "2;1",
                    await probe
                        .RowsAsync(
                            """
                            SELECT DISTINCT count(*)::text, count(*) FROM "O" GROUP BY "Total"
                            HAVING count(*) >= $1 ORDER BY count(*) DESC LIMIT $2
                            """,
                            1,
                            5,
                            columns: 1
                        )
                        .ConfigureAwait(false),
                    "DISTINCT with GROUP BY, HAVING on a parameter, an aggregate ordering and a limit (Q6)"
                );

                Check.Equal(
                    "1,3,40,2;2,0,null,1;null,0,null,2",
                    await probe
                        .RowsAsync(
                            """
                            SELECT "CustomerId"::text,
                                   COUNT(CASE WHEN "Total" >= $1 THEN 1 END)::text,
                                   SUM(CASE WHEN "Total" >= $1 THEN "Total" END)::text,
                                   (COUNT(DISTINCT "Note") + COALESCE(MAX(CASE WHEN "Note" IS NULL THEN 1 ELSE 0 END), 0))::text
                            FROM "O" GROUP BY "CustomerId" ORDER BY "CustomerId" NULLS LAST
                            """,
                            10m
                        )
                        .ConfigureAwait(false),
                    "filtered aggregates and a distinct count counting NULL once, per group (Q5)"
                );
                Check.Equal(
                    "0,null,0",
                    await probe
                        .RowsAsync(
                            """
                            SELECT (SELECT COUNT(CASE WHEN "Total" >= $1 THEN 1 END) FROM "O" WHERE "CustomerId" = 3)::text,
                                   (SELECT SUM(CASE WHEN "Total" >= $1 THEN "Total" END) FROM "O" WHERE "CustomerId" = 3)::text,
                                   (SELECT COUNT(DISTINCT "Note") + COALESCE(MAX(CASE WHEN "Note" IS NULL THEN 1 ELSE 0 END), 0)
                                    FROM "O" WHERE "CustomerId" = 3)::text
                            """,
                            10m
                        )
                        .ConfigureAwait(false),
                    "the same aggregates in scalar subqueries over no row (Q5)"
                );
            },
            cancellation
        );

    public static Task Subqueries_of_grouped_selects(DatabaseServer server, CancellationToken cancellation) =>
        ProbeAsync(
            server,
            async probe =>
            {
                Check.Equal(
                    "42803",
                    await probe
                        .FailsAsync(
                            """
                            SELECT o."CustomerId" + $1,
                                   (SELECT count(*) FROM "O" AS i WHERE i."CustomerId" = o."CustomerId" + $1)
                            FROM "O" AS o GROUP BY o."CustomerId" + $1
                            """,
                            0
                        )
                        .ConfigureAwait(false),
                    "a subquery of a grouped select reading an expression key's column (Q2)"
                );

                Check.Equal(
                    "1,3,3;2,1,1;null,2,0",
                    await probe
                        .RowsAsync(
                            """
                            SELECT t."k"::text, t."c"::text,
                                   (SELECT count(*) FROM "O" AS i WHERE i."CustomerId" = t."k")::text
                            FROM (SELECT o."CustomerId" + $1 AS "k", count(*) AS "c" FROM "O" AS o GROUP BY o."CustomerId" + $1) AS t
                            ORDER BY t."k" NULLS LAST
                            """,
                            0
                        )
                        .ConfigureAwait(false),
                    "the same subquery over the grouped select wrapped as a derived table (Q2, A35)"
                );
            },
            cancellation
        );

    public static Task Correlated_subqueries(DatabaseServer server, CancellationToken cancellation) =>
        ProbeAsync(
            server,
            async probe =>
            {
                Check.Equal(
                    "1,2;2,1;3,0",
                    await probe
                        .RowsAsync(
                            """
                            SELECT c."Id"::text,
                                   (SELECT count(*) FROM (SELECT o."Id" FROM "O" AS o WHERE o."CustomerId" = c."Id"
                                                          ORDER BY o."Id" LIMIT $1) AS d)::text
                            FROM "C" AS c ORDER BY c."Id"
                            """,
                            2
                        )
                        .ConfigureAwait(false),
                    "a derived table inside a scalar subquery reads the outer row (P1)"
                );

                Check.Equal(
                    "1,20;2,5;3,0",
                    await probe
                        .RowsAsync(
                            """
                            SELECT c."Id"::text,
                                   COALESCE((SELECT o."Total" FROM "O" AS o WHERE o."CustomerId" = c."Id"
                                             ORDER BY o."Total" DESC LIMIT 1), $1)::text
                            FROM "C" AS c ORDER BY c."Id"
                            """,
                            0m
                        )
                        .ConfigureAwait(false),
                    "COALESCE around a paged scalar subquery (Q10)"
                );

                Check.Equal(
                    "1;2",
                    await probe
                        .RowsAsync(
                            """
                            SELECT c."Id"::text FROM "C" AS c
                            WHERE EXISTS (
                                SELECT 1 FROM ((SELECT o."Id" FROM "O" AS o WHERE o."CustomerId" = c."Id" ORDER BY o."Id" LIMIT $1)
                                               UNION
                                               (SELECT o."Id" FROM "O" AS o WHERE o."CustomerId" = c."Id" AND o."Total" > $2)) AS u)
                            ORDER BY c."Id"
                            """,
                            1,
                            100m
                        )
                        .ConfigureAwait(false),
                    "a set operation with a paged operand inside a correlated EXISTS (Q8)"
                );

                Check.Equal(
                    "2,5",
                    await probe
                        .RowsAsync(
                            """
                            SELECT c."Id"::text, (SELECT o."Total" FROM "O" AS o WHERE o."CustomerId" = c."Id")::text
                            FROM "C" AS c WHERE c."Id" = $1
                            """,
                            2
                        )
                        .ConfigureAwait(false),
                    "a scalar subquery with no LIMIT over one row (A11)"
                );
                Check.Equal(
                    "21000",
                    await probe
                        .FailsAsync(
                            """
                            SELECT c."Id", (SELECT o."Total" FROM "O" AS o WHERE o."CustomerId" = c."Id")
                            FROM "C" AS c WHERE c."Id" = $1
                            """,
                            1
                        )
                        .ConfigureAwait(false),
                    "a scalar subquery with no LIMIT over two rows (A11)"
                );
            },
            cancellation
        );

    public static Task Set_operations(DatabaseServer server, CancellationToken cancellation) =>
        ProbeAsync(
            server,
            async probe =>
            {
                const string Customer1 = """SELECT "Total" FROM "O" WHERE "CustomerId" = $1""";
                const string Customer2 = """SELECT "Total" FROM "O" WHERE "CustomerId" = $2""";
                Check.Equal(
                    "5;10;20",
                    await probe
                        .RowsAsync(
                            $"""SELECT u."Total"::text FROM (({Customer1}) UNION ({Customer2})) AS u ORDER BY u."Total" """,
                            1,
                            2
                        )
                        .ConfigureAwait(false),
                    "UNION as a derived table (Q11)"
                );
                Check.Equal(
                    "5;10;10;20",
                    await probe
                        .RowsAsync(
                            $"""SELECT u."Total"::text FROM (({Customer1}) UNION ALL ({Customer2})) AS u ORDER BY u."Total" """,
                            1,
                            2
                        )
                        .ConfigureAwait(false),
                    "UNION ALL as a derived table (Q11)"
                );

                const string Notes1 = """SELECT "Note" FROM "O" WHERE "CustomerId" = $1""";
                const string NotesNone = """SELECT "Note" FROM "O" WHERE "CustomerId" IS NULL""";
                Check.Equal(
                    "null",
                    await probe
                        .RowsAsync($"""SELECT u."Note" FROM (({Notes1}) INTERSECT ({NotesNone})) AS u""", 1)
                        .ConfigureAwait(false),
                    "INTERSECT as a derived table, NULL equal to NULL (Q11)"
                );
                Check.Equal(
                    "x",
                    await probe
                        .RowsAsync($"""SELECT u."Note" FROM (({Notes1}) EXCEPT ({NotesNone})) AS u""", 1)
                        .ConfigureAwait(false),
                    "EXCEPT as a derived table (Q11)"
                );

                Check.Equal(
                    "1;3;5;6",
                    await probe
                        .RowsAsync(
                            """
                            SELECT u."Id"::text FROM ((SELECT "Id" FROM "O" ORDER BY "Total" DESC, "Id" LIMIT $1)
                                                      UNION ALL
                                                      (SELECT "Id" FROM "O" WHERE "CustomerId" IS NULL)) AS u
                            ORDER BY u."Id"
                            """,
                            2
                        )
                        .ConfigureAwait(false),
                    "a paged operand keeps its ORDER BY and LIMIT inside its parentheses (Q11)"
                );
            },
            cancellation
        );

    public static Task Numbered_joins(DatabaseServer server, CancellationToken cancellation) =>
        ProbeAsync(
            server,
            async probe =>
            {
                Check.Equal(
                    "1,3;1,1;2,4;null,6;null,5",
                    await probe
                        .RowsAsync(
                            """
                            SELECT g."k"::text, r."Id"::text
                            FROM (SELECT "CustomerId" AS "k" FROM "O" GROUP BY "CustomerId") AS g
                            LEFT JOIN (SELECT o."Id", o."CustomerId",
                                              ROW_NUMBER() OVER (PARTITION BY o."CustomerId" ORDER BY o."Total" DESC, o."Id") AS "rn"
                                       FROM "O" AS o) AS r
                                ON (g."k" = r."CustomerId" OR (g."k" IS NULL AND r."CustomerId" IS NULL)) AND r."rn" <= $1
                            ORDER BY g."k" NULLS LAST, r."rn"
                            """,
                            2
                        )
                        .ConfigureAwait(false),
                    "the per-group replay joined NULL to NULL, numbered and limited (P7, Q7)"
                );

                Check.Equal(
                    "5,1;7,2;8,3;10,4;20,5",
                    await probe
                        .RowsAsync(
                            """
                            SELECT d."Total"::text, (ROW_NUMBER() OVER (ORDER BY d."Total"))::text
                            FROM (SELECT DISTINCT "Total" FROM "O") AS d ORDER BY d."Total"
                            """
                        )
                        .ConfigureAwait(false),
                    "a distinct select wrapped first is numbered over its distinct rows"
                );
                Check.Equal(
                    "6",
                    await probe
                        .RowsAsync(
                            """
                            SELECT count(*)::text FROM (SELECT DISTINCT "Total", ROW_NUMBER() OVER (ORDER BY "Total") FROM "O") AS d
                            """
                        )
                        .ConfigureAwait(false),
                    "numbered in the distinct select itself, the duplicates come back"
                );

                Check.Equal(
                    "1,1;1,2;2,null;3,null",
                    await probe
                        .RowsAsync(
                            """
                            SELECT c."Id"::text, r."Id"::text FROM "C" AS c
                            LEFT JOIN (SELECT o."Id", o."CustomerId",
                                              ROW_NUMBER() OVER (PARTITION BY o."CustomerId" ORDER BY o."Id") AS "rn"
                                       FROM "O" AS o LEFT JOIN "C" AS oc ON oc."Id" = o."CustomerId"
                                       WHERE oc."Name" <> $1) AS r
                                ON c."Id" = r."CustomerId" AND r."rn" <= $2
                            ORDER BY c."Id", r."rn"
                            """,
                            "b",
                            2
                        )
                        .ConfigureAwait(false),
                    "a numbered derived table whose filter reads a joined reference table (A19)"
                );
            },
            cancellation
        );

    public static Task Date_parts(DatabaseServer server, CancellationToken cancellation) =>
        ProbeAsync(
            server,
            async probe =>
            {
                // Row 1 is a Sunday 23:30:59.75 UTC, which is Monday 06:30 in the session's zone; row 2 is 30 minutes after
                // the next UTC midnight, row 3 15 minutes before it, row 4 another year and month.
                await probe
                    .RunAsync(
                        """
                        CREATE TEMP TABLE "D" ("Id" int PRIMARY KEY, "P" timestamptz NOT NULL, "L" timestamp NOT NULL,
                                               "A" time NOT NULL, "Dt" date NOT NULL);
                        INSERT INTO "D" VALUES
                            (1, '2026-01-04 23:30:59.75+00', '2026-01-04 23:30:59.75', '23:30:59.75', '2026-01-04'),
                            (2, '2026-01-05 00:30:00+00', '2026-01-05 00:30:00', '00:30:00', '2026-01-05'),
                            (3, '2026-01-04 23:45:00+00', '2026-01-04 23:45:00', '23:45:00', '2026-01-04'),
                            (4, '2025-03-01 12:00:00+00', '2025-03-01 12:00:00', '12:00:00', '2025-03-01');
                        """
                    )
                    .ConfigureAwait(false);

                Check.Equal(
                    "2026,1,4,4,0,23,30,59",
                    await probe
                        .RowsAsync(
                            """
                            SELECT EXTRACT(YEAR FROM "P" AT TIME ZONE 'UTC')::integer::text,
                                   EXTRACT(MONTH FROM "P" AT TIME ZONE 'UTC')::integer::text,
                                   EXTRACT(DAY FROM "P" AT TIME ZONE 'UTC')::integer::text,
                                   EXTRACT(DOY FROM "P" AT TIME ZONE 'UTC')::integer::text,
                                   EXTRACT(DOW FROM "P" AT TIME ZONE 'UTC')::integer::text,
                                   EXTRACT(HOUR FROM "P" AT TIME ZONE 'UTC')::integer::text,
                                   EXTRACT(MINUTE FROM "P" AT TIME ZONE 'UTC')::integer::text,
                                   EXTRACT(SECOND FROM date_trunc('second', "P" AT TIME ZONE 'UTC'))::integer::text
                            FROM "D" WHERE "Id" = $1
                            """,
                            1
                        )
                        .ConfigureAwait(false),
                    "each field of a timestamptz read at UTC (Q3)"
                );
                Check.Equal(
                    "59,59,59,60",
                    await probe
                        .RowsAsync(
                            """
                            SELECT EXTRACT(SECOND FROM date_trunc('second', "A"))::integer::text,
                                   EXTRACT(SECOND FROM date_trunc('second', "L"))::integer::text,
                                   EXTRACT(SECOND FROM date_trunc('second', "P"))::integer::text,
                                   EXTRACT(SECOND FROM "L")::integer::text
                            FROM "D" WHERE "Id" = $1
                            """,
                            1
                        )
                        .ConfigureAwait(false),
                    "seconds truncated on time, timestamp and timestamptz; untruncated they round (Q3)"
                );

                Check.Equal(
                    "2026-01-04 00:00:00,timestamp without time zone,2026-01-04 00:00:00,timestamp with time zone,"
                        + "2026-01-04 00:00:00,timestamp without time zone,2026-01-04 17:00:00",
                    await probe
                        .RowsAsync(
                            """
                            SELECT date_trunc('day', "L")::text, pg_typeof(date_trunc('day', "L"))::text,
                                   (date_trunc('day', "P", 'UTC') AT TIME ZONE 'UTC')::text,
                                   pg_typeof(date_trunc('day', "P", 'UTC'))::text,
                                   date_trunc('day', "P" AT TIME ZONE 'UTC')::text,
                                   pg_typeof(date_trunc('day', "P" AT TIME ZONE 'UTC'))::text,
                                   (date_trunc('day', "P") AT TIME ZONE 'UTC')::text
                            FROM "D" WHERE "Id" = $1
                            """,
                            1
                        )
                        .ConfigureAwait(false),
                    "the three day truncations and their result types; the plain one truncates in the session's zone (Q4)"
                );

                Check.Equal(
                    "0,1",
                    await probe
                        .RowsAsync(
                            """
                            SELECT EXTRACT(DOW FROM "Dt")::integer::text, EXTRACT(DOW FROM "P")::integer::text
                            FROM "D" WHERE "Id" = $1
                            """,
                            1
                        )
                        .ConfigureAwait(false),
                    "DOW is 0 for a Sunday; a timestamptz read without AT TIME ZONE is the session's Monday (Q9)"
                );

                Check.Equal(
                    "2025-03-01 00:00:00,1;2026-01-04 00:00:00,2;2026-01-05 00:00:00,1",
                    await probe
                        .RowsAsync(
                            """
                            SELECT date_trunc('day', "P" AT TIME ZONE 'UTC')::text, count(*)::text FROM "D"
                            GROUP BY date_trunc('day', "P" AT TIME ZONE 'UTC') ORDER BY date_trunc('day', "P" AT TIME ZONE 'UTC')
                            """
                        )
                        .ConfigureAwait(false),
                    "grouping by the UTC day (Q12)"
                );
            },
            cancellation
        );

    private static async Task ProbeAsync(DatabaseServer server, Func<Probe, Task> body, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                Probe probe = new(connection, cancellation);
                await probe.RunAsync("SET LOCAL TIME ZONE 'Asia/Ho_Chi_Minh'").ConfigureAwait(false);
                await probe.RunAsync(Seed).ConfigureAwait(false);
                await body(probe).ConfigureAwait(false);
                await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
            }
        }
    }

    private sealed class Probe(DatabaseConnection connection, CancellationToken cancellation)
    {
        /// <summary>Runs each statement of <paramref name="script"/> in turn; none holds a semicolon inside a literal.</summary>
        public async Task RunAsync(string script)
        {
            foreach (
                string statement in script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            )
                await connection.CreateCommand(statement).ExecuteAsync(cancellation).ConfigureAwait(false);
        }

        /// <summary>The rows of <paramref name="sql"/>, every column read as text.</summary>
        public async Task<string> RowsAsync(string sql, params object[] parameters) =>
            await ReadAsync(sql, parameters, null).ConfigureAwait(false);

        /// <summary>The rows of <paramref name="sql"/>, only the first <paramref name="columns"/> columns read as text.</summary>
        public async Task<string> RowsAsync(string sql, object first, object second, int columns) =>
            await ReadAsync(sql, [first, second], columns).ConfigureAwait(false);

        /// <summary>The SQLSTATE <paramref name="sql"/> fails with, run under a savepoint so the transaction goes on.</summary>
        public async Task<string> FailsAsync(string sql, params object[] parameters)
        {
            await RunAsync("SAVEPOINT probe").ConfigureAwait(false);
            try
            {
                await ReadAsync(sql, parameters, 0).ConfigureAwait(false);
            }
            catch (DatabaseServerException failure)
            {
                await RunAsync("ROLLBACK TO SAVEPOINT probe").ConfigureAwait(false);
                return failure.SqlState;
            }
            await RunAsync("RELEASE SAVEPOINT probe").ConfigureAwait(false);
            return "none";
        }

        private async Task<string> ReadAsync(string sql, object[] parameters, int? columns)
        {
            DatabaseCommand command = connection.CreateCommand(sql);
            foreach (object parameter in parameters)
            {
                switch (parameter)
                {
                    case int value:
                        command.Parameters.Add(value);
                        break;
                    case decimal value:
                        command.Parameters.Add(value);
                        break;
                    case string value:
                        command.Parameters.Add(value);
                        break;
                    default:
                        throw new ArgumentException($"A probe parameter of type {parameter.GetType().Name}.", nameof(parameters));
                }
            }
            RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            List<string> rows = [];
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellation).ConfigureAwait(false))
                {
                    int count = columns ?? reader.FieldCount;
                    string[] values = new string[count];
                    for (int i = 0; i < count; i++)
                        values[i] = reader.IsNull(i) ? "null" : reader.GetString(i);
                    rows.Add(string.Join(',', values));
                }
            }
            return string.Join(';', rows);
        }
    }
}
#endif
