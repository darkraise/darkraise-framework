using System.ComponentModel.DataAnnotations.Schema;
using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Tests.Data.Query;

public sealed class ExpressionGoldenTests
{
    private const string Count = "SELECT COUNT(*) FROM \"Patrons\" AS \"t0\" WHERE ";

    private const string From = " FROM \"Patrons\" AS \"t0\"";

    private static readonly Dictionary<string, Case> FormCases = BuildFormCases();

    private static readonly Dictionary<string, Case> ConversionCases = BuildConversionCases();

    private static readonly Dictionary<string, Case> EnumCases = BuildEnumCases();

    private static readonly Dictionary<string, Refusal> RefusalCases = BuildRefusalCases();

    public static TheoryData<string> FormNames => [.. FormCases.Keys];

    public static TheoryData<string> ConversionNames => [.. ConversionCases.Keys];

    public static TheoryData<string> EnumNames => [.. EnumCases.Keys];

    public static TheoryData<string> RefusalNames => [.. RefusalCases.Keys];

    // The cases that produce SQL text, for the gate check (GateCheckTests); the refusals stay with their own theories.
    internal static IEnumerable<KeyValuePair<string, GoldenQuery>> GateQueries =>
        FormCases
            .Select(c => new KeyValuePair<string, GoldenQuery>(
                "Forms/" + c.Key,
                new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
            ))
            .Concat(
                ConversionCases.Select(c => new KeyValuePair<string, GoldenQuery>(
                    "Conversions/" + c.Key,
                    new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
                ))
            )
            .Concat(
                EnumCases.Select(c => new KeyValuePair<string, GoldenQuery>(
                    "Enums/" + c.Key,
                    new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
                ))
            );

    [Theory]
    [MemberData(nameof(FormNames))]
    public void Forms(string name) => AssertGolden(FormCases[name]);

    [Theory]
    [MemberData(nameof(ConversionNames))]
    public void Conversions(string name) => AssertGolden(ConversionCases[name]);

    [Theory]
    [MemberData(nameof(EnumNames))]
    public void Enums_and_type_mapping(string name) => AssertGolden(EnumCases[name]);

    [Theory]
    [MemberData(nameof(RefusalNames))]
    public void Refusals(string name)
    {
        Refusal refusal = RefusalCases[name];
        using QueryShop shop = QueryShop.Offline();
        Expression tree = refusal.Query(shop).Expression;

        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            shop.QueryProvider.TranslateForTest(tree, refusal.Terminal)
        );

        Assert.Equal(refusal.Printed + ": " + refusal.Reason, error.Message);
    }

    [Fact]
    public void Enum_value_without_a_name_is_refused_before_any_io()
    {
        using QueryShop shop = QueryShop.Offline();
        var bad = (Status)9;

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            shop.QueryProvider.TranslateForTest(shop.Patrons.Where(p => p.Tier == bad).Expression, TerminalOperator.Count)
        );

        Assert.Equal("Patron.Tier: the value has no member name in Status, so it cannot be written as text.", error.Message);
    }

    [Theory]
    [InlineData("created-local", "Patron.Created", "Local", "timestamp with time zone", "Utc")]
    [InlineData("stamp-utc", "Patron.Stamp", "Utc", "timestamp without time zone", "Unspecified")]
    [InlineData("day-utc", "Patron.Day", "Utc", "date", "Unspecified")]
    public void DateTime_kinds(string name, string column, string kind, string storeType, string expected)
    {
        using QueryShop shop = QueryShop.Offline();
        DateTime local = new(2026, 12, 4, 8, 0, 0, DateTimeKind.Local);
        DateTime utc = new(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);
        IQueryable<Patron> query = name switch
        {
            "created-local" => shop.Patrons.Where(p => p.Created > local),
            "stamp-utc" => shop.Patrons.Where(p => p.Stamp > utc),
            _ => shop.Patrons.Where(p => p.Day > utc),
        };

        ArgumentException error = Assert.Throws<ArgumentException>(() =>
            shop.QueryProvider.TranslateForTest(query.Expression, TerminalOperator.Count)
        );

        Assert.Equal(
            $"{column}: a DateTime of Kind {kind} cannot be compared with a column of type {storeType}, which takes Kind {expected}.",
            error.Message
        );
    }

    [Fact]
    public void DateTime_kinds_the_column_takes_pass()
    {
        using QueryShop shop = QueryShop.Offline();
        DateTime utc = new(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);
        DateTime unspecified = new(2026, 12, 4);

        (string created, IReadOnlyList<object?> createdValues) = shop.QueryProvider.TranslateForTest(
            shop.Patrons.Where(p => p.Created > utc).Expression,
            TerminalOperator.Count
        );
        (string day, IReadOnlyList<object?> dayValues) = shop.QueryProvider.TranslateForTest(
            shop.Patrons.Where(p => p.Day > unspecified).Expression,
            TerminalOperator.Count
        );

        Assert.Equal(Count + "\"t0\".\"Created\" > $1", created);
        Assert.Equal([utc], createdValues);
        Assert.Equal(Count + "\"t0\".\"Day\" > $1", day);
        Assert.Equal([unspecified], dayValues);
    }

    [Fact]
    public void DateTime_compared_with_no_column_is_written_by_its_kind()
    {
        using QueryShop shop = QueryShop.Offline();
        DateTime a = new(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);
        DateTime b = new(2026, 12, 5);
        DateTime local = new(2026, 12, 4, 8, 0, 0, DateTimeKind.Local);

        (string sql, IReadOnlyList<object?> values) = shop.QueryProvider.TranslateForTest(
            shop.Patrons.Select(p => p.IsActive ? a : b).Expression,
            TerminalOperator.ToList
        );
        ArgumentException error = Assert.Throws<ArgumentException>(() =>
            shop.QueryProvider.TranslateForTest(
                shop.Patrons.Select(p => p.IsActive ? local : b).Expression,
                TerminalOperator.ToList
            )
        );

        Assert.Equal("SELECT CASE WHEN \"t0\".\"IsActive\" THEN $1 ELSE $2 END" + From, sql);
        Assert.Equal([a, b], values);
        Assert.Equal(
            "local: a DateTime of Kind Local cannot be sent; convert it with ToUniversalTime() or give it Kind Unspecified.",
            error.Message
        );
    }

    [Fact]
    public void Kindless_parameter()
    {
        using QueryShop shop = QueryShop.Offline();
        var uri = new Uri("https://example.com/");

        NotSupportedException selected = Assert.Throws<NotSupportedException>(() =>
            shop.QueryProvider.TranslateForTest(shop.Patrons.Select(p => uri).Expression, TerminalOperator.ToList)
        );
        NotSupportedException compared = Assert.Throws<NotSupportedException>(() =>
            shop.QueryProvider.TranslateForTest(shop.Patrons.Where(p => p.Name.Equals(uri)).Expression, TerminalOperator.Count)
        );

        Assert.Equal("uri: the value has no type a parameter can carry.", selected.Message);
        Assert.Equal(
            "p.Name.Equals(uri): only T.Equals(T), string.Equals(string, string) and object.Equals(object) with an argument "
                + "of the receiver's type translate.",
            compared.Message
        );
    }

    [Fact]
    public void Unmapped_property_is_refused()
    {
        using var shop = new TicketShop(
            new DbContextOptionsBuilder<TicketShop>().UsePostgres("Host=localhost;Username=none;Database=none").Options
        );

        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            shop.QueryProvider.TranslateForTest(shop.Tickets.Where(t => t.Draft > 1).Expression, TerminalOperator.Count)
        );

        Assert.Equal("t.Draft: the property is not mapped.", error.Message);
    }

    public sealed class Ticket
    {
        public int Id { get; set; }

        [NotMapped]
        public int Draft { get; set; }
    }

    public sealed class TicketShop(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Ticket> Tickets => Set<Ticket>();
    }

    public sealed class Card
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

#pragma warning disable CA1051 // A public field is the case under test: an initializer may assign only properties.
        public int Field;
#pragma warning restore CA1051
    }

    private static void AssertGolden(Case golden)
    {
        using QueryShop shop = QueryShop.Offline();

        (string sql, IReadOnlyList<object?> values) = shop.QueryProvider.TranslateForTest(
            golden.Query(shop).Expression,
            golden.Terminal
        );

        Assert.Equal(golden.Sql, sql);
        Assert.Equal(golden.Values, values);
    }

    private static Dictionary<string, Case> BuildFormCases()
    {
        int x = 30;
        int y = 40;
        int z = 3;
        string s = "Ann";
        bool flag = true;
        return new()
        {
            ["has-value"] = Where(p => p.Rank.HasValue, "\"t0\".\"Rank\" IS NOT NULL"),
            ["value"] = Where(p => p.Rank!.Value == Status.Gold, "\"t0\".\"Rank\" = $1", 3),
            ["equal"] = Where(p => p.Age == x, "\"t0\".\"Age\" = $1", x),
            ["not-equal"] = Where(p => p.Age != x, "\"t0\".\"Age\" <> $1", x),
            ["less"] = Where(p => p.Age < x, "\"t0\".\"Age\" < $1", x),
            ["less-or-equal"] = Where(p => p.Age <= x, "\"t0\".\"Age\" <= $1", x),
            ["greater"] = Where(p => p.Age > x, "\"t0\".\"Age\" > $1", x),
            ["greater-or-equal"] = Where(p => p.Age >= x, "\"t0\".\"Age\" >= $1", x),
            ["value-on-the-left"] = Where(p => x < p.Age, "$1 < \"t0\".\"Age\"", x),
            ["logic"] = Where(
                p => p.IsActive && (p.Age > x || !(p.Age < y)),
                "\"t0\".\"IsActive\" AND (\"t0\".\"Age\" > $1 OR NOT (\"t0\".\"Age\" < $2))",
                x,
                y
            ),
            ["bool-column"] = Where(p => p.IsActive, "\"t0\".\"IsActive\""),
            ["not-bool-column"] = Where(p => !p.IsActive, "NOT (\"t0\".\"IsActive\")"),
            ["bool-parameter"] = Where(p => flag, "$1", true),
            ["modulo"] = Where(p => p.Age % 2 == 1, "\"t0\".\"Age\" % $1 = $2", 2, 1),
            ["arithmetic"] = Where(
                p => (p.Age + x) * z - p.Age / z > y,
                "(\"t0\".\"Age\" + $1) * $2 - \"t0\".\"Age\" / $3 > $4",
                x,
                z,
                z,
                y
            ),
            ["negate"] = Where(p => -p.Points < x, "-\"t0\".\"Points\" < $1", (long)x),
            ["int-equals"] = Where(p => p.Age.Equals(x), "\"t0\".\"Age\" = $1", x),
#pragma warning disable CA1309 // the forms without a StringComparison are the ones translated
            ["string-equals"] = Where(p => p.Name.Equals(s), "\"t0\".\"Name\" = $1", s),
            ["static-string-equals"] = Where(p => string.Equals(p.Name, s), "\"t0\".\"Name\" = $1", s),
#pragma warning restore CA1309
            ["object-equals"] = Where(p => p.Age.Equals((object)x), "\"t0\".\"Age\" = $1", x),
            ["object-equals-column"] = Where(p => p.Age.Equals((object)p.Id), "\"t0\".\"Age\" = \"t0\".\"Id\""),
            ["is-null-or-empty"] = Where(
                p => string.IsNullOrEmpty(p.Nickname),
                "\"t0\".\"Nickname\" IS NULL OR \"t0\".\"Nickname\" = ''"
            ),
            ["not-is-null-or-empty"] = Where(
                p => !string.IsNullOrEmpty(p.Nickname),
                "NOT (\"t0\".\"Nickname\" IS NULL OR \"t0\".\"Nickname\" = '')"
            ),
            ["bytes-null"] = Where(p => p.Photo == null, "\"t0\".\"Photo\" IS NULL"),
            ["bytes-not-null"] = Where(p => p.Photo != null, "\"t0\".\"Photo\" IS NOT NULL"),
            ["bytes-null-on-the-left"] = Where(p => null == p.Photo, "\"t0\".\"Photo\" IS NULL"),
            ["coalesce"] = Where(p => (p.Nickname ?? s) == p.Name, "COALESCE(\"t0\".\"Nickname\", $1) = \"t0\".\"Name\"", s),
            ["conditional"] = Where(
                p => (p.IsActive ? p.Age : y) > x,
                "CASE WHEN \"t0\".\"IsActive\" THEN \"t0\".\"Age\" ELSE $1 END > $2",
                y,
                x
            ),
        };
    }

    private static Dictionary<string, Case> BuildConversionCases()
    {
        long someLong = 7_000_000_000;
        Status? r = Status.Gold;
        double half = 0.5;
        return new()
        {
            ["short-column-int-constant"] = Where(p => p.Qty == 5, "\"t0\".\"Qty\" = $1", 5),
            ["int-column-long-value"] = Where(p => p.Age == someLong, "\"t0\".\"Age\" = $1", someLong),
            ["real-column-double-column"] = Where(p => p.Score > p.Ratio, "\"t0\".\"Score\" > \"t0\".\"Ratio\""),
            ["int-column-numeric-column"] = Where(p => p.Balance > p.Age, "\"t0\".\"Balance\" > \"t0\".\"Age\"::numeric"),
            ["arithmetic-keeps-the-cast"] = new(
                s => s.Patrons.Select(p => p.Age + 1.5),
                TerminalOperator.ToList,
                "SELECT \"t0\".\"Age\"::double precision + $1" + From,
                [1.5]
            ),
            ["comparison-over-arithmetic-keeps-the-cast"] = Where(
                p => p.Qty + half > 2,
                "\"t0\".\"Qty\"::double precision + $1 > $2",
                half,
                2.0
            ),
            ["nullable-enum"] = Where(p => p.Rank == r, "\"t0\".\"Rank\" = $1", 3),
            ["nullable-of-the-same-type"] = Where(p => p.Discount == p.Balance, "\"t0\".\"Discount\" = \"t0\".\"Balance\""),
        };
    }

    private static Dictionary<string, Case> BuildEnumCases()
    {
        Status s = Status.Gold;
        Mood m = Mood.Busy;
        return new()
        {
            ["integer-enum-constant"] = Where(p => p.Level == Status.Gold, "\"t0\".\"Level\" = $1", 3),
            ["integer-enum-ordering"] = Where(p => p.Level > Status.Bronze, "\"t0\".\"Level\" > $1", 1),
            ["text-enum-variable"] = Where(p => p.Tier == s, "\"t0\".\"Tier\" = $1::character varying", "Gold"),
            ["text-enum-constant"] = Where(p => p.Tier != Status.None, "\"t0\".\"Tier\" <> $1::character varying", "None"),
            ["text-enum-equals"] = Where(p => p.Tier.Equals(s), "\"t0\".\"Tier\" = $1::character varying", "Gold"),
            ["coalesce-typed-as-the-column"] = Where(
                p => (p.Mood ?? Mood.Calm) == m,
                "COALESCE(\"t0\".\"Mood\", $1::mood) = $2::mood",
                "Calm",
                "Busy"
            ),
            ["selected-column-keeps-its-mapping"] = new(
                q => q.Patrons.Select(p => p.Tier).Where(t => t == s),
                TerminalOperator.ToList,
                "SELECT \"t0\".\"Tier\"" + From + " WHERE \"t0\".\"Tier\" = $1::character varying",
                ["Gold"]
            ),
            ["derived-column-keeps-its-mapping"] = new(
                q => q.Patrons.Select(p => p.Tier).Distinct().Where(t => t == s),
                TerminalOperator.ToList,
                "SELECT \"t1\".\"c0\" FROM (SELECT DISTINCT \"t0\".\"Tier\" AS \"c0\""
                    + From
                    + ") AS \"t1\" WHERE \"t1\".\"c0\" = $1::character varying",
                ["Gold"]
            ),
        };
    }

    private static Dictionary<string, Refusal> BuildRefusalCases()
    {
        Status s = Status.Gold;
        long someLong = 30;
        Patron entity = new();
        double one = 1;
        float half = 0.5f;
        const string floatRemainder =
            "% of a float or a double is not supported: PostgreSQL has no remainder operator for real and double precision.";
        byte[] bytes = [1, 2];
        string text = "Ann";
        const string textOrder =
            "an enum stored as text has no order: <, <=, > and >= do not translate (its text order is not its numeric order).";
        const string equalsOverloads =
            "only T.Equals(T), string.Equals(string, string) and object.Equals(object) with an argument of the receiver's type translate.";
        ParameterExpression patron = Expression.Parameter(typeof(Patron), "p");
        Expression<Func<Patron, bool>> checkedWidening = Expression.Lambda<Func<Patron, bool>>(
            Expression.GreaterThan(
                Expression.ConvertChecked(Expression.Property(patron, nameof(Patron.Age)), typeof(long)),
                Expression.Constant(30L)
            ),
            patron
        );
        return new()
        {
            ["bytes-compared"] = Refused(
                q => q.Patrons.Where(p => p.Photo == bytes),
                "p.Photo == bytes",
                "C# compares byte arrays by reference: only == null and != null translate."
            ),
            ["equals-other-type"] = Refused(
                q => q.Patrons.Where(p => p.Age.Equals((object)someLong)),
                "p.Age.Equals((Object)someLong)",
                equalsOverloads
            ),
            ["equals-comparison"] = Refused(
                q => q.Patrons.Where(p => p.Name.Equals(text, StringComparison.Ordinal)),
                "p.Name.Equals(text, <StringComparison>)",
                equalsOverloads
            ),
            ["narrowing"] = Refused(
                q => q.Patrons.Where(p => (int)p.Balance > 3),
                "(Int32)p.Balance",
                "the conversion from Decimal to Int32 cannot be translated to SQL."
            ),
            ["number-to-enum"] = Refused(
                q => q.Patrons.Where(p => (Status)p.Age == Status.Gold),
                "(Status)p.Age",
                "the conversion from Int32 to Status cannot be translated to SQL."
            ),
            ["text-enum-to-number"] = Refused(
                q => q.Patrons.Select(p => (int)p.Tier),
                "(Int32)p.Tier",
                "the conversion from Status to Int32 cannot be translated to SQL."
            ),
            ["decimal-to-double"] = Refused(
                q => q.Patrons.Select(p => (double)p.Balance),
                "(Double)p.Balance",
                "the conversion from Decimal to Double cannot be translated to SQL."
            ),
            ["convert-checked"] = Refused(
                q => q.Patrons.Where(checkedWidening),
                "(Int64)p.Age",
                "a checked conversion cannot be translated to SQL."
            ),
            ["type-as"] = Refused(q => q.Patrons.Select(p => p as object), "p as Object", "'as' cannot be translated to SQL."),
            ["integer-enum-against-text-enum"] = Refused(
                q => q.Patrons.Where(p => p.Level == p.Tier),
                "((Int32)p.Level) == ((Int32)p.Tier)",
                "an enum stored as a number cannot be compared with one stored as text."
            ),
            ["text-enum-ordering"] = Refused(q => q.Patrons.Where(p => p.Tier > s), "((Int32)p.Tier) > (Int32)s", textOrder),
            ["modulo-of-a-double"] = Refused(q => q.Patrons.Where(p => p.Score % one == 0), "p.Score % one", floatRemainder),
            ["modulo-of-a-float"] = Refused(q => q.Patrons.Select(p => p.Ratio % half), "p.Ratio % half", floatRemainder),
            ["aggregate-of-an-entity"] = new(
                q => q.Patrons,
                TerminalOperator.Min,
                "Patron",
                "Min needs a scalar: select one first."
            ),
            ["initializer-field"] = Refused(
                q => q.Patrons.Select(p => new Card { Field = p.Id }),
                "new Card() { Field = p.Id }",
                "an initializer translates only property assignments."
            ),
            ["member-not-projected"] = Refused(
                q => q.Patrons.Select(p => new Card { Id = p.Id }).Where(c => c.Name == text),
                "c.Name",
                "the member is not set by the projection."
            ),
            ["entity-as-value"] = Refused(q => q.Patrons.Where(p => p == entity), "p", "an entity cannot be used as a value."),
            ["collection-over-the-row"] = Refused(
                q => q.Patrons.Where(p => Enumerable.Contains(new[] { p.Id, 1 }, p.Age)),
                "new[] { p.Id, <Int32> }.Contains(p.Age)",
                "Contains translates only over a collection that references no lambda parameter."
            ),
            ["min-of-an-enum"] = new(
                q => q.Patrons.Select(p => p.Level),
                TerminalOperator.Min,
                "Patron.Select(p => p.Level)",
                "Min of an enum is not supported."
            ),
        };
    }

    private static Case Where(Expression<Func<Patron, bool>> predicate, string sql, params object?[] values) =>
        new(q => q.Patrons.Where(predicate), TerminalOperator.Count, Count + sql, values);

    private static Refusal Refused(Func<QueryShop, IQueryable> query, string printed, string reason) =>
        new(query, TerminalOperator.Count, printed, reason);

    private sealed record Case(Func<QueryShop, IQueryable> Query, TerminalOperator Terminal, string Sql, object?[] Values);

    private sealed record Refusal(Func<QueryShop, IQueryable> Query, TerminalOperator Terminal, string Printed, string Reason);
}
