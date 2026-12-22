using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Sql;

public sealed class SelectCastTests
{
    private const string From = " FROM \"Patrons\" AS \"t0\"";

    private static readonly SqlTableSource Patrons = new(new SqlTable(null, "Patrons"), "t0");
    private static readonly SqlColumnRef Id = Column("Id", ScalarKind.Int32, "integer");
    private static readonly SqlColumnRef Age = Column("Age", ScalarKind.Int32, "integer");
    private static readonly SqlColumnRef Points = Column("Points", ScalarKind.Int64, "bigint");
    private static readonly SqlColumnRef Units = Column("Units", ScalarKind.Int32, "numeric");
    private static readonly SqlColumnRef Stock = Column("Stock", ScalarKind.Int32, "numeric");
    private static readonly SqlColumnRef Tier = Column("Tier", ScalarKind.String, "character varying(20)");
    private static readonly SqlColumnRef Mood = Column("Mood", ScalarKind.String, "mood");
    private static readonly SqlColumnRef Day = Column("Day", ScalarKind.DateTime, "date");
    private static readonly SqlColumnRef Stamp = Column("Stamp", ScalarKind.DateTime, "timestamp without time zone");
    private static readonly SqlColumnRef Email = Column("Email", ScalarKind.String, "citext");
    private static readonly SqlParameter First = Parameter(ScalarKind.Int32, "integer");

    private static readonly Dictionary<string, (SelectExpression Select, string Sql)> SelectLists = new()
    {
        ["numeric int column"] = (Select(Units), "SELECT \"t0\".\"Units\"::integer AS \"Units\"" + From),
        ["varchar text enum"] = (Select(Tier), "SELECT \"t0\".\"Tier\"" + From),
        ["postgres enum"] = (Select(Mood), "SELECT \"t0\".\"Mood\"::text AS \"Mood\"" + From),
        ["date as DateTime"] = (Select(Day), "SELECT \"t0\".\"Day\"::timestamp without time zone AS \"Day\"" + From),
        ["arithmetic over numeric"] = (
            Select(Arithmetic(SqlOperator.Add, Units, First)),
            "SELECT \"t0\".\"Units\"::integer + $1" + From
        ),
        ["coalesce over numeric"] = (
            Select(new SqlCoalesce([Units with { MayBeNull = true }, Stock], ScalarKind.Int32, "numeric", false)),
            "SELECT COALESCE(\"t0\".\"Units\"::integer, \"t0\".\"Stock\"::integer)" + From
        ),
        ["case over numeric"] = (
            Select(
                new SqlCase(
                    [new(Column("IsActive", ScalarKind.Boolean, "boolean"), Units)],
                    Stock,
                    ScalarKind.Int32,
                    "numeric",
                    false
                )
            ),
            "SELECT CASE WHEN \"t0\".\"IsActive\" THEN \"t0\".\"Units\"::integer ELSE \"t0\".\"Stock\"::integer END" + From
        ),
        ["derived table"] = (
            new SelectExpression(
                new SqlDerivedSource(new SelectExpression(Patrons, null, [], null, null, false, [new(Units, "c0")]), "t1"),
                null,
                [],
                null,
                null,
                false,
                [new(Units with { Table = "t1", Name = "c0" }, null)]
            ),
            "SELECT \"t1\".\"c0\"::integer AS \"c0\" FROM (SELECT \"t0\".\"Units\" AS \"c0\"" + From + ") AS \"t1\""
        ),
    };

    private static readonly Dictionary<string, (SelectExpression Select, string Sql)> Aggregates = new()
    {
        ["sum of int"] = (
            Select(new SqlAggregate(SqlAggregateKind.Sum, Age, ScalarKind.Int32, "integer", false)),
            "SELECT COALESCE(SUM(\"t0\".\"Age\"), 0)::integer" + From
        ),
        ["sum of long"] = (
            Select(new SqlAggregate(SqlAggregateKind.Sum, Points, ScalarKind.Int64, "bigint", false)),
            "SELECT COALESCE(SUM(\"t0\".\"Points\"), 0)::bigint" + From
        ),
        ["average of int"] = (
            Select(new SqlAggregate(SqlAggregateKind.Average, Age, ScalarKind.Double, "double precision", false)),
            "SELECT AVG(\"t0\".\"Age\"::double precision)" + From
        ),
        ["max of timestamp"] = (
            Select(new SqlAggregate(SqlAggregateKind.Max, Stamp, ScalarKind.DateTime, "timestamp without time zone", false)),
            "SELECT MAX(\"t0\".\"Stamp\")" + From
        ),
        ["min of numeric int"] = (
            Select(new SqlAggregate(SqlAggregateKind.Min, Units, ScalarKind.Int32, "numeric", false)),
            "SELECT MIN(\"t0\".\"Units\")::integer" + From
        ),
    };

    public static TheoryData<string> SelectListNames => [.. SelectLists.Keys];

    public static TheoryData<string> AggregateNames => [.. Aggregates.Keys];

    [Theory]
    [InlineData(ScalarKind.String, "jsonb", "$1::jsonb")]
    [InlineData(ScalarKind.String, "citext", "$1::citext")]
    [InlineData(ScalarKind.String, "character varying(20)", "$1::character varying")]
    [InlineData(ScalarKind.Int32, "numeric", "$1::numeric")]
    [InlineData(ScalarKind.Int32, "integer", "$1")]
    [InlineData(ScalarKind.DateTime, "timestamp with time zone", "$1")]
    [InlineData(ScalarKind.DateTime, "date", "$1")]
    public void Parameters_cast_against_their_store_type(ScalarKind kind, string storeType, string expected)
    {
        SelectExpression select = Where(Compare(SqlOperator.Equal, Column("X", kind, storeType), Parameter(kind, storeType)));

        Assert.Equal(Ids + " WHERE \"t0\".\"X\" = " + expected, Generate(select));
    }

    [Fact]
    public void Array_parameters_cast_by_their_element_type()
    {
        Assert.Equal(
            Ids + " WHERE \"t0\".\"Email\" = ANY($1::citext[])",
            Generate(Where(new SqlAny(Email, Parameter(ScalarKind.String, "citext"))))
        );
        Assert.Equal(
            Ids + " WHERE \"t0\".\"Id\" = ANY($1)",
            Generate(Where(new SqlAny(Id, Parameter(ScalarKind.Int32, "integer"))))
        );
    }

    [Theory]
    [MemberData(nameof(SelectListNames))]
    public void Select_list_casts(string name)
    {
        (SelectExpression select, string sql) = SelectLists[name];

        Assert.Equal(sql, Generate(select));
    }

    [Fact]
    public void Arithmetic_operand_casts()
    {
        SelectExpression select = Where(
            Compare(SqlOperator.Equal, Arithmetic(SqlOperator.Divide, Units, First), Parameter(ScalarKind.Int32, "integer", 2))
        );

        Assert.Equal(Ids + " WHERE \"t0\".\"Units\"::integer / $1 = $2", Generate(select));
    }

    [Fact]
    public void Translator_casts_are_written()
    {
        SelectExpression select = Select(
            Arithmetic(
                SqlOperator.Add,
                new SqlCast(Age, "double precision", ScalarKind.Double),
                Parameter(ScalarKind.Double, "double precision")
            ) with
            {
                Kind = ScalarKind.Double,
                StoreType = "double precision",
            }
        );

        Assert.Equal("SELECT \"t0\".\"Age\"::double precision + $1" + From, Generate(select));
    }

    [Theory]
    [MemberData(nameof(AggregateNames))]
    public void Aggregate_casts(string name)
    {
        (SelectExpression select, string sql) = Aggregates[name];

        Assert.Equal(sql, Generate(select));
    }

    [Fact]
    public void Xid_in_a_select()
    {
        const string Documents = " FROM \"Documents\" AS \"d\"";
        SqlTableSource source = new(new SqlTable(null, "Documents"), "d");
        SqlColumnRef xmin = new("d", "xmin", ScalarKind.Int64, "xid", false);
        SqlColumnRef id = new("d", "Id", ScalarKind.Int32, "integer", false);
        SelectExpression Over(SqlExpression? predicate, SqlExpression projected) =>
            new(source, predicate, [], null, null, false, [new SqlProjection(projected, null)]);

        Assert.Equal("SELECT \"d\".\"xmin\"::text::bigint AS \"xmin\"" + Documents, Generate(Over(null, xmin)));
        Assert.Equal(
            "SELECT \"d\".\"Id\"" + Documents + " WHERE \"d\".\"xmin\" = $1::text::xid",
            Generate(Over(Compare(SqlOperator.Equal, xmin, Parameter(ScalarKind.Int64, "xid")), id))
        );
        Assert.Equal(
            "SELECT \"d\".\"xmin\"::text::bigint + $1" + Documents,
            Generate(
                Over(
                    null,
                    new SqlBinary(SqlOperator.Add, xmin, Parameter(ScalarKind.Int64, "bigint"), ScalarKind.Int64, "bigint", false)
                )
            )
        );
        Assert.Equal(
            "SELECT \"d\".\"Id\"" + Documents + " WHERE \"d\".\"xmin\" = ANY($1::text[]::xid[])",
            Generate(Over(new SqlAny(xmin, Parameter(ScalarKind.Int64, "xid")), id))
        );
    }

    private static string Ids => "SELECT \"t0\".\"Id\"" + From;

    private static string Generate(SelectExpression select) => PostgresSqlDialect.Instance.Generate(select).Sql;

    private static SqlColumnRef Column(string name, ScalarKind kind, string storeType) => new("t0", name, kind, storeType, false);

    private static SqlParameter Parameter(ScalarKind kind, string storeType, int slot = 1) =>
        new(new ParameterKey(slot, 0), kind, storeType, false);

    private static SelectExpression Select(SqlExpression expression) =>
        new(Patrons, null, [], null, null, false, [new SqlProjection(expression, null)]);

    private static SelectExpression Where(SqlExpression predicate) =>
        new(Patrons, predicate, [], null, null, false, [new SqlProjection(Id, null)]);

    private static SqlBinary Compare(SqlOperator op, SqlExpression left, SqlExpression right) =>
        new(op, left, right, ScalarKind.Boolean, "boolean", false);

    private static SqlBinary Arithmetic(SqlOperator op, SqlExpression left, SqlExpression right) =>
        new(op, left, right, ScalarKind.Int32, "integer", false);
}
