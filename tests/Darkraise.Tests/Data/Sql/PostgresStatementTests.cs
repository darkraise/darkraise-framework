using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Sql;

public sealed class PostgresStatementTests
{
    private static readonly SqlTable Notes = new(null, "Notes");
    private static readonly SqlColumn Id = new("Id", "integer", ScalarKind.Int32);
    private static readonly SqlColumn Body = new("Body", "text", ScalarKind.String);
    private static readonly SqlColumn Created = new("Created", "timestamp with time zone", ScalarKind.DateTime);
    private static readonly SqlColumn A = new("A", "integer", ScalarKind.Int32);
    private static readonly SqlColumn B = new("B", "integer", ScalarKind.Int32);
    private static readonly SqlColumn Stamp = new("Stamp", "bigint", ScalarKind.Int64);
    private static readonly SqlColumn Amount = new("Amount", "numeric", ScalarKind.Int64);
    private static readonly SqlColumn Data = new("Data", "jsonb", ScalarKind.String);

    private static readonly Dictionary<string, (Func<string> Generate, string Expected)> Cases = new()
    {
        ["insert returning"] = (
            () => Text(new InsertStatement(Notes, [Body], [Id])),
            "INSERT INTO \"Notes\" (\"Body\") VALUES ($1) RETURNING \"Id\""
        ),
        ["insert"] = (
            () => Text(new InsertStatement(Notes, [Id, Body], [])),
            "INSERT INTO \"Notes\" (\"Id\", \"Body\") VALUES ($1, $2)"
        ),
        ["insert default values"] = (
            () => Text(new InsertStatement(new SqlTable("app", "Notes"), [], [Id, Created])),
            "INSERT INTO \"app\".\"Notes\" DEFAULT VALUES RETURNING \"Id\", \"Created\""
        ),
        ["update"] = (
            () => Text(new UpdateStatement(Notes, [Body], [Id], [])),
            "UPDATE \"Notes\" SET \"Body\" = $1 WHERE \"Id\" = $2"
        ),
        ["update composite returning"] = (
            () => Text(new UpdateStatement(Notes, [Body], [A, B], [Stamp])),
            "UPDATE \"Notes\" SET \"Body\" = $1 WHERE \"A\" = $2 AND \"B\" = $3 RETURNING \"Stamp\""
        ),
        ["delete"] = (() => Text(new DeleteStatement(Notes, [Id])), "DELETE FROM \"Notes\" WHERE \"Id\" = $1"),
        ["delete composite"] = (
            () => Text(new DeleteStatement(Notes, [A, B])),
            "DELETE FROM \"Notes\" WHERE \"A\" = $1 AND \"B\" = $2"
        ),
        ["select"] = (
            () => Text(new SelectByKeyStatement(Notes, [Id, Body], [Id])),
            "SELECT \"Id\", \"Body\" FROM \"Notes\" WHERE \"Id\" = $1"
        ),
        ["select composite"] = (
            () => Text(new SelectByKeyStatement(Notes, [A, B, Body], [A, B])),
            "SELECT \"A\", \"B\", \"Body\" FROM \"Notes\" WHERE \"A\" = $1 AND \"B\" = $2"
        ),
        ["quoted identifier"] = (
            () => Text(new DeleteStatement(new SqlTable("s", "Odd\"Name"), [Id])),
            "DELETE FROM \"s\".\"Odd\"\"Name\" WHERE \"Id\" = $1"
        ),
        ["jsonb parameter"] = (
            () => Text(new InsertStatement(Notes, [Body, Data], [Id])),
            "INSERT INTO \"Notes\" (\"Body\", \"Data\") VALUES ($1, $2::jsonb) RETURNING \"Id\""
        ),
        ["numeric returning"] = (
            () => Text(new InsertStatement(Notes, [Body], [Id, Amount])),
            "INSERT INTO \"Notes\" (\"Body\") VALUES ($1) RETURNING \"Id\", \"Amount\"::bigint AS \"Amount\""
        ),
        ["numeric select"] = (
            () => Text(new SelectByKeyStatement(Notes, [Id, Amount], [Id])),
            "SELECT \"Id\", \"Amount\"::bigint AS \"Amount\" FROM \"Notes\" WHERE \"Id\" = $1"
        ),
    };

    public static TheoryData<string> Forms => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(Forms))]
    public void Generates_golden_text(string form)
    {
        (Func<string> generate, string expected) = Cases[form];

        Assert.Equal(expected, generate());
    }

    [Fact]
    public void Chain()
    {
        GeneratedQuery chain = PostgresSqlDialect.Instance.GenerateChain([
            new ChainMember(
                "INSERT INTO \"Customer\" (\"Name\") VALUES ($1) RETURNING \"Id\"",
                [Parameter(0, ScalarKind.String, "text")],
                [],
                ["Id"],
                IsInsert: true
            ),
            new ChainMember(
                "INSERT INTO \"Order\" (\"Id\", \"CustomerId\") VALUES ($1, $2) RETURNING \"PlacedOn\"",
                [Parameter(0, ScalarKind.Int32, "integer"), Parameter(1, ScalarKind.Int32, "integer")],
                [(1, 0, 0)],
                ["PlacedOn"],
                IsInsert: true
            ),
            new ChainMember(
                "UPDATE \"Order\" SET \"CustomerId\" = $1 WHERE \"Id\" = $2",
                [Parameter(0, ScalarKind.Int32, "integer"), Parameter(1, ScalarKind.Int32, "integer")],
                [(0, 0, 0)],
                [],
                IsInsert: false
            ),
        ]);

        Assert.Equal(
            """
            WITH "c0" AS (INSERT INTO "Customer" ("Name") VALUES ($1) RETURNING "Id"),
                 "c1" AS (INSERT INTO "Order" ("Id", "CustomerId") SELECT $2, "Id" FROM "c0" RETURNING "PlacedOn"),
                 "c2" AS (UPDATE "Order" SET "CustomerId" = (SELECT "Id" FROM "c0") WHERE "Id" = $3 RETURNING 1)
            SELECT (SELECT count(*) FROM "c0"), (SELECT "Id" FROM "c0"),
                   (SELECT count(*) FROM "c1"), (SELECT "PlacedOn" FROM "c1"),
                   (SELECT count(*) FROM "c2")
            """,
            chain.Sql
        );
        Assert.Equal([ScalarKind.String, ScalarKind.Int32, ScalarKind.Int32], chain.Placeholders.Select(p => p.Kind));
    }

    [Fact]
    public void Chain_member_reading_two_members()
    {
        GeneratedQuery chain = PostgresSqlDialect.Instance.GenerateChain([
            new ChainMember("INSERT INTO \"Post\" (\"Title\") VALUES ($1) RETURNING \"Id\"", [Parameter(0)], [], ["Id"], true),
            new ChainMember("INSERT INTO \"Tag\" (\"Label\") VALUES ($1) RETURNING \"Id\"", [Parameter(0)], [], ["Id"], true),
            new ChainMember(
                "INSERT INTO \"Odd$1\" (\"PostsId\", \"TagsId\", \"Note\") VALUES ($1, $2, $3::jsonb)",
                [Parameter(0, ScalarKind.Int32), Parameter(1, ScalarKind.Int32), Parameter(2)],
                [(0, 0, 0), (1, 1, 0)],
                [],
                true
            ),
        ]);

        Assert.Equal(
            """
            WITH "c0" AS (INSERT INTO "Post" ("Title") VALUES ($1) RETURNING "Id"),
                 "c1" AS (INSERT INTO "Tag" ("Label") VALUES ($2) RETURNING "Id"),
                 "c2" AS (INSERT INTO "Odd$1" ("PostsId", "TagsId", "Note") SELECT "c0"."Id", "c1"."Id", $3::jsonb FROM "c0", "c1" RETURNING 1)
            SELECT (SELECT count(*) FROM "c0"), (SELECT "Id" FROM "c0"),
                   (SELECT count(*) FROM "c1"), (SELECT "Id" FROM "c1"),
                   (SELECT count(*) FROM "c2")
            """,
            chain.Sql
        );
        Assert.Equal(3, chain.Placeholders.Count);
    }

    [Fact]
    public void Update_checks_its_tokens()
    {
        SqlColumn balance = new("Balance", "numeric", ScalarKind.Decimal);
        SqlColumn version = new("Version", "integer", ScalarKind.Int32);
        SqlColumn title = new("Title", "text", ScalarKind.String);

        string account = Text(
            new UpdateStatement(new SqlTable(null, "Accounts"), [balance, version], [Id], []) { Tokens = [new(version, false)] }
        );
        string document = Text(
            new UpdateStatement(new SqlTable(null, "Documents"), [title], [Id], [Xmin]) { Tokens = DocumentTokens }
        );

        Assert.Equal(
            "UPDATE \"Accounts\" SET \"Balance\" = $1, \"Version\" = $2 WHERE \"Id\" = $3 AND \"Version\" = $4",
            account
        );
        Assert.Equal(
            "UPDATE \"Documents\" SET \"Title\" = $1 WHERE \"Id\" = $2 AND \"xmin\" = $3::text::xid "
                + "AND \"Tag\" IS NOT DISTINCT FROM $4 RETURNING \"xmin\"::text::bigint",
            document
        );
    }

    [Fact]
    public void Delete_checks_its_tokens()
    {
        string document = Text(new DeleteStatement(new SqlTable(null, "Documents"), [Id]) { Tokens = DocumentTokens });

        Assert.Equal(
            "DELETE FROM \"Documents\" WHERE \"Id\" = $1 AND \"xmin\" = $2::text::xid AND \"Tag\" IS NOT DISTINCT FROM $3",
            document
        );
    }

    [Fact]
    public void Savepoint_texts()
    {
        PostgresSqlDialect dialect = PostgresSqlDialect.Instance;
        Assert.True(dialect.SupportsSavepoints);
        Assert.Equal("SAVEPOINT darkraise_save_1", dialect.CreateSavepoint("darkraise_save_1"));
        Assert.Equal("ROLLBACK TO SAVEPOINT darkraise_save_1", dialect.RollbackToSavepoint("darkraise_save_1"));
        Assert.Equal("RELEASE SAVEPOINT darkraise_save_1", dialect.ReleaseSavepoint("darkraise_save_1"));

        string quoted = dialect.Quote("a");
        Assert.Equal("SAVEPOINT \"a\"", dialect.CreateSavepoint(quoted));
        Assert.Equal("ROLLBACK TO SAVEPOINT \"a\"", dialect.RollbackToSavepoint(quoted));
        Assert.Equal("RELEASE SAVEPOINT \"a\"", dialect.ReleaseSavepoint(quoted));
        Assert.Equal("SAVEPOINT \"a b\"\"c\"", dialect.CreateSavepoint(dialect.Quote("a b\"c")));
    }

    private static readonly SqlColumn Xmin = new("xmin", "xid", ScalarKind.Int64);

    private static readonly SqlTokenColumn[] DocumentTokens =
    [
        new(Xmin, false),
        new(new SqlColumn("Tag", "text", ScalarKind.String), true),
    ];

    private static SqlParameter Parameter(int index, ScalarKind kind = ScalarKind.String, string storeType = "text") =>
        new(new ParameterKey(ParameterKey.ModuleSlot, index), kind, storeType, false);

    private static string Text(InsertStatement statement) => PostgresSqlDialect.Instance.Generate(statement);

    private static string Text(UpdateStatement statement) => PostgresSqlDialect.Instance.Generate(statement);

    private static string Text(DeleteStatement statement) => PostgresSqlDialect.Instance.Generate(statement);

    private static string Text(SelectByKeyStatement statement) => PostgresSqlDialect.Instance.Generate(statement);
}
