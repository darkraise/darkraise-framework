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

    private static string Text(InsertStatement statement) => PostgresSqlDialect.Instance.Generate(statement);

    private static string Text(UpdateStatement statement) => PostgresSqlDialect.Instance.Generate(statement);

    private static string Text(DeleteStatement statement) => PostgresSqlDialect.Instance.Generate(statement);

    private static string Text(SelectByKeyStatement statement) => PostgresSqlDialect.Instance.Generate(statement);
}
