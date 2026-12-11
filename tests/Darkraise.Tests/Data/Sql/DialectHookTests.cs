using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Sql;

public sealed class DialectHookTests
{
    [Fact]
    public void Postgres_hooks_return_todays_forms()
    {
        PostgresSqlDialect dialect = PostgresSqlDialect.Instance;
        SqlColumn[] columns =
        [
            new("Balance", "numeric", ScalarKind.Decimal),
            new("Note", "text", ScalarKind.String),
            new("Status", "integer", ScalarKind.Int32),
        ];
        SqlSetter[] setters =
        [
            new(columns[0], new SqlParameter(new ParameterKey(0, 0), ScalarKind.Decimal, "numeric", false), "Account.Balance"),
            new(columns[1], new SqlColumnRef("a", columns[2].Name, ScalarKind.Int32, "integer", false), "Account.Note"),
            new(columns[2], new SqlParameter(new ParameterKey(1, 0), ScalarKind.Int32, "integer", false), "Account.Status"),
        ];
        var update = new UpdateExpression(new SqlTable(null, "Accounts"), "a", setters);

        Assert.Equal(setters, dialect.OrderSetters(update, keyed: false));
        Assert.Equal(setters, dialect.OrderSetters(update, keyed: true));
        Assert.Equal("COLLATE \"c\"", dialect.Collate("c"));
        Assert.Equal("COLLATE \"a\"\"b\"", dialect.Collate("a\"b"));
        Assert.All(Enum.GetValues<SqlOperatorKind>(), kind => Assert.False(dialect.NonAssociative(kind)));
        Assert.Equal(SqlPlaceholderMode.Numbered, dialect.PlaceholderMode);
    }
}
