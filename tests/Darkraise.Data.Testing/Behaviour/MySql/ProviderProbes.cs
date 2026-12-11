#if DATA_DRIVER_MYSQL
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// The provider's riskiest assumptions, run as hand-written SQL in the forms the translator and the save path write. Each
// probe creates and drops its own drt_ database; a failing probe's message names the fallback the provider takes. They
// check the server, not the provider: a probe fails when a MySQL version stops accepting a form, never when the
// translator stops writing it, which the Behaviour/Orm rows run through the provider catch.
public static class ProviderProbes
{
    private const string Shop =
        "CREATE TABLE `Customer` (`Id` INT PRIMARY KEY, `Name` VARCHAR(50) NOT NULL);"
        + "CREATE TABLE `Order` (`Id` INT PRIMARY KEY, `CustomerId` INT NULL, `Total` DECIMAL(18,2) NOT NULL,"
        + " `PlacedOn` DATETIME(6) NOT NULL);"
        + "INSERT INTO `Customer` VALUES (1, 'Ann'), (2, 'Bob'), (3, 'Cy');"
        + "INSERT INTO `Order` VALUES (1, 1, 10.00, '2023-05-01 10:00:00'), (2, 1, 30.00, '2024-06-01 10:00:00'),"
        + " (3, 2, 20.00, '2024-07-01 10:00:00'), (4, NULL, 5.00, '2024-08-01 10:00:00'), (5, NULL, 7.00, '2023-09-01 10:00:00')";

    // Grouped selects, a HAVING, a grouped subquery and a per-group element run under ONLY_FULL_GROUP_BY (no 1055).
    public static Task Mysql_provider_probes_grouping_with_having(DatabaseServer server, CancellationToken cancellationToken) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                string mode = await TextAsync(connection, "SELECT @@SESSION.sql_mode", null, cancellationToken)
                    .ConfigureAwait(false);
                Check.True(
                    mode.Contains("ONLY_FULL_GROUP_BY", StringComparison.Ordinal),
                    $"sql_mode holds ONLY_FULL_GROUP_BY: {mode}"
                );
                await connection.ExecuteScriptAsync(Shop, cancellationToken).ConfigureAwait(false);

                Check.Equal(
                    "1,2,30.00",
                    await RowsAsync(
                            connection,
                            "SELECT `t0`.`CustomerId`, COUNT(*), (SELECT `t2`.`Total` FROM `Order` AS `t2`"
                                + " WHERE `t2`.`CustomerId` = `t0`.`CustomerId` OR `t2`.`CustomerId` IS NULL AND `t0`.`CustomerId` IS NULL"
                                + " ORDER BY `t2`.`Total` DESC LIMIT 1) FROM `Order` AS `t0` GROUP BY `t0`.`CustomerId`"
                                + " HAVING COUNT(*) > ? AND `t0`.`CustomerId` IS NOT NULL ORDER BY `t0`.`CustomerId`",
                            p => p.Add(1),
                            r => $"{r.GetInt64(0)},{r.GetInt64(1)},{Decimal(r, 2)}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "a grouped select with HAVING and a per-group scalar subquery"
                );
                Check.Equal(
                    "2023,2 2024,3",
                    await RowsAsync(
                            connection,
                            "SELECT YEAR(`t0`.`PlacedOn`), COUNT(*) FROM `Order` AS `t0` GROUP BY YEAR(`t0`.`PlacedOn`)"
                                + " ORDER BY YEAR(`t0`.`PlacedOn`)",
                            null,
                            r => $"{r.GetInt64(0)},{r.GetInt64(1)}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "a select grouped by an expression"
                );
                Check.Equal(
                    "2",
                    await RowsAsync(
                            connection,
                            "SELECT COUNT(*) FROM (SELECT `t0`.`CustomerId` AS `c0` FROM `Order` AS `t0` GROUP BY `t0`.`CustomerId`"
                                + " HAVING COUNT(*) > ?) AS `t1`",
                            p => p.Add(1),
                            r => $"{r.GetInt64(0)}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "a grouped subquery with HAVING"
                );
                Check.Equal(
                    "-:5.00:1 -:7.00:2 1:10.00:1 1:30.00:2 2:20.00:1",
                    await RowsAsync(
                            connection,
                            "SELECT `t1`.`c0`, `t3`.`c0`, `t3`.`rn` FROM (SELECT `t0`.`CustomerId` AS `c0` FROM `Order` AS `t0`"
                                + " GROUP BY `t0`.`CustomerId`) AS `t1` LEFT JOIN (SELECT `t2`.`Total` AS `c0`, `t2`.`Id` AS `c1`,"
                                + " `t2`.`CustomerId` AS `c2`, ROW_NUMBER() OVER (PARTITION BY `t2`.`CustomerId` ORDER BY `t2`.`Id`) AS `rn`"
                                + " FROM `Order` AS `t2`) AS `t3` ON `t1`.`c0` = `t3`.`c2` OR `t1`.`c0` IS NULL AND `t3`.`c2` IS NULL"
                                + " ORDER BY `t1`.`c0`, `t3`.`rn`",
                            null,
                            r =>
                                $"{(r.IsNull(0) ? "-" : r.GetInt64(0).ToString(CultureInfo.InvariantCulture))}:{Decimal(r, 1)}:{r.GetInt64(2)}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "a per-group element joined by ROW_NUMBER"
                );
            },
            cancellationToken
        );

    // A captured value in a group key, a DISTINCT ordering and a HAVING, the same value bound to two placeholders, fails:
    // the server does not see two placeholders as one expression (1055, 3065, and 1054 for a HAVING over a column outside
    // the key). The provider takes the spec's fallback, the derived-table form, which Task 11 writes for every such key;
    // a HAVING over the derived key names it inside an aggregate (or selects it), since the merged key is not visible there.
    public static Task Mysql_provider_probes_captured_value_in_group_key(
        DatabaseServer server,
        CancellationToken cancellationToken
    ) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                await connection
                    .ExecuteScriptAsync(
                        "CREATE TABLE `t` (`x` INT NOT NULL); INSERT INTO `t` VALUES (1), (4), (5), (9)",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                (string Form, string Sql, int Error)[] refused =
                [
                    ("GROUP BY x DIV ?", "SELECT `t`.`x` DIV ? FROM `t` GROUP BY `t`.`x` DIV ? ORDER BY 1", 1055),
                    ("DISTINCT ... ORDER BY x DIV ?", "SELECT DISTINCT `t`.`x` DIV ? FROM `t` ORDER BY `t`.`x` DIV ?", 3065),
                    (
                        "HAVING x DIV ?",
                        "SELECT COUNT(*) FROM `t` GROUP BY `t`.`x` DIV ? HAVING `t`.`x` DIV ? >= 1 ORDER BY 1",
                        1054
                    ),
                ];
                foreach ((string form, string sql, int number) in refused)
                {
                    DatabaseServerException error = await Check
                        .ThrowsAsync<DatabaseServerException>(
                            () =>
                                RowsAsync(
                                    connection,
                                    sql,
                                    p =>
                                    {
                                        p.Add(4);
                                        p.Add(4);
                                    },
                                    r => $"{r.GetInt64(0)}",
                                    cancellationToken
                                ),
                            $"{form} with two placeholders"
                        )
                        .ConfigureAwait(false);
                    Check.Equal(number, error.ErrorNumber, $"the error of {form} with two placeholders");
                }

                // The derived table is merged into the outer query, so a HAVING naming its computed key fails unless the key
                // is in the select list or inside an aggregate.
                DatabaseServerException merged = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () =>
                            RowsAsync(
                                connection,
                                "SELECT COUNT(*) FROM (SELECT `t`.`x` DIV ? AS `k` FROM `t`) AS `d` GROUP BY `d`.`k` HAVING `d`.`k` >= 1",
                                p => p.Add(4),
                                r => $"{r.GetInt64(0)}",
                                cancellationToken
                            ),
                        "a HAVING naming a derived table's computed key outside the select list"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1054, merged.ErrorNumber, "the error of a HAVING naming a merged derived key");

                (string Form, string Sql, string Expected)[] fallbacks =
                [
                    (
                        "GROUP BY",
                        "SELECT `d`.`k` FROM (SELECT `t`.`x` DIV ? AS `k` FROM `t`) AS `d` GROUP BY `d`.`k` ORDER BY `d`.`k`",
                        "0 1 2"
                    ),
                    (
                        "DISTINCT ... ORDER BY",
                        "SELECT DISTINCT `d`.`k` FROM (SELECT `t`.`x` DIV ? AS `k` FROM `t`) AS `d` ORDER BY `d`.`k`",
                        "0 1 2"
                    ),
                    (
                        "HAVING",
                        "SELECT COUNT(*) FROM (SELECT `t`.`x` DIV ? AS `k` FROM `t`) AS `d` GROUP BY `d`.`k` HAVING MIN(`d`.`k`) >= 1"
                            + " ORDER BY 1",
                        "1 2"
                    ),
                ];
                foreach ((string form, string sql, string expected) in fallbacks)
                {
                    Check.Equal(
                        expected,
                        await RowsAsync(connection, sql, p => p.Add(4), r => $"{r.GetInt64(0)}", cancellationToken)
                            .ConfigureAwait(false),
                        $"the derived-table fallback of {form}"
                    );
                }
            },
            cancellationToken
        );

    // A collection projection, a paged collection by ROW_NUMBER and a split include's child statement over a paged parent.
    public static Task Mysql_provider_probes_collections_and_split_include(
        DatabaseServer server,
        CancellationToken cancellationToken
    ) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                await connection.ExecuteScriptAsync(Shop, cancellationToken).ConfigureAwait(false);
                Check.Equal(
                    "1:Ann:30.00 2:Bob:20.00 3:Cy:-",
                    await RowsAsync(
                            connection,
                            "SELECT `t0`.`Id`, `t0`.`Name`, `t2`.`c0` FROM `Customer` AS `t0` LEFT JOIN (SELECT `t1`.`Total` AS `c0`,"
                                + " `t1`.`Id` AS `c1`, `t1`.`CustomerId` AS `c2` FROM `Order` AS `t1` WHERE `t1`.`Total` > ?) AS `t2`"
                                + " ON `t0`.`Id` = `t2`.`c2` ORDER BY `t0`.`Id`, `t2`.`c1`",
                            p => p.Add(15m),
                            r => $"{r.GetInt64(0)}:{r.GetString(1)}:{(r.IsNull(2) ? "-" : Decimal(r, 2))}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "a filtered collection projection"
                );
                Check.Equal(
                    "1:10.00 2:20.00 3:-",
                    await RowsAsync(
                            connection,
                            "SELECT `t0`.`Id`, `t2`.`c0` FROM `Customer` AS `t0` LEFT JOIN (SELECT `t1`.`Total` AS `c0`,"
                                + " `t1`.`CustomerId` AS `c1`, ROW_NUMBER() OVER (PARTITION BY `t1`.`CustomerId` ORDER BY `t1`.`Id`) AS `rn`"
                                + " FROM `Order` AS `t1`) AS `t2` ON `t0`.`Id` = `t2`.`c1` AND `t2`.`rn` <= ? ORDER BY `t0`.`Id`, `t2`.`rn`",
                            p => p.Add(1),
                            r => $"{r.GetInt64(0)}:{(r.IsNull(1) ? "-" : Decimal(r, 1))}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "a paged collection by ROW_NUMBER"
                );
                Check.Equal(
                    "2:3",
                    await RowsAsync(
                            connection,
                            "SELECT `t0`.`Id`, `t1`.`Id` FROM (SELECT `t`.`Id` AS `Id` FROM `Customer` AS `t` ORDER BY `t`.`Id`"
                                + " LIMIT ? OFFSET ?) AS `t0` INNER JOIN `Order` AS `t1` ON `t0`.`Id` = `t1`.`CustomerId`"
                                + " ORDER BY `t0`.`Id`, `t1`.`Id`",
                            p =>
                            {
                                p.Add(2L);
                                p.Add(1L);
                            },
                            r => $"{r.GetInt64(0)}:{r.GetInt64(1)}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "a split include's child statement over a paged parent"
                );
            },
            cancellationToken
        );

    // The date parts the translator writes read C#'s values; DAYOFWEEK is one-based from Sunday.
    public static Task Mysql_provider_probes_date_parts(DatabaseServer server, CancellationToken cancellationToken) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                var at = new DateTime(2024, 3, 10, 13, 45, 30).AddTicks(1_234_560);
                await connection
                    .ExecuteScriptAsync(
                        "CREATE TABLE `t` (`At` DATETIME(6) NOT NULL); INSERT INTO `t` VALUES ('2024-03-10 13:45:30.123456')",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                Check.Equal(
                    $"{at.Year} {at.Month} {at.Day} {at.DayOfYear} {(int)at.DayOfWeek} {at.Hour} {at.Minute} {at.Second}",
                    await RowsAsync(
                            connection,
                            "SELECT YEAR(`At`), MONTH(`At`), DAY(`At`), DAYOFYEAR(`At`), DAYOFWEEK(`At`) - 1, HOUR(`At`),"
                                + " MINUTE(`At`), SECOND(`At`) FROM `t`",
                            null,
                            r => string.Join(' ', Enumerable.Range(0, 8).Select(i => r.GetInt64(i))),
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "the date parts"
                );
                Check.Equal(
                    at.Date,
                    await ValueAsync(
                            connection,
                            "SELECT CAST(DATE(`At`) AS DATETIME(6)) FROM `t`",
                            r => r.GetDateTime(0),
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "the date truncation"
                );
            },
            cancellationToken
        );

    // A derived table whose select list repeats a name fails with 1060, so the writer aliases duplicate names.
    public static Task Mysql_provider_probes_duplicate_names_in_derived_table(
        DatabaseServer server,
        CancellationToken cancellationToken
    ) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                await connection.ExecuteScriptAsync(Shop, cancellationToken).ConfigureAwait(false);
                DatabaseServerException error = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () =>
                            RowsAsync(
                                connection,
                                "SELECT * FROM (SELECT `c`.`Id`, `o`.`Id` FROM `Customer` AS `c` INNER JOIN `Order` AS `o`"
                                    + " ON `c`.`Id` = `o`.`CustomerId`) AS `d`",
                                null,
                                r => "",
                                cancellationToken
                            ),
                        "a derived table with two columns named Id"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1060, error.ErrorNumber, "the error of a duplicate name in a derived table");
            },
            cancellationToken
        );

    // LIMIT ? OFFSET ? and the unbounded LIMIT read rows; a negative LIMIT placeholder fails.
    public static Task Mysql_provider_probes_paging_forms(DatabaseServer server, CancellationToken cancellationToken) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                await connection.ExecuteScriptAsync(Shop, cancellationToken).ConfigureAwait(false);
                Check.Equal(
                    "2 3",
                    await RowsAsync(
                            connection,
                            "SELECT `Id` FROM `Order` ORDER BY `Id` LIMIT ? OFFSET ?",
                            p =>
                            {
                                p.Add(2L);
                                p.Add(1L);
                            },
                            r => $"{r.GetInt64(0)}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "LIMIT ? OFFSET ?"
                );
                Check.Equal(
                    "4 5",
                    await RowsAsync(
                            connection,
                            "SELECT `Id` FROM `Order` ORDER BY `Id` LIMIT 18446744073709551615 OFFSET ?",
                            p => p.Add(3L),
                            r => $"{r.GetInt64(0)}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "the unbounded LIMIT with an offset"
                );
                await Check
                    .ThrowsAsync<DatabaseException>(
                        () =>
                            RowsAsync(
                                connection,
                                "SELECT `Id` FROM `Order` ORDER BY `Id` LIMIT ?",
                                p => p.Add(-1L),
                                r => $"{r.GetInt64(0)}",
                                cancellationToken
                            ),
                        "a negative LIMIT placeholder"
                    )
                    .ConfigureAwait(false);
            },
            cancellationToken
        );

    // The year-one and year-9999 values round-trip through datetime(6) and date under strict mode. On failure the binder
    // refuses values outside 1000-9999 before any I/O and the porting guide names the range.
    public static Task Mysql_provider_probes_date_extremes(DatabaseServer server, CancellationToken cancellationToken) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                string mode = await TextAsync(connection, "SELECT @@SESSION.sql_mode", null, cancellationToken)
                    .ConfigureAwait(false);
                Check.True(mode.Contains("STRICT_TRANS_TABLES", StringComparison.Ordinal), $"sql_mode is strict: {mode}");
                await connection
                    .ExecuteScriptAsync(
                        "CREATE TABLE `t` (`Id` INT PRIMARY KEY, `At` DATETIME(6) NOT NULL, `Day` DATE NOT NULL)",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                var lowest = new DateTime(1, 1, 1, 0, 0, 0);
                DateTime highest = new DateTime(9999, 12, 31, 23, 59, 59).AddTicks(9_999_990);
                (int Id, DateTime At, DateOnly Day)[] values =
                [
                    (1, lowest, DateOnly.FromDateTime(lowest)),
                    (2, highest, DateOnly.FromDateTime(highest)),
                ];
                foreach ((int id, DateTime at, DateOnly day) in values)
                {
                    DatabaseCommand insert = connection.CreateCommand("INSERT INTO `t` VALUES (?, ?, ?)");
                    insert.Parameters.Add(id);
                    insert.Parameters.Add(at);
                    insert.Parameters.Add(day);
                    await insert.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                }
                Check.Equal(
                    string.Join(' ', values.Select(v => $"{v.At:O}|{v.Day:O}")),
                    await RowsAsync(
                            connection,
                            "SELECT `At`, `Day` FROM `t` ORDER BY `Id`",
                            null,
                            r => $"{r.GetDateTime(0):O}|{r.GetDateOnly(1):O}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "the extreme dates stored and read back (fallback: refuse values outside 1000-9999 before any I/O)"
                );
            },
            cancellationToken
        );

    public static Task Mysql_provider_probes_integer_division_by_zero(
        DatabaseServer server,
        CancellationToken cancellationToken
    ) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
                Check.Equal(
                    true,
                    await ValueAsync(connection, "SELECT 7 DIV 0", r => r.IsNull(0), cancellationToken).ConfigureAwait(false),
                    "7 DIV 0 is NULL"
                ),
            cancellationToken
        );

    // A single-table UPDATE assigns left to right: a later setter reads the value an earlier one assigned.
    public static Task Mysql_provider_probes_update_assigns_left_to_right(
        DatabaseServer server,
        CancellationToken cancellationToken
    ) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                await connection
                    .ExecuteScriptAsync(
                        "CREATE TABLE `t` (`Id` INT PRIMARY KEY, `A` INT NOT NULL, `B` INT NOT NULL);"
                            + "CREATE TABLE `u` (`K` INT PRIMARY KEY, `V` INT NOT NULL);"
                            + "INSERT INTO `t` VALUES (1, 1, 0), (2, 1, 0), (3, 1, 0);"
                            + "INSERT INTO `u` VALUES (1, 100), (5, 500)",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await RunAsync(connection, "UPDATE `t` SET `B` = `A` + 1, `A` = 10 WHERE `Id` = 1", cancellationToken)
                    .ConfigureAwait(false);
                await RunAsync(
                        connection,
                        "UPDATE `t` SET `A` = 5, `B` = (SELECT `u`.`V` FROM `u` WHERE `u`.`K` = `t`.`A`) WHERE `Id` = 2",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await RunAsync(connection, "UPDATE `t` SET `A` = `A` + 1, `B` = `A` WHERE `Id` = 3", cancellationToken)
                    .ConfigureAwait(false);
                Check.Equal(
                    "1:10,2 2:5,500 3:2,2",
                    await RowsAsync(
                            connection,
                            "SELECT `Id`, `A`, `B` FROM `t` ORDER BY `Id`",
                            null,
                            r => $"{r.GetInt64(0)}:{r.GetInt64(1)},{r.GetInt64(2)}",
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "the columns after left-to-right assignment (a setter, a correlated reader, a self-read)"
                );
            },
            cancellationToken
        );

    public static Task Mysql_provider_probes_subquery_over_update_target(
        DatabaseServer server,
        CancellationToken cancellationToken
    ) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                await connection
                    .ExecuteScriptAsync(
                        "CREATE TABLE `t` (`Id` INT PRIMARY KEY, `V` INT NOT NULL); INSERT INTO `t` VALUES (1, 0)",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                DatabaseServerException error = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () =>
                            RunAsync(connection, "UPDATE `t` AS `a` SET `a`.`V` = (SELECT COUNT(*) FROM `t`)", cancellationToken)
                                .AsTask(),
                        "an UPDATE whose subquery reads the target"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1093, error.ErrorNumber, "the error of a subquery over the UPDATE's target");
            },
            cancellationToken
        );

    // C#'s Trim() set as a REGEXP_REPLACE class removes a tab, a line feed and U+3000 on a binary-collated column.
    public static Task Mysql_provider_probes_trim_by_regexp(DatabaseServer server, CancellationToken cancellationToken) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                const string value = "\t\n　 a\tb 　\n";
                await connection
                    .ExecuteScriptAsync("CREATE TABLE `t` (`a` VARCHAR(50) NOT NULL)", cancellationToken)
                    .ConfigureAwait(false);
                DatabaseCommand insert = connection.CreateCommand("INSERT INTO `t` VALUES (?)");
                insert.Parameters.Add(value);
                await insert.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                string set = TrimSet();
                Check.Equal(
                    value.Trim(),
                    await TextAsync(
                            connection,
                            "SELECT REGEXP_REPLACE(`a`, ?, '') FROM `t`",
                            p => p.Add($"^[{set}]+|[{set}]+\\z"),
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "the value trimmed by REGEXP_REPLACE"
                );
            },
            cancellationToken
        );

    // A division and an AVG whose decimal result does not terminate, cast to DECIMAL(65,28), read as decimal.
    public static Task Mysql_provider_probes_decimal_result_scale(DatabaseServer server, CancellationToken cancellationToken) =>
        InDatabaseAsync(
            server,
            "utf8mb4_0900_bin",
            async connection =>
            {
                await connection
                    .ExecuteScriptAsync(
                        "CREATE TABLE `t` (`a` DECIMAL(65,28) NOT NULL, `b` DECIMAL(65,28) NOT NULL);"
                            + "INSERT INTO `t` VALUES (1, 3), (1, 3), (2, 3)",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                Check.Equal(
                    1m / 3m,
                    await ValueAsync(
                            connection,
                            "SELECT CAST(MIN(`a`) / MIN(`b`) AS DECIMAL(65,28)) FROM `t`",
                            r => r.GetDecimal(0),
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "a non-terminating division"
                );
                Check.Equal(
                    4m / 3m,
                    await ValueAsync(
                            connection,
                            "SELECT CAST(AVG(`a`) AS DECIMAL(65,28)) FROM `t`",
                            r => r.GetDecimal(0),
                            cancellationToken
                        )
                        .ConfigureAwait(false),
                    "a non-terminating AVG"
                );
            },
            cancellationToken
        );

    // A comparison of two parameters uses the connection collation (case-insensitive) on any database. A CAST to CHAR
    // compared with a column works on a utf8mb4_0900_bin column but fails with 1267 on a utf8mb4_general_ci one, so the
    // provider takes the spec's fallback, COLLATE utf8mb4_0900_bin on such comparisons, which works on both.
    public static async Task Mysql_provider_probes_comparisons_without_a_column(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        foreach (string collation in new[] { "utf8mb4_0900_bin", "utf8mb4_general_ci" })
        {
            await InDatabaseAsync(
                    server,
                    collation,
                    async connection =>
                    {
                        Check.Equal(
                            1L,
                            await ValueAsync(
                                    connection,
                                    "SELECT ? = ?",
                                    r => r.GetInt64(0),
                                    cancellationToken,
                                    p =>
                                    {
                                        p.Add("bob");
                                        p.Add("BOB");
                                    }
                                )
                                .ConfigureAwait(false),
                            $"'bob' = 'BOB' on a {collation} database"
                        );
                        await connection
                            .ExecuteScriptAsync(
                                "CREATE TABLE `t` (`n` INT NOT NULL, `s` VARCHAR(10) NOT NULL); INSERT INTO `t` VALUES (7, '7'), (8, '9')",
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                        const string bare = "SELECT COUNT(*) FROM `t` WHERE CAST(`t`.`n` AS CHAR) = `t`.`s`";
                        if (collation == "utf8mb4_0900_bin")
                        {
                            Check.Equal(
                                1L,
                                await ValueAsync(connection, bare, r => r.GetInt64(0), cancellationToken).ConfigureAwait(false),
                                $"CAST(x AS CHAR) = column on a {collation} database"
                            );
                        }
                        else
                        {
                            DatabaseServerException error = await Check
                                .ThrowsAsync<DatabaseServerException>(
                                    () => ValueAsync(connection, bare, r => r.GetInt64(0), cancellationToken),
                                    $"CAST(x AS CHAR) = column on a {collation} database"
                                )
                                .ConfigureAwait(false);
                            Check.Equal(
                                1267,
                                error.ErrorNumber,
                                $"the error of CAST(x AS CHAR) = column on a {collation} database"
                            );
                        }
                        Check.Equal(
                            1L,
                            await ValueAsync(
                                    connection,
                                    "SELECT COUNT(*) FROM `t` WHERE CAST(`t`.`n` AS CHAR) COLLATE utf8mb4_0900_bin = `t`.`s`",
                                    r => r.GetInt64(0),
                                    cancellationToken
                                )
                                .ConfigureAwait(false),
                            $"the COLLATE utf8mb4_0900_bin fallback on a {collation} database"
                        );
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
    }

    // The probe's own database, created with the given default collation and dropped afterwards.
    private static async Task InDatabaseAsync(
        DatabaseServer server,
        string collation,
        Func<DatabaseConnection, Task> body,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        string database = "drt_" + Guid.NewGuid().ToString("N")[..16];
        MySqlSourceOptions home = MySqlServers.Options(server);
        home.Pooling = false;
        await using var homeSource = new MySqlSource(home);
        DatabaseConnection admin = await homeSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (admin.ConfigureAwait(false))
        {
            Orm.MySqlServerScope.Track(database);
            try
            {
                await RunAsync(
                        admin,
                        $"CREATE DATABASE `{database}` DEFAULT CHARACTER SET utf8mb4 COLLATE {collation}",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            catch
            {
                Orm.MySqlServerScope.Untrack(database);
                throw;
            }
            try
            {
                MySqlSourceOptions options = MySqlServers.Options(server);
                options.Pooling = false;
                options.Database = database;
                await using var source = new MySqlSource(options);
                DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (connection.ConfigureAwait(false))
                    await body(connection).ConfigureAwait(false);
            }
            finally
            {
                await RunAsync(admin, $"DROP DATABASE IF EXISTS `{database}`", CancellationToken.None).ConfigureAwait(false);
                Orm.MySqlServerScope.Untrack(database);
            }
        }
    }

    private static ValueTask<long> RunAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken) =>
        connection.CreateCommand(sql).ExecuteAsync(cancellationToken);

    private static async Task<string> RowsAsync(
        DatabaseConnection connection,
        string sql,
        Action<ParameterWriter>? bind,
        Func<RowReader, string> row,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        bind?.Invoke(command.Parameters);
        var rows = new List<string>();
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                rows.Add(row(reader));
        }
        return string.Join(' ', rows);
    }

    private static async Task<T> ValueAsync<T>(
        DatabaseConnection connection,
        string sql,
        Func<RowReader, T> read,
        CancellationToken cancellationToken,
        Action<ParameterWriter>? bind = null
    )
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        bind?.Invoke(command.Parameters);
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"a row from {sql}");
            return read(reader);
        }
    }

    private static Task<string> TextAsync(
        DatabaseConnection connection,
        string sql,
        Action<ParameterWriter>? bind,
        CancellationToken cancellationToken
    ) => ValueAsync(connection, sql, r => r.GetString(0), cancellationToken, bind);

    private static string Decimal(RowReader reader, int ordinal) =>
        reader.GetDecimal(ordinal).ToString("0.00", CultureInfo.InvariantCulture);

    // Every character C#'s Trim() removes, as ICU escapes for a bracket class.
    private static string TrimSet()
    {
        var set = new StringBuilder();
        for (int c = 0; c <= char.MaxValue; c++)
        {
            if (char.IsWhiteSpace((char)c))
                set.Append(CultureInfo.InvariantCulture, $"\\x{{{c:X4}}}");
        }
        return set.ToString();
    }
}
#endif
