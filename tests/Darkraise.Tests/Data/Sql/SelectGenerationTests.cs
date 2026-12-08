using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Sql;

public sealed class SelectGenerationTests
{
    private const string From = " FROM \"Patrons\" AS \"t0\"";

    private static readonly SqlTableSource Patrons = new(new SqlTable(null, "Patrons"), "t0");
    private static readonly SqlColumnRef Id = Column("Id", ScalarKind.Int32, "integer", false);
    private static readonly SqlColumnRef Name = Column("Name", ScalarKind.String, "text", false);
    private static readonly SqlColumnRef Nickname = Column("Nickname", ScalarKind.String, "text", true);
    private static readonly SqlColumnRef Age = Column("Age", ScalarKind.Int32, "integer", false);
    private static readonly SqlColumnRef IsActive = Column("IsActive", ScalarKind.Boolean, "boolean", false);
    private static readonly SqlParameter First = Parameter(1, ScalarKind.Int32, "integer");
    private static readonly SqlParameter Second = Parameter(2, ScalarKind.Int32, "integer");
    private static readonly SqlParameter Text = Parameter(1, ScalarKind.String, "text");

    private static readonly SqlTableSource Orders = new(new SqlTable(null, "Order"), "t0");
    private static readonly SqlTableSource Customers = new(new SqlTable(null, "Customer"), "t1");
    private static readonly SqlTableSource Lines = new(new SqlTable(null, "Line"), "t2");
    private static readonly SqlColumnRef OrderId = new("t0", "Id", ScalarKind.Int32, "integer", false);
    private static readonly SqlColumnRef OrderCustomerId = new("t0", "CustomerId", ScalarKind.Int32, "integer", false);
    private static readonly SqlColumnRef OrderPlacedOn = new("t0", "PlacedOn", ScalarKind.DateTimeOffset, "timestamptz", false);
    private static readonly SqlColumnRef CustomerId = new("t1", "Id", ScalarKind.Int32, "integer", false);
    private static readonly SqlColumnRef CustomerNickname = new("t1", "Nickname", ScalarKind.String, "text", true);
    private static readonly SqlColumnRef LineOrderId = new("t2", "OrderId", ScalarKind.Int32, "integer", false);
    private static readonly SqlColumnRef LineNickname = new("t2", "Nickname", ScalarKind.String, "text", true);
    private static readonly SqlBinary OrderToCustomer = Compare(SqlOperator.Equal, OrderCustomerId, CustomerId);
    private static readonly SqlBinary OrderToLine = Compare(SqlOperator.Equal, LineOrderId, OrderId);
    private const string OrderFrom = "SELECT \"t0\".\"Id\" FROM \"Order\" AS \"t0\"";
    private const string JoinCustomer = " \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\"";

    private static readonly SqlAggregate CountAll = new(SqlAggregateKind.Count, null, ScalarKind.Int64, "bigint", false);
    private static readonly SqlParameter Long = Parameter(1, ScalarKind.Int64, "bigint");
    private static readonly SqlScalarSubquery LineCount = new(
        new SelectExpression(Lines, OrderToLine, [], null, null, false, [new(CountAll, null)]),
        ScalarKind.Int64,
        "bigint",
        false
    );

    private static readonly Dictionary<string, (SelectExpression Select, string Sql)> Cases = new()
    {
        ["columns"] = (Select([Id, Name]), "SELECT \"t0\".\"Id\", \"t0\".\"Name\"" + From),
        ["schema and quote"] = (
            Select([Id]) with
            {
                Source = new SqlTableSource(new SqlTable("app", "Odd\"Name"), "t0"),
            },
            "SELECT \"t0\".\"Id\" FROM \"app\".\"Odd\"\"Name\" AS \"t0\""
        ),
        ["where"] = (
            Select([Id]) with
            {
                Predicate = Compare(SqlOperator.Greater, Age, First),
            },
            Ids + " WHERE \"t0\".\"Age\" > $1"
        ),
        ["order"] = (
            Select([Id]) with
            {
                Orderings = [new(Name with { MayBeNull = true }, false), new(Id, true)],
            },
            Ids + " ORDER BY \"t0\".\"Name\" NULLS FIRST, \"t0\".\"Id\" DESC"
        ),
        ["order descending nullable"] = (
            Select([Id]) with
            {
                Orderings = [new(Nickname, true), new(Name, false)],
            },
            Ids + " ORDER BY \"t0\".\"Nickname\" DESC NULLS LAST, \"t0\".\"Name\""
        ),
        ["limit and offset"] = (Select([Id]) with { Limit = First, Offset = Second }, Ids + " LIMIT $1 OFFSET $2"),
        ["offset alone"] = (Select([Id]) with { Offset = First }, Ids + " OFFSET $1"),
        ["limit one"] = (Select([Id]) with { Limit = new SqlLiteral(SqlLiteralKind.One) }, Ids + " LIMIT 1"),
        ["limit two"] = (Select([Id]) with { Limit = new SqlLiteral(SqlLiteralKind.Two) }, Ids + " LIMIT 2"),
        ["distinct"] = (Select([Name]) with { Distinct = true }, "SELECT DISTINCT \"t0\".\"Name\"" + From),
        ["derived"] = (
            new SelectExpression(
                new SqlDerivedSource(
                    new SelectExpression(Patrons, null, [], First, null, false, [new(Id, "c0"), new(Name, "c1")]),
                    "t1"
                ),
                null,
                [],
                null,
                null,
                false,
                [new(Id with { Table = "t1", Name = "c0" }, null), new(Name with { Table = "t1", Name = "c1" }, null)]
            ),
            "SELECT \"t1\".\"c0\", \"t1\".\"c1\" FROM (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\""
                + From
                + " LIMIT $1) AS \"t1\""
        ),
        ["exists"] = (
            Scalar(new SqlExists(Select([new SqlLiteral(SqlLiteralKind.One)]))),
            "SELECT EXISTS (SELECT 1" + From + ")"
        ),
        ["not exists"] = (
            Scalar(Not(new SqlExists(Select([new SqlLiteral(SqlLiteralKind.One)]) with { Predicate = Not(IsActive) }))),
            "SELECT NOT EXISTS (SELECT 1" + From + " WHERE NOT (\"t0\".\"IsActive\"))"
        ),
        ["count"] = (
            Select([new SqlAggregate(SqlAggregateKind.Count, null, ScalarKind.Int64, "bigint", false)]),
            "SELECT COUNT(*)" + From
        ),
        ["case"] = (
            Select([
                new SqlCase([new(IsActive, Name)], new SqlLiteral(SqlLiteralKind.EmptyString), ScalarKind.String, "text", false),
            ]),
            "SELECT CASE WHEN \"t0\".\"IsActive\" THEN \"t0\".\"Name\" ELSE '' END" + From
        ),
        ["coalesce"] = (
            Select([new SqlCoalesce([Nickname, Name], ScalarKind.String, "text", false)]),
            "SELECT COALESCE(\"t0\".\"Nickname\", \"t0\".\"Name\")" + From
        ),
        ["is null"] = (
            Select([Id]) with
            {
                Predicate = Unary(SqlUnaryOperator.IsNull, Nickname),
            },
            Ids + " WHERE \"t0\".\"Nickname\" IS NULL"
        ),
        ["is not null"] = (
            Select([Id]) with
            {
                Predicate = Unary(SqlUnaryOperator.IsNotNull, Nickname),
            },
            Ids + " WHERE \"t0\".\"Nickname\" IS NOT NULL"
        ),
        ["negate"] = (
            Select([new SqlUnary(SqlUnaryOperator.Negate, Age, ScalarKind.Int32, "integer", false)]),
            "SELECT -\"t0\".\"Age\"" + From
        ),
        ["concat"] = (
            Select([new SqlBinary(SqlOperator.Concat, Name, Text, ScalarKind.String, "text", false)]),
            "SELECT \"t0\".\"Name\" || $1" + From
        ),
        ["literals"] = (
            Select([
                new SqlLiteral(SqlLiteralKind.True),
                new SqlLiteral(SqlLiteralKind.False),
                new SqlLiteral(SqlLiteralKind.EmptyString),
                new SqlLiteral(SqlLiteralKind.Zero),
            ]),
            "SELECT TRUE, FALSE, '', 0" + From
        ),
        ["contains"] = (Where(Function(SqlStringOperation.Contains, Name, Text)), Ids + " WHERE strpos(\"t0\".\"Name\", $1) > 0"),
        ["starts with"] = (
            Where(Function(SqlStringOperation.StartsWith, Name, Text)),
            Ids + " WHERE starts_with(\"t0\".\"Name\", $1)"
        ),
        ["ends with"] = (
            Where(Function(SqlStringOperation.EndsWith, Name, Text)),
            Ids + " WHERE right(\"t0\".\"Name\", length($1)) = $1"
        ),
        ["length"] = (Select([Function(SqlStringOperation.Length, Name)]), "SELECT length(\"t0\".\"Name\")" + From),
        ["lower"] = (Select([Function(SqlStringOperation.Lower, Name)]), "SELECT lower(\"t0\".\"Name\")" + From),
        ["upper"] = (Select([Function(SqlStringOperation.Upper, Name)]), "SELECT upper(\"t0\".\"Name\")" + From),
        ["trim"] = (Select([Function(SqlStringOperation.Trim, Name, Text)]), "SELECT btrim(\"t0\".\"Name\", $1)" + From),
        ["like"] = (Where(new SqlLike(Name, Text)), Ids + " WHERE \"t0\".\"Name\" LIKE $1"),
        ["any"] = (Where(new SqlAny(Id, Parameter(1, ScalarKind.Int32, "integer"))), Ids + " WHERE \"t0\".\"Id\" = ANY($1)"),
        ["and over comparisons"] = (
            Where(And(Compare(SqlOperator.Greater, Age, First), IsActive)),
            Ids + " WHERE \"t0\".\"Age\" > $1 AND \"t0\".\"IsActive\""
        ),
        ["or inside and"] = (
            Where(
                And(
                    new SqlBinary(
                        SqlOperator.Or,
                        Compare(SqlOperator.Less, Age, First),
                        IsActive,
                        ScalarKind.Boolean,
                        "boolean",
                        false
                    ),
                    Compare(SqlOperator.Equal, Id, Second)
                )
            ),
            Ids + " WHERE (\"t0\".\"Age\" < $1 OR \"t0\".\"IsActive\") AND \"t0\".\"Id\" = $2"
        ),
        ["not inside and"] = (
            Where(And(Not(IsActive), Compare(SqlOperator.GreaterOrEqual, Age, First))),
            Ids + " WHERE NOT (\"t0\".\"IsActive\") AND \"t0\".\"Age\" >= $1"
        ),
        ["arithmetic"] = (
            Select([
                Arithmetic(SqlOperator.Multiply, Arithmetic(SqlOperator.Add, Age, First), Second),
                Arithmetic(SqlOperator.Subtract, Age, Arithmetic(SqlOperator.Subtract, First, Second)),
                Arithmetic(SqlOperator.Subtract, Arithmetic(SqlOperator.Subtract, Age, First), Second),
            ]),
            "SELECT (\"t0\".\"Age\" + $1) * $2, \"t0\".\"Age\" - ($1 - $2), \"t0\".\"Age\" - $1 - $2" + From
        ),
        ["inner join"] = (
            FromOrders(new SqlJoinSource(Orders, Customers, SqlJoinKind.Inner, OrderToCustomer)),
            OrderFrom + " INNER JOIN" + JoinCustomer
        ),
        ["left join"] = (
            FromOrders(new SqlJoinSource(Orders, Customers, SqlJoinKind.Left, OrderToCustomer)),
            OrderFrom + " LEFT JOIN" + JoinCustomer
        ),
        ["cross join"] = (
            FromOrders(new SqlJoinSource(Orders, Customers, SqlJoinKind.Cross, null)),
            OrderFrom + " CROSS JOIN \"Customer\" AS \"t1\""
        ),
        ["joins nested on the left"] = (
            FromOrders(
                new SqlJoinSource(
                    new SqlJoinSource(Orders, Customers, SqlJoinKind.Inner, OrderToCustomer),
                    Lines,
                    SqlJoinKind.Left,
                    OrderToLine
                )
            ),
            OrderFrom + " INNER JOIN" + JoinCustomer + " LEFT JOIN \"Line\" AS \"t2\" ON \"t2\".\"OrderId\" = \"t0\".\"Id\""
        ),
        ["joins nested on the right"] = (
            FromOrders(
                new SqlJoinSource(
                    Orders,
                    new SqlJoinSource(Customers, Lines, SqlJoinKind.Cross, null),
                    SqlJoinKind.Left,
                    OrderToCustomer
                )
            ),
            OrderFrom
                + " LEFT JOIN (\"Customer\" AS \"t1\" CROSS JOIN \"Line\" AS \"t2\") ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
        ),
        ["join of a derived table"] = (
            FromOrders(
                new SqlJoinSource(
                    Orders,
                    new SqlDerivedSource(
                        new SelectExpression(Customers, null, [], First, null, false, [new(CustomerId, null)]),
                        "t1"
                    ),
                    SqlJoinKind.Inner,
                    OrderToCustomer
                )
            ),
            OrderFrom
                + " INNER JOIN (SELECT \"t1\".\"Id\" FROM \"Customer\" AS \"t1\" LIMIT $1) AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
        ),
        ["row number"] = (
            FromOrders(Orders) with
            {
                Projection = [new(new SqlRowNumber([OrderCustomerId], [new(OrderPlacedOn, false), new(OrderId, true)]), "r")],
            },
            "SELECT ROW_NUMBER() OVER (PARTITION BY \"t0\".\"CustomerId\" ORDER BY \"t0\".\"PlacedOn\", \"t0\".\"Id\" DESC) AS \"r\" FROM \"Order\" AS \"t0\""
        ),
        ["row number of nullable orderings"] = (
            FromOrders(Orders) with
            {
                Projection = [new(new SqlRowNumber([], [new(CustomerNickname, false), new(LineNickname, true)]), null)],
            },
            "SELECT ROW_NUMBER() OVER (ORDER BY \"t1\".\"Nickname\" NULLS FIRST, \"t2\".\"Nickname\" DESC NULLS LAST) FROM \"Order\" AS \"t0\""
        ),
        ["group by and having"] = (
            Select([Name, CountAll]) with
            {
                Predicate = IsActive,
                GroupBy = [Name, Age],
                Having = Compare(SqlOperator.Greater, CountAll, Long),
                Orderings = [new(Name, false)],
            },
            "SELECT \"t0\".\"Name\", COUNT(*)"
                + From
                + " WHERE \"t0\".\"IsActive\" GROUP BY \"t0\".\"Name\", \"t0\".\"Age\" HAVING COUNT(*) > $1 ORDER BY \"t0\".\"Name\""
        ),
        ["group by alone"] = (
            Select([Name]) with
            {
                GroupBy = [Name],
            },
            "SELECT \"t0\".\"Name\"" + From + " GROUP BY \"t0\".\"Name\""
        ),
        ["count filtered"] = (
            Select([CountAll with { Filter = IsActive }]),
            "SELECT COUNT(CASE WHEN \"t0\".\"IsActive\" THEN 1 END)" + From
        ),
        ["sum filtered"] = (
            Select([Sum(Age) with { Filter = IsActive }]),
            "SELECT COALESCE(SUM(CASE WHEN \"t0\".\"IsActive\" THEN \"t0\".\"Age\" END), 0)::integer" + From
        ),
        ["count distinct"] = (Select([Count(Name) with { Distinct = true }]), "SELECT COUNT(DISTINCT \"t0\".\"Name\")" + From),
        ["sum distinct"] = (
            Select([Sum(Age) with { Distinct = true }]),
            "SELECT COALESCE(SUM(DISTINCT \"t0\".\"Age\"), 0)::integer" + From
        ),
        ["average distinct"] = (
            Select([
                new SqlAggregate(SqlAggregateKind.Average, Age, ScalarKind.Double, "double precision", true) { Distinct = true },
            ]),
            "SELECT AVG(DISTINCT \"t0\".\"Age\"::double precision)" + From
        ),
        ["count distinct filtered"] = (
            Select([Count(Name) with { Distinct = true, Filter = IsActive }]),
            "SELECT COUNT(DISTINCT CASE WHEN \"t0\".\"IsActive\" THEN \"t0\".\"Name\" END)" + From
        ),
        ["scalar subquery"] = (
            FromOrders(Orders) with
            {
                Projection = [new(OrderId, null), new(LineCount, "n")],
            },
            "SELECT \"t0\".\"Id\", " + LineCountText + " AS \"n\" FROM \"Order\" AS \"t0\""
        ),
        ["scalar subquery as an operand"] = (
            FromOrders(Orders) with
            {
                Predicate = Compare(SqlOperator.Greater, LineCount, Long),
                Projection = [new(new SqlBinary(SqlOperator.Add, LineCount, Long, ScalarKind.Int64, "bigint", false), null)],
            },
            "SELECT " + LineCountText + " + $1 FROM \"Order\" AS \"t0\" WHERE " + LineCountText + " > $1"
        ),
        ["union"] = SetCase(SqlSetKind.Union, "UNION"),
        ["union all"] = SetCase(SqlSetKind.UnionAll, "UNION ALL"),
        ["intersect"] = SetCase(SqlSetKind.Intersect, "INTERSECT"),
        ["except"] = SetCase(SqlSetKind.Except, "EXCEPT"),
        ["set operand paged"] = (
            OverSet(
                new SqlSetSource(
                    LeftOperand(First) with
                    {
                        Orderings = [new(Age, true)],
                        Limit = Second,
                    },
                    RightOperand(Parameter(3, ScalarKind.Int32, "integer")),
                    SqlSetKind.UnionAll,
                    "t2"
                )
            ),
            "SELECT \"t2\".\"c0\", \"t2\".\"c1\" FROM (("
                + LeftText
                + " WHERE \"t0\".\"Age\" > $1 ORDER BY \"t0\".\"Age\" DESC LIMIT $2) UNION ALL ("
                + RightText
                + " WHERE \"t1\".\"Age\" < $3)) AS \"t2\""
        ),
    };

    private const string LineCountText = "(SELECT COUNT(*) FROM \"Line\" AS \"t2\" WHERE \"t2\".\"OrderId\" = \"t0\".\"Id\")";
    private const string LeftText = "SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" FROM \"Patrons\" AS \"t0\"";
    private const string RightText = "SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"Name\" AS \"c1\" FROM \"Patrons\" AS \"t1\"";

    private static string Ids => "SELECT \"t0\".\"Id\"" + From;

    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Generates_select_forms(string name)
    {
        (SelectExpression select, string sql) = Cases[name];

        Assert.Equal(sql, PostgresSqlDialect.Instance.Generate(select).Sql);
    }

    [Fact]
    public void Placeholders_are_numbered_by_first_appearance()
    {
        SqlParameter a = new(new ParameterKey(3, 0), ScalarKind.String, "text", false);
        SqlParameter b = new(new ParameterKey(1, 0), ScalarKind.String, "text", false);
        SqlParameter aAgain = new(new ParameterKey(3, 0), ScalarKind.String, "text", true);
        SqlParameter variant = new(new ParameterKey(3, 1), ScalarKind.String, "text", false);
        SqlParameter module = new(new ParameterKey(ParameterKey.ModuleSlot, 0), ScalarKind.String, "text", false);
        SqlParameter otherType = new(new ParameterKey(3, 0), ScalarKind.String, "citext", false);

        GeneratedQuery query = PostgresSqlDialect.Instance.Generate(Select([a, b, aAgain, variant, module, otherType]));

        Assert.Equal("SELECT $1, $2, $1, $3, $4, $5::citext::text" + From, query.Sql);
        Assert.Equal([a, b, variant, module, otherType], query.Placeholders);
    }

    [Theory]
    [InlineData(nameof(SqlAggregateKind.Sum))]
    [InlineData(nameof(SqlAggregateKind.Average))]
    [InlineData(nameof(SqlAggregateKind.Min))]
    [InlineData(nameof(SqlAggregateKind.Max))]
    public void Only_count_takes_no_operand(string kind)
    {
        SelectExpression select = Select([
            new SqlAggregate(Enum.Parse<SqlAggregateKind>(kind), null, ScalarKind.Int32, "integer", false),
        ]);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            PostgresSqlDialect.Instance.Generate(select)
        );

        Assert.Equal($"{kind} needs an operand: only COUNT(*) has none.", error.Message);
    }

    [Fact]
    public void A_filter_or_distinct_does_not_stand_for_an_operand()
    {
        SelectExpression filtered = Select([
            new SqlAggregate(SqlAggregateKind.Sum, null, ScalarKind.Int32, "integer", false) { Filter = IsActive },
        ]);
        SelectExpression distinct = Select([CountAll with { Distinct = true }]);

        Assert.Equal(
            "Sum needs an operand: only COUNT(*) has none.",
            Assert.Throws<InvalidOperationException>(() => PostgresSqlDialect.Instance.Generate(filtered)).Message
        );
        Assert.Equal(
            "COUNT(DISTINCT …) needs an operand.",
            Assert.Throws<InvalidOperationException>(() => PostgresSqlDialect.Instance.Generate(distinct)).Message
        );
    }

    [Fact]
    public void Set_operand_placeholders_are_numbered_left_to_right()
    {
        SqlParameter left = Parameter(5, ScalarKind.Int32, "integer");
        SqlParameter right = Parameter(4, ScalarKind.Int32, "integer");

        GeneratedQuery query = PostgresSqlDialect.Instance.Generate(
            OverSet(new SqlSetSource(LeftOperand(left), RightOperand(right), SqlSetKind.Except, "t2"))
        );

        Assert.Equal(
            "SELECT \"t2\".\"c0\", \"t2\".\"c1\" FROM (("
                + LeftText
                + " WHERE \"t0\".\"Age\" > $1) EXCEPT ("
                + RightText
                + " WHERE \"t1\".\"Age\" < $2)) AS \"t2\"",
            query.Sql
        );
        Assert.Equal([left, right], query.Placeholders);
    }

    [Fact]
    public void Join_condition_is_rewritten_as_a_filter()
    {
        SqlBinary sameNickname = new(SqlOperator.Equal, CustomerNickname, LineNickname, ScalarKind.Boolean, "boolean", true);
        SqlBinary otherNickname = new(SqlOperator.NotEqual, CustomerNickname, Text, ScalarKind.Boolean, "boolean", true);
        SelectExpression inner = new(
            Customers,
            otherNickname,
            [],
            null,
            null,
            false,
            [new(CustomerId, null), new(CustomerNickname, null)]
        );
        SelectExpression select = FromOrders(
            new SqlJoinSource(
                new SqlJoinSource(Orders, new SqlDerivedSource(inner, "t1"), SqlJoinKind.Left, OrderToCustomer),
                Lines,
                SqlJoinKind.Inner,
                And(OrderToLine, sameNickname)
            )
        );

        string sql = PostgresSqlDialect.Instance.Generate(NullSemantics.Rewrite(select)).Sql;

        Assert.Equal(
            OrderFrom
                + " LEFT JOIN (SELECT \"t1\".\"Id\", \"t1\".\"Nickname\" FROM \"Customer\" AS \"t1\""
                + " WHERE \"t1\".\"Nickname\" <> $1 OR \"t1\".\"Nickname\" IS NULL) AS \"t1\""
                + " ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
                + " INNER JOIN \"Line\" AS \"t2\" ON \"t2\".\"OrderId\" = \"t0\".\"Id\""
                + " AND (\"t1\".\"Nickname\" = \"t2\".\"Nickname\" OR \"t1\".\"Nickname\" IS NULL AND \"t2\".\"Nickname\" IS NULL)",
            sql
        );
    }

    [Fact]
    public void Row_number_orderings_are_values()
    {
        SqlBinary nullableTest = new(SqlOperator.Equal, CustomerNickname, LineNickname, ScalarKind.Boolean, "boolean", true);
        SelectExpression select = FromOrders(Orders) with
        {
            Projection = [new(new SqlRowNumber([nullableTest], [new(nullableTest, false)]), null)],
        };

        string sql = PostgresSqlDialect.Instance.Generate(NullSemantics.Rewrite(select)).Sql;

        const string twoValued =
            "COALESCE(\"t1\".\"Nickname\" = \"t2\".\"Nickname\", FALSE) OR \"t1\".\"Nickname\" IS NULL AND \"t2\".\"Nickname\" IS NULL";
        Assert.Equal(
            "SELECT ROW_NUMBER() OVER (PARTITION BY " + twoValued + " ORDER BY " + twoValued + ") FROM \"Order\" AS \"t0\"",
            sql
        );
    }

    [Fact]
    public void Right_side_of_a_left_join_may_be_null()
    {
        SqlTableSource profiles = new(new SqlTable(null, "Profile"), "t3");
        SqlJoinSource source = new(
            new SqlJoinSource(
                Orders,
                new SqlJoinSource(Customers, Lines, SqlJoinKind.Inner, OrderToLine),
                SqlJoinKind.Left,
                OrderToCustomer
            ),
            profiles,
            SqlJoinKind.Inner,
            OrderToCustomer
        );

        Assert.False(source.IsNullable("t0"));
        Assert.True(source.IsNullable("t1"));
        Assert.True(source.IsNullable("t2"));
        Assert.False(source.IsNullable("t3"));
        Assert.False(source.IsNullable("t9"));
        Assert.False(Orders.IsNullable("t0"));
        Assert.False(new SqlJoinSource(Orders, Customers, SqlJoinKind.Cross, null).IsNullable("t1"));
        Assert.True(new SqlJoinSource(Orders, Customers, SqlJoinKind.Left, OrderToCustomer).IsNullable("t1"));
        Assert.Equal("t3", source.Alias);
    }

    [Fact]
    public void Aliases_are_unique_per_select()
    {
        SelectExpression select = FromOrders(new SqlJoinSource(Orders, Customers with { Alias = "t0" }, SqlJoinKind.Cross, null));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            PostgresSqlDialect.Instance.Generate(select)
        );

        Assert.Equal("The alias t0 names two sources of one select.", error.Message);
    }

    [Fact]
    public void Derived_table_keeps_its_own_aliases()
    {
        SelectExpression inner = new(Orders, null, [], null, null, false, [new(OrderId, "c0")]);
        SelectExpression select = new(
            new SqlJoinSource(new SqlDerivedSource(inner, "t1"), Lines with { Alias = "t0" }, SqlJoinKind.Cross, null),
            null,
            [],
            null,
            null,
            false,
            [new(new SqlColumnRef("t1", "c0", ScalarKind.Int32, "integer", false), null)]
        );

        Assert.Equal(
            "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\" FROM \"Order\" AS \"t0\") AS \"t1\" CROSS JOIN \"Line\" AS \"t0\"",
            PostgresSqlDialect.Instance.Generate(select).Sql
        );
    }

    private static (SelectExpression, string) SetCase(SqlSetKind kind, string keyword) =>
        (
            OverSet(new SqlSetSource(LeftOperand(First), RightOperand(Second), kind, "t2")),
            "SELECT \"t2\".\"c0\", \"t2\".\"c1\" FROM (("
                + LeftText
                + " WHERE \"t0\".\"Age\" > $1) "
                + keyword
                + " ("
                + RightText
                + " WHERE \"t1\".\"Age\" < $2)) AS \"t2\""
        );

    private static SelectExpression LeftOperand(SqlParameter age) =>
        new(Patrons, Compare(SqlOperator.Greater, Age, age), [], null, null, false, [new(Id, "c0"), new(Name, "c1")]);

    private static SelectExpression RightOperand(SqlParameter age) =>
        new(
            Patrons with
            {
                Alias = "t1",
            },
            Compare(SqlOperator.Less, Age with { Table = "t1" }, age),
            [],
            null,
            null,
            false,
            [new(Id with { Table = "t1" }, "c0"), new(Name with { Table = "t1" }, "c1")]
        );

    private static SelectExpression OverSet(SqlSetSource source) =>
        new(
            source,
            null,
            [],
            null,
            null,
            false,
            [new(Id with { Table = "t2", Name = "c0" }, null), new(Name with { Table = "t2", Name = "c1" }, null)]
        );

    private static SqlAggregate Count(SqlExpression operand) =>
        new(SqlAggregateKind.Count, operand, ScalarKind.Int64, "bigint", false);

    private static SqlAggregate Sum(SqlExpression operand) =>
        new(SqlAggregateKind.Sum, operand, ScalarKind.Int32, "integer", false);

    private static SelectExpression FromOrders(SqlSource source) =>
        new(source, null, [], null, null, false, [new SqlProjection(OrderId, null)]);

    private static SqlColumnRef Column(string name, ScalarKind kind, string storeType, bool nullable) =>
        new("t0", name, kind, storeType, nullable);

    private static SqlParameter Parameter(int slot, ScalarKind kind, string storeType) =>
        new(new ParameterKey(slot, 0), kind, storeType, false);

    private static SelectExpression Select(SqlExpression[] projection) =>
        new(Patrons, null, [], null, null, false, [.. projection.Select(expression => new SqlProjection(expression, null))]);

    private static SelectExpression Where(SqlExpression predicate) => Select([Id]) with { Predicate = predicate };

    private static SelectExpression Scalar(SqlExpression expression) =>
        new(null, null, [], null, null, false, [new SqlProjection(expression, null)]);

    private static SqlBinary Compare(SqlOperator op, SqlExpression left, SqlExpression right) =>
        new(op, left, right, ScalarKind.Boolean, "boolean", false);

    private static SqlBinary And(SqlExpression left, SqlExpression right) =>
        new(SqlOperator.And, left, right, ScalarKind.Boolean, "boolean", false);

    private static SqlBinary Arithmetic(SqlOperator op, SqlExpression left, SqlExpression right) =>
        new(op, left, right, ScalarKind.Int32, "integer", false);

    private static SqlUnary Not(SqlExpression operand) =>
        new(SqlUnaryOperator.Not, operand, ScalarKind.Boolean, "boolean", false);

    private static SqlUnary Unary(SqlUnaryOperator op, SqlExpression operand) =>
        new(op, operand, ScalarKind.Boolean, "boolean", false);

    private static SqlStringFunction Function(SqlStringOperation operation, params SqlExpression[] arguments) =>
        new(operation, arguments, operation is SqlStringOperation.Length ? ScalarKind.Int32 : ScalarKind.String, "text", false);
}
