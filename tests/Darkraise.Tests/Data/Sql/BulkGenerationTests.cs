using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Sql;

public sealed class BulkGenerationTests
{
    private static readonly SqlTable Accounts = new(null, "Accounts");
    private static readonly SqlTable Branches = new(null, "Branches");
    private static readonly SqlTable Entries = new(null, "Entries");
    private static readonly SqlTable Pairs = new(null, "Pairs");

    private static readonly SqlColumn Balance = new("Balance", "numeric", ScalarKind.Decimal);
    private static readonly SqlColumn Note = new("Note", "text", ScalarKind.String);
    private static readonly SqlColumn Id = new("Id", "integer", ScalarKind.Int32);

    private static readonly SqlParameter Rate = Parameter(0, ScalarKind.Decimal, "numeric");
    private static readonly SqlParameter Text = Parameter(1, ScalarKind.String, "text");
    private static readonly SqlParameter Status = Parameter(2, ScalarKind.Int32, "integer");
    private static readonly SqlParameter Count = Parameter(3, ScalarKind.Int32, "integer");

    [Fact]
    public void Direct_forms()
    {
        var update = new UpdateExpression(
            Accounts,
            "a",
            [new(Balance, Multiply(Ref("a", Balance), Rate), "Account.Balance"), new(Note, Text, "Account.Note")]
        )
        {
            Predicate = Equal(Ref("a", new SqlColumn("Status", "integer", ScalarKind.Int32)), Status),
        };

        GeneratedQuery filtered = PostgresSqlDialect.Instance.Generate(update);
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"a\" SET \"Balance\" = \"a\".\"Balance\" * $1, \"Note\" = $2 WHERE \"a\".\"Status\" = $3",
            filtered.Sql
        );
        Assert.Equal([Rate, Text, Status], filtered.Placeholders);

        GeneratedQuery everyRow = PostgresSqlDialect.Instance.Generate(update with { Predicate = null });
        Assert.Equal("UPDATE \"Accounts\" AS \"a\" SET \"Balance\" = \"a\".\"Balance\" * $1, \"Note\" = $2", everyRow.Sql);
        Assert.Equal([Rate, Text], everyRow.Placeholders);

        SqlParameter json = Parameter(0, ScalarKind.String, "jsonb");
        SqlParameter code = Parameter(1, ScalarKind.Int32, "smallint");
        var cast = new UpdateExpression(
            new SqlTable("app", "Accounts"),
            "a",
            [new(new SqlColumn("Payload", "jsonb", ScalarKind.String), json, "Account.Payload")]
        )
        {
            Predicate = Equal(Ref("a", new SqlColumn("Code", "smallint", ScalarKind.Int32)), code),
        };
        Assert.Equal(
            "UPDATE \"app\".\"Accounts\" AS \"a\" SET \"Payload\" = $1::jsonb WHERE \"a\".\"Code\" = $2::smallint",
            PostgresSqlDialect.Instance.Generate(cast).Sql
        );

        SqlParameter cutOff = Parameter(0, ScalarKind.DateTime, "timestamp with time zone");
        var at = new SqlColumnRef("e", "At", ScalarKind.DateTime, "timestamp with time zone", false);
        var delete = new DeleteExpression(Entries, "e")
        {
            Predicate = new SqlBinary(SqlOperator.Less, at, cutOff, ScalarKind.Boolean, "boolean", false),
        };

        GeneratedQuery before = PostgresSqlDialect.Instance.Generate(delete);
        Assert.Equal("DELETE FROM \"Entries\" AS \"e\" WHERE \"e\".\"At\" < $1", before.Sql);
        Assert.Equal([cutOff], before.Placeholders);

        GeneratedQuery all = PostgresSqlDialect.Instance.Generate(delete with { Predicate = null });
        Assert.Equal("DELETE FROM \"Entries\" AS \"e\"", all.Sql);
        Assert.Empty(all.Placeholders);
    }

    [Fact]
    public void Keyed_forms()
    {
        var branchId = new SqlColumn("BranchId", "integer", ScalarKind.Int32);
        var rate = new SqlColumn("Rate", "numeric", ScalarKind.Decimal);
        var joined = new SqlJoinSource(
            new SqlTableSource(Accounts, "a"),
            new SqlTableSource(Branches, "b"),
            SqlJoinKind.Left,
            Equal(Ref("a", branchId, nullable: true), Ref("b", Id))
        );
        var rates = new SelectExpression(
            joined,
            null,
            [],
            null,
            null,
            false,
            [new(Ref("a", Id), "k0"), new(Ref("b", rate, nullable: true), "v0")]
        );
        var update = new UpdateExpression(
            Accounts,
            "u",
            [
                new(
                    Balance,
                    Multiply(Ref("u", Balance), new SqlColumnRef("s", "v0", ScalarKind.Decimal, "numeric", true)),
                    "Account.Balance"
                ),
            ]
        )
        {
            Source = rates,
            SourceAlias = "s",
            Keys = [new(Id, "k0")],
        };

        GeneratedQuery joinedUpdate = PostgresSqlDialect.Instance.Generate(update);
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"u\".\"Balance\" * \"s\".\"v0\""
                + " FROM (SELECT \"a\".\"Id\" AS \"k0\", \"b\".\"Rate\" AS \"v0\" FROM \"Accounts\" AS \"a\""
                + " LEFT JOIN \"Branches\" AS \"b\" ON \"a\".\"BranchId\" = \"b\".\"Id\") AS \"s\""
                + " WHERE \"u\".\"Id\" = \"s\".\"k0\"",
            joinedUpdate.Sql
        );
        Assert.Empty(joinedUpdate.Placeholders);

        var paged = new SelectExpression(
            new SqlTableSource(Accounts, "a"),
            null,
            [new(Ref("a", Id), false)],
            Count,
            null,
            false,
            [new(Ref("a", Id), "k0")]
        );
        GeneratedQuery numbered = PostgresSqlDialect.Instance.Generate(
            new UpdateExpression(Accounts, "u", [new(Balance, Multiply(Ref("u", Balance), Rate), "Account.Balance")])
            {
                Source = paged,
                SourceAlias = "s",
                Keys = [new(Id, "k0")],
            }
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"u\".\"Balance\" * $1"
                + " FROM (SELECT \"a\".\"Id\" AS \"k0\" FROM \"Accounts\" AS \"a\" ORDER BY \"a\".\"Id\" LIMIT $2) AS \"s\""
                + " WHERE \"u\".\"Id\" = \"s\".\"k0\"",
            numbered.Sql
        );
        Assert.Equal([Rate, Count], numbered.Placeholders);

        var at = new SqlColumnRef("e", "At", ScalarKind.DateTime, "timestamp with time zone", false);
        var oldest = new SelectExpression(
            new SqlTableSource(Entries, "e"),
            null,
            [new(at, false)],
            Count,
            null,
            false,
            [new(Ref("e", Id), "k0")]
        );
        GeneratedQuery delete = PostgresSqlDialect.Instance.Generate(
            new DeleteExpression(Entries, "u")
            {
                Source = oldest,
                SourceAlias = "s",
                Keys = [new(Id, "k0")],
            }
        );
        Assert.Equal(
            "DELETE FROM \"Entries\" AS \"u\""
                + " USING (SELECT \"e\".\"Id\" AS \"k0\" FROM \"Entries\" AS \"e\" ORDER BY \"e\".\"At\" LIMIT $1) AS \"s\""
                + " WHERE \"u\".\"Id\" = \"s\".\"k0\"",
            delete.Sql
        );
        Assert.Equal([Count], delete.Placeholders);

        var left = new SqlColumn("Left", "integer", ScalarKind.Int32);
        var right = new SqlColumn("Right", "integer", ScalarKind.Int32);
        var pairs = new SelectExpression(
            new SqlTableSource(Pairs, "p"),
            null,
            [],
            null,
            null,
            false,
            [new(Ref("p", left), "k0"), new(Ref("p", right), "k1")]
        );
        Assert.Equal(
            "DELETE FROM \"Pairs\" AS \"u\""
                + " USING (SELECT \"p\".\"Left\" AS \"k0\", \"p\".\"Right\" AS \"k1\" FROM \"Pairs\" AS \"p\") AS \"s\""
                + " WHERE \"u\".\"Left\" = \"s\".\"k0\" AND \"u\".\"Right\" = \"s\".\"k1\"",
            PostgresSqlDialect
                .Instance.Generate(
                    new DeleteExpression(Pairs, "u")
                    {
                        Source = pairs,
                        SourceAlias = "s",
                        Keys = [new(left, "k0"), new(right, "k1")],
                    }
                )
                .Sql
        );
    }

    [Fact]
    public void Source_columns_take_no_read_cast()
    {
        var version = new SqlColumn("xmin", "xid", ScalarKind.Int64);
        var versions = new SelectExpression(
            new SqlTableSource(Accounts, "a"),
            null,
            [],
            null,
            null,
            false,
            [new(Ref("a", Id), "k0"), new(Ref("a", version), "v0")]
        );
        Assert.Contains(
            "\"a\".\"xmin\"::text::bigint",
            PostgresSqlDialect.Instance.Generate(versions).Sql,
            StringComparison.Ordinal
        );

        var update = new UpdateExpression(
            Accounts,
            "u",
            [new(Note, new SqlColumnRef("s", "v0", ScalarKind.String, "text", false), "Account.Note")]
        )
        {
            Source = versions,
            SourceAlias = "s",
            Keys = [new(Id, "k0")],
        };
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Note\" = \"s\".\"v0\""
                + " FROM (SELECT \"a\".\"Id\" AS \"k0\", \"a\".\"xmin\" AS \"v0\" FROM \"Accounts\" AS \"a\") AS \"s\""
                + " WHERE \"u\".\"Id\" = \"s\".\"k0\"",
            PostgresSqlDialect.Instance.Generate(update).Sql
        );
    }

    [Fact]
    public void A_node_is_direct_or_keyed()
    {
        var source = new SelectExpression(
            new SqlTableSource(Entries, "e"),
            null,
            [],
            null,
            null,
            false,
            [new(Ref("e", Id), "k0")]
        );
        SqlBinary predicate = Equal(Ref("u", Id), Count);
        DeleteExpression[] malformed =
        [
            new(Entries, "u") { Keys = [new(Id, "k0")] },
            new(Entries, "u") { SourceAlias = "s" },
            new(Entries, "u") { Source = source, SourceAlias = "s" },
            new(Entries, "u") { Source = source, Keys = [new(Id, "k0")] },
            new(Entries, "u")
            {
                Source = source,
                SourceAlias = "s",
                Keys = [new(Id, "k0")],
                Predicate = predicate,
            },
        ];

        foreach (DeleteExpression delete in malformed)
        {
            Assert.Throws<InvalidOperationException>(() => PostgresSqlDialect.Instance.Generate(delete));
            var update = new UpdateExpression(delete.Table, delete.Alias, [new(Note, Text, "Account.Note")])
            {
                Predicate = delete.Predicate,
                Source = delete.Source,
                SourceAlias = delete.SourceAlias,
                Keys = delete.Keys,
            };
            Assert.Throws<InvalidOperationException>(() => PostgresSqlDialect.Instance.Generate(update));
        }

        Assert.Throws<InvalidOperationException>(() =>
            PostgresSqlDialect.Instance.Generate(new UpdateExpression(Entries, "u", []))
        );
    }

    private static SqlColumnRef Ref(string alias, SqlColumn column, bool nullable = false) =>
        new(alias, column.Name, column.Kind, column.StoreType, nullable);

    private static SqlParameter Parameter(int slot, ScalarKind kind, string storeType) =>
        new(new ParameterKey(slot, 0), kind, storeType, false);

    private static SqlBinary Equal(SqlExpression left, SqlExpression right) =>
        new(SqlOperator.Equal, left, right, ScalarKind.Boolean, "boolean", false);

    private static SqlBinary Multiply(SqlExpression left, SqlExpression right) =>
        new(SqlOperator.Multiply, left, right, ScalarKind.Decimal, "numeric", left.MayBeNull || right.MayBeNull);
}
