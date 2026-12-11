using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Sql;

public sealed class MySqlExpressionTests
{
    private const string From = " FROM `Rows` AS `t0`";
    private const string Escape = " ESCAPE CHAR(92 USING utf8mb4)";

    [Fact]
    public void Forms()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());
        IQueryable<MySqlExpressionRow> rows = context.Rows;
        int n = 3;
        decimal d = 3m;
        string s = "a%";

        Assert.EndsWith("WHERE `t0`.`Age` DIV ? > ?", Sql(context, rows.Where(r => r.Age / n > 1)), StringComparison.Ordinal);
        Assert.Equal("SELECT CAST(`t0`.`Balance` / ? AS DECIMAL(65,28))" + From, Sql(context, rows.Select(r => r.Balance / d)));
        Assert.EndsWith(
            "WHERE `t0`.`Nick` <=> `t0`.`Alias`",
            Sql(context, rows.Where(r => r.Nick == r.Alias)),
            StringComparison.Ordinal
        );
        Assert.Equal("SELECT CONCAT(`t0`.`Name`, ?)" + From, Sql(context, rows.Select(r => r.Name + s)));
        Assert.EndsWith(
            "WHERE LOCATE(?, `t0`.`Name`) > 0",
            Sql(context, rows.Where(r => r.Name.Contains(s))),
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "WHERE `t0`.`Name` LIKE ?" + Escape,
            Sql(context, rows.Where(r => r.Name.StartsWith(s))),
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "AND LEFT(`t0`.`Name`, CHAR_LENGTH(`t0`.`Nick`)) = `t0`.`Nick`",
            Sql(context, rows.Where(r => r.Nick != null && r.Name.StartsWith(r.Nick))),
            StringComparison.Ordinal
        );

        (string trim, IReadOnlyList<object?> trimValues) = Statement(context, rows.Select(r => r.Name.Trim()));
        Assert.Equal("SELECT REGEXP_REPLACE(`t0`.`Name`, ?, '')" + From, trim);
        string pattern = Assert.IsType<string>(Assert.Single(trimValues));
        Assert.StartsWith("^[\\x{0009}", pattern, StringComparison.Ordinal);
        Assert.Contains("\\x{3000}]+|[", pattern, StringComparison.Ordinal);
        Assert.EndsWith("]+\\z", pattern, StringComparison.Ordinal);

        Assert.Equal(
            "SELECT YEAR(`t0`.`At`), MONTH(`t0`.`At`), DAY(`t0`.`At`), DAYOFYEAR(`t0`.`At`), (DAYOFWEEK(`t0`.`At`) - 1), "
                + "HOUR(`t0`.`At`), MINUTE(`t0`.`At`), SECOND(`t0`.`At`), CAST(DATE(`t0`.`At`) AS DATETIME(6))"
                + From,
            Sql(
                context,
                rows.Select(r => new
                {
                    r.At.Year,
                    r.At.Month,
                    r.At.Day,
                    r.At.DayOfYear,
                    r.At.DayOfWeek,
                    r.At.Hour,
                    r.At.Minute,
                    r.At.Second,
                    r.At.Date,
                })
            )
        );

        Assert.Equal(
            "SELECT CAST(COALESCE(SUM(`t0`.`Age`), 0) AS SIGNED)" + From,
            Sql(context, rows.Select(r => r.Age), TerminalOperator.Sum)
        );
        Assert.Equal(
            "SELECT AVG(CAST(`t0`.`Age` AS DOUBLE))" + From,
            Sql(context, rows.Select(r => r.Age), TerminalOperator.Average)
        );
        Assert.Equal(
            "SELECT CAST(AVG(`t0`.`Balance`) AS DECIMAL(65,28))" + From,
            Sql(context, rows.Select(r => r.Balance), TerminalOperator.Average)
        );

        string union = Sql(
            context,
            rows.Where(r => r.Age > n).Select(r => r.Id).Union(rows.Where(r => r.Age < n).Select(r => r.Id))
        );
        Assert.Contains(
            "FROM ((SELECT `t0`.`Id` AS `c0` FROM `Rows` AS `t0` WHERE `t0`.`Age` > ?) UNION (SELECT `t",
            union,
            StringComparison.Ordinal
        );

        string inSubquery = Sql(context, rows.Where(r => rows.Where(o => o.Age > n).Select(o => o.Id).Contains(r.Id)));
        Assert.DoesNotContain(" IN (SELECT", inSubquery, StringComparison.Ordinal);
        Assert.DoesNotContain(" IN(SELECT", inSubquery, StringComparison.Ordinal);
    }

    // Task 1's probe: a captured value in a group key is computed once in a derived table, and the merged table's key is
    // named inside MIN in HAVING and ORDER BY.
    [Fact]
    public void Group_key_holding_a_parameter()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());
        int n = 4;
        string having = Sql(
            context,
            context.Rows.GroupBy(r => r.Age / n).Where(g => g.Key >= 1).Select(g => new { g.Key, Count = g.Count() })
        );
        const string inner =
            "FROM (SELECT `t0`.`Id` AS `c0`, `t0`.`Age` AS `c1`, `t0`.`Alias` AS `c2`, `t0`.`At` AS `c3`, `t0`.`Balance` AS `c4`, "
            + "`t0`.`Doc` AS `c5`, `t0`.`Name` AS `c6`, `t0`.`Nick` AS `c7`, `t0`.`Age` DIV ? AS `c8` FROM `Rows` AS `t0`) AS `t1` "
            + "GROUP BY `t1`.`c8`";
        Assert.Equal("SELECT `t1`.`c8`, CAST(COUNT(*) AS SIGNED) " + inner + " HAVING MIN(`t1`.`c8`) >= ?", having);
        string ordered = Sql(context, context.Rows.GroupBy(r => r.Age / n).OrderBy(g => g.Key).Select(g => g.Count()));
        Assert.Equal("SELECT CAST(COUNT(*) AS SIGNED) " + inner + " ORDER BY MIN(`t1`.`c8`)", ordered);
    }

    [Fact]
    public void Derived_table_names_are_unique()
    {
        var inner = new SelectExpression(
            new SqlJoinSource(
                new SqlTableSource(new SqlTable(null, "A"), "a"),
                new SqlTableSource(new SqlTable(null, "B"), "b"),
                SqlJoinKind.Cross,
                null
            ),
            null,
            [],
            null,
            null,
            false,
            [new(Column("a", "Id"), null), new(Column("b", "Id"), null), new(Column("b", "id"), null)]
        );
        var outer = new SelectExpression(
            new SqlDerivedSource(inner, "d"),
            null,
            [],
            null,
            null,
            false,
            [new(Column("d", "Id"), null)]
        );
        Assert.Equal(
            "SELECT `d`.`Id` FROM (SELECT `a`.`Id`, `b`.`Id` AS `Id_1`, `b`.`id` AS `id_2` FROM `A` AS `a` CROSS JOIN `B` AS `b`) AS `d`",
            MySqlSqlDialect.Instance.Generate(outer).Sql
        );
    }

    // MySQL puts comparison, IS, LIKE and IN on one non-associative level (spec §3.4).
    [Fact]
    public void Precedence_pairs()
    {
        MySqlSqlDialect dialect = MySqlSqlDialect.Instance;
        SqlColumnRef flag = Column("t", "Flag", ScalarKind.Boolean, "tinyint(1)");
        SqlColumnRef name = Column("t", "Name");
        var pattern = new SqlParameter(new ParameterKey(0, 0), ScalarKind.String, "longtext", false);
        var like = new SqlLike(name, pattern);
        var isNull = new SqlUnary(SqlUnaryOperator.IsNull, name, ScalarKind.Boolean, "tinyint(1)", false);
        var equal = new SqlBinary(SqlOperator.Equal, flag, flag, ScalarKind.Boolean, "tinyint(1)", false);

        Assert.Equal("`t`.`Flag` = (`t`.`Name` LIKE ?" + Escape + ")", Where(dialect, Compare(flag, like)));
        Assert.Equal("`t`.`Flag` = (`t`.`Name` IS NULL)", Where(dialect, Compare(flag, isNull)));
        Assert.Equal("(`t`.`Flag` = `t`.`Flag`) = `t`.`Flag`", Where(dialect, Compare(equal, flag)));
        Assert.Equal(
            "(`t`.`Flag` = `t`.`Flag`) IS NULL",
            Where(dialect, new SqlUnary(SqlUnaryOperator.IsNull, equal, ScalarKind.Boolean, "tinyint(1)", false))
        );
        Assert.Equal(
            "(`t`.`Name` LIKE ?" + Escape + ") IS NULL",
            Where(dialect, new SqlUnary(SqlUnaryOperator.IsNull, like, ScalarKind.Boolean, "tinyint(1)", false))
        );
        Assert.Equal("(`t`.`Name` IS NULL) LIKE ?" + Escape, Where(dialect, new SqlLike(isNull, pattern)));

        SqlOperatorKind[] level = [SqlOperatorKind.Comparison, SqlOperatorKind.Is, SqlOperatorKind.Like, SqlOperatorKind.In];
        foreach (SqlOperatorKind kind in level)
        {
            Assert.True(dialect.NonAssociative(kind), kind.ToString());
            Assert.Equal(dialect.Precedence(SqlOperatorKind.Comparison), dialect.Precedence(kind));
        }
        Assert.True(dialect.Precedence(SqlOperatorKind.Not) < dialect.Precedence(SqlOperatorKind.In));
        Assert.True(dialect.Precedence(SqlOperatorKind.Additive) > dialect.Precedence(SqlOperatorKind.In));
    }

    [Fact]
    public void Json_column_refused()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());
        string doc = "{}";
        NotSupportedException equality = Assert.Throws<NotSupportedException>(() =>
            Sql(context, context.Rows.Where(r => r.Doc == doc))
        );
        NotSupportedException grouping = Assert.Throws<NotSupportedException>(() =>
            Sql(context, context.Rows.GroupBy(r => r.Doc).Select(g => g.Key))
        );
        NotSupportedException distinct = Assert.Throws<NotSupportedException>(() =>
            Sql(context, context.Rows.Select(r => r.Doc).Distinct())
        );
        foreach (NotSupportedException e in new[] { equality, grouping, distinct })
        {
            Assert.Contains("the column Doc", e.Message, StringComparison.Ordinal);
            Assert.Contains("longtext", e.Message, StringComparison.Ordinal);
        }
    }

    private static string Where(SqlDialect dialect, SqlExpression predicate)
    {
        var select = new SelectExpression(
            new SqlTableSource(new SqlTable(null, "T"), "t"),
            predicate,
            [],
            null,
            null,
            false,
            [new(Column("t", "Name"), null)]
        );
        string sql = dialect.Generate(select).Sql;
        const string prefix = "SELECT `t`.`Name` FROM `T` AS `t` WHERE ";
        Assert.StartsWith(prefix, sql, StringComparison.Ordinal);
        return sql[prefix.Length..];
    }

    private static SqlBinary Compare(SqlExpression left, SqlExpression right) =>
        new(SqlOperator.Equal, left, right, ScalarKind.Boolean, "tinyint(1)", false);

    private static SqlColumnRef Column(
        string table,
        string name,
        ScalarKind kind = ScalarKind.String,
        string storeType = "longtext"
    ) => new(table, name, kind, storeType, false);

    [Fact]
    public void String_tests_bind_each_occurrence_in_text_order()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());
        IQueryable<MySqlExpressionRow> rows = context.Rows;
        string s = "x";
        string t = "y";

        (string starts, IReadOnlyList<object?> startsValues) = Statement(context, rows.Where(r => r.Name.StartsWith(r.Name + s)));
        Assert.EndsWith(
            "WHERE LEFT(`t0`.`Name`, CHAR_LENGTH(CONCAT(`t0`.`Name`, ?))) = CONCAT(`t0`.`Name`, ?)",
            starts,
            StringComparison.Ordinal
        );
        Assert.Equal(["x", "x"], startsValues);

        (string ends, IReadOnlyList<object?> endsValues) = Statement(context, rows.Where(r => (r.Name + t).EndsWith(r.Name + s)));
        Assert.EndsWith(
            "WHERE RIGHT(CONCAT(`t0`.`Name`, ?), CHAR_LENGTH(CONCAT(`t0`.`Name`, ?))) = CONCAT(`t0`.`Name`, ?)",
            ends,
            StringComparison.Ordinal
        );
        Assert.Equal(["y", "x", "x"], endsValues);

        (string contains, IReadOnlyList<object?> containsValues) = Statement(context, rows.Where(r => (r.Name + t).Contains(s)));
        Assert.EndsWith("WHERE LOCATE(?, CONCAT(`t0`.`Name`, ?)) > 0", contains, StringComparison.Ordinal);
        Assert.Equal(["x", "y"], containsValues);
    }

    private static string Sql(DbContext context, IQueryable query, TerminalOperator terminal = TerminalOperator.ToList) =>
        Statement(context, query, terminal).Sql;

    private static (string Sql, IReadOnlyList<object?> Values) Statement(
        DbContext context,
        IQueryable query,
        TerminalOperator terminal = TerminalOperator.ToList
    ) => Assert.Single(context.QueryProvider.StatementsForTest(query.Expression, terminal));
}

public sealed class MySqlExpressionRow
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Nick { get; set; }

    public string? Alias { get; set; }

    public int Age { get; set; }

    public decimal Balance { get; set; }

    public DateTime At { get; set; }

    public string Doc { get; set; } = "{}";
}

public sealed class MySqlExpressionContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<MySqlExpressionRow> Rows => Set<MySqlExpressionRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<MySqlExpressionRow>(row => row.Property(r => r.Doc).HasColumnType("json"));
    }
}
