using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Sql;

public sealed class PostgresCastTests
{
    [Theory]
    [InlineData("int4", "integer")]
    [InlineData("INT4", "integer")]
    [InlineData("varchar(50)", "character varying")]
    [InlineData("numeric(10,2)", "numeric")]
    [InlineData("timestamptz", "timestamp with time zone")]
    [InlineData("timestamp(3)", "timestamp without time zone")]
    [InlineData("float8", "double precision")]
    [InlineData("bpchar", "character")]
    [InlineData("decimal(5)", "numeric")]
    [InlineData("jsonb", "jsonb")]
    public void Normalize_maps_aliases(string input, string expected)
    {
        Assert.Equal(expected, PostgresTypeNames.Normalize(input));
    }

    [Theory]
    [InlineData("jsonb", ScalarKind.String, "::jsonb")]
    [InlineData("citext", ScalarKind.String, "::citext")]
    [InlineData("numeric(10,2)", ScalarKind.Int32, "::numeric")]
    [InlineData("character varying(50)", ScalarKind.String, "::character varying")]
    [InlineData("char(2)", ScalarKind.String, "::bpchar")]
    [InlineData("character(10)", ScalarKind.String, "::bpchar")]
    [InlineData("integer", ScalarKind.Int32, "")]
    [InlineData("int4", ScalarKind.Int32, "")]
    [InlineData("text", ScalarKind.String, "")]
    [InlineData("date", ScalarKind.DateTime, "")]
    [InlineData("timestamp with time zone", ScalarKind.DateTime, "")]
    [InlineData("my_domain", ScalarKind.String, "::my_domain")]
    public void Parameter_cast(string storeType, ScalarKind kind, string expected)
    {
        Assert.Equal(expected, PostgresSqlDialect.Instance.ParameterCast(new SqlColumn("c", storeType, kind)));
    }

    [Theory]
    [InlineData("numeric", ScalarKind.Int64, "\"c\"::bigint AS \"c\"")]
    [InlineData("numeric(12,4)", ScalarKind.Double, "\"c\"::double precision AS \"c\"")]
    [InlineData("date", ScalarKind.DateTime, "\"c\"::timestamp without time zone AS \"c\"")]
    [InlineData("integer", ScalarKind.Int32, "\"c\"")]
    [InlineData("character varying(20)", ScalarKind.String, "\"c\"")]
    public void Select_column_cast(string storeType, ScalarKind kind, string expected)
    {
        Assert.Equal(expected, PostgresSqlDialect.Instance.SelectColumn(new SqlColumn("c", storeType, kind)));
    }

    [Fact]
    public void Xid_is_reached_through_text()
    {
        SqlColumn xmin = new("xmin", "xid", ScalarKind.Int64);

        Assert.Equal("\"xmin\"::text::bigint", PostgresSqlDialect.Instance.SelectColumn(xmin));
        Assert.Equal("::text::xid", PostgresSqlDialect.Instance.ParameterCast(xmin));
        Assert.Equal("::text::xid", PostgresSqlDialect.Instance.ParameterCast(xmin with { StoreType = "XID" }));
    }

    [Fact]
    public void Quote_doubles_embedded_quotes()
    {
        PostgresSqlDialect dialect = PostgresSqlDialect.Instance;

        Assert.Equal("\"Odd\"\"Name\"", dialect.Quote("Odd\"Name"));
        Assert.Equal("\"app\".\"Notes\"", dialect.Table(new SqlTable("app", "Notes")));
        Assert.Equal("$3", dialect.Placeholder(3));
    }
}
