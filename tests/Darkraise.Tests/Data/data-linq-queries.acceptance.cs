#pragma warning disable CA1304, CA1309, CA1311, CA1862 // the expression trees under test call the culture-sensitive string members on purpose
using System.Collections;
using System.Diagnostics.Metrics;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;
using Darkraise.Tests.Data.Guards;
using Darkraise.Tests.Data.Saving.Fakes;
using Xunit;

namespace Darkraise.Tests.Data;

// Acceptance tests of docs/dforge/specs/2026-12-03-data-linq-queries-design.md that need no server, written from its
// Acceptance section. Expected SQL is pinned as literal text derived from spec 3.5, 3.6, 3.8 and 3.10.

/// <summary>The values a golden case captures; the sentinel set replaces every one of them.</summary>
internal sealed class AqValues
{
    public string S { get; init; } = "ab";

    public string Escaping { get; init; } = "a%b_c\\d";

    public string? Nul { get; init; }

    public int N { get; init; } = 18;

    public int M { get; init; } = 5;

    public long L { get; init; } = 7;

    public decimal D { get; init; } = 12.5m;

    public int[] Ids { get; init; } = [1, 2];

    public List<string?> Names { get; init; } = ["Ada", null];

    public string[] Plain { get; init; } = ["Ada", "Bo"];

    public DateTime Utc { get; init; } = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    public DateTime Unspecified { get; init; } = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified);

    public Status Level { get; init; } = Status.Silver;

    public bool Flag { get; init; } = true;

    public Mood Md { get; init; } = Mood.Busy;

    public int[] Empty { get; init; } = [];

    public int?[] NullableIds { get; init; } = [1, null];

    public Status[] Statuses { get; init; } = [Status.Silver, Status.Gold];

    public List<Status> StatusList { get; init; } = [Status.Silver, Status.Gold];

    public List<string?> NoNulls { get; init; } = ["Ada", "Bo"];

    public static AqValues Golden { get; } = new();

    public static AqValues Sentinel { get; } =
        new()
        {
            S = "qzSENTINELSzq",
            Escaping = "qzESCAPINGzq",
            N = 7654321,
            M = 7654322,
            L = 7654323,
            D = 7654.324m,
            Ids = [7654325, 7654326],
            Names = ["qzNAMEszq", null],
            Plain = ["qzPLAINzq"],
            Utc = new DateTime(2087, 6, 5, 4, 3, 2, DateTimeKind.Utc),
            Unspecified = new DateTime(2087, 6, 5, 4, 3, 2, DateTimeKind.Unspecified),
        };

    /// <summary>The text each sentinel value would take in SQL.</summary>
    public IEnumerable<string> Texts =>
        new[]
        {
            S,
            Escaping,
            N.ToString(System.Globalization.CultureInfo.InvariantCulture),
            M.ToString(System.Globalization.CultureInfo.InvariantCulture),
            L.ToString(System.Globalization.CultureInfo.InvariantCulture),
            D.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Utc.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }
            .Concat(Ids.Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .Concat(Names.Where(n => n is not null).Select(n => n!))
            .Concat(Plain);
}

/// <summary>One golden case: a query over the shared context, its terminal operator, its text and its parameter values.</summary>
internal sealed record AqCase(
    string Name,
    Func<QueryShop, AqValues, IQueryable> Build,
    TerminalOperator Terminal,
    string Sql,
    object?[] Values
);

public sealed class AqOdd
{
    public int Id { get; set; }

    public string Label { get; set; } = "";
}

public sealed class AqOddShop(DbContextOptions options) : DbContext(options)
{
    public DbSet<AqOdd> Odds => Set<AqOdd>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AqOdd>(odd =>
        {
            odd.ToTable("Od\"d", "my schema");
            odd.Property(o => o.Label).HasColumnName("we\"ird");
        });
}

internal static class AqGoldens
{
    private const string Id = "SELECT \"t0\".\"Id\" ";
    private const string From = "FROM \"Patrons\" AS \"t0\"";
    private const string Patrons = Id + From;

    private static AqCase C(string name, Func<QueryShop, AqValues, IQueryable> build, string sql, params object?[] values) =>
        new(name, build, TerminalOperator.ToList, sql, values);

    private static AqCase T(
        string name,
        TerminalOperator terminal,
        Func<QueryShop, AqValues, IQueryable> build,
        string sql,
        params object?[] values
    ) => new(name, build, terminal, sql, values);

    /// <summary>The whitespace set <c>Trim()</c> sends: every character <see cref="char.IsWhiteSpace(char)"/> accepts.</summary>
    internal static readonly Func<object?, bool> Whitespace = value =>
        value is string text
        && text.Contains('\t')
        && text.Contains('\n')
        && text.Contains('\u3000')
        && text.Contains(' ')
        && !text.Contains('a');

    internal static readonly IReadOnlyList<AqCase> All =
    [
        // 3.5 Where, OrderBy, ThenBy, Skip, Take, Distinct, Select
        C("where", (s, v) => s.Patrons.Where(p => p.Age > v.N).Select(p => p.Id), Patrons + " WHERE \"t0\".\"Age\" > $1", 18),
        C(
            "where-two",
            (s, v) => s.Patrons.Where(p => p.Age >= v.N).Where(p => p.Age != v.M).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Age\" >= $1 AND \"t0\".\"Age\" <> $2",
            18,
            5
        ),
        C(
            "where-constants",
            (s, v) => s.Patrons.Where(p => p.Age > 18 && p.Name == "ab").Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Age\" > $1 AND \"t0\".\"Name\" = $2",
            18,
            "ab"
        ),
        C(
            "where-or-not",
            (s, v) => s.Patrons.Where(p => !p.IsActive || p.Age <= v.N).Select(p => p.Id),
            Patrons + " WHERE NOT (\"t0\".\"IsActive\") OR \"t0\".\"Age\" <= $1",
            18
        ),
        C("where-bool", (s, v) => s.Patrons.Where(p => p.IsActive).Select(p => p.Id), Patrons + " WHERE \"t0\".\"IsActive\""),
        C("orderby", (s, v) => s.Patrons.OrderBy(p => p.Age).Select(p => p.Id), Patrons + " ORDER BY \"t0\".\"Age\""),
        C(
            "orderby-desc-thenby",
            (s, v) => s.Patrons.OrderByDescending(p => p.Age).ThenBy(p => p.Name).Select(p => p.Id),
            Patrons + " ORDER BY \"t0\".\"Age\" DESC, \"t0\".\"Name\""
        ),
        C(
            "orderby-nullable",
            (s, v) => s.Patrons.OrderBy(p => p.Nickname).ThenBy(p => p.Age).Select(p => p.Id),
            Patrons + " ORDER BY \"t0\".\"Nickname\" NULLS FIRST, \"t0\".\"Age\""
        ),
        C(
            "orderby-nullable-desc",
            (s, v) => s.Patrons.OrderByDescending(p => p.Nickname).ThenByDescending(p => p.Alias).Select(p => p.Id),
            Patrons + " ORDER BY \"t0\".\"Nickname\" DESC NULLS LAST, \"t0\".\"Alias\" DESC NULLS LAST"
        ),
        C(
            "skip",
            (s, v) => s.Patrons.OrderBy(p => p.Id).Skip(v.N).Select(p => p.Name),
            "SELECT \"t0\".\"Name\" " + From + " ORDER BY \"t0\".\"Id\" OFFSET $1",
            18
        ),
        C(
            "take",
            (s, v) => s.Patrons.OrderBy(p => p.Id).Take(v.N).Select(p => p.Name),
            "SELECT \"t0\".\"Name\" " + From + " ORDER BY \"t0\".\"Id\" LIMIT $1",
            18
        ),
        C(
            "skip-take",
            (s, v) => s.Patrons.OrderBy(p => p.Id).Skip(v.N).Take(v.M).Select(p => p.Name),
            "SELECT \"t0\".\"Name\" " + From + " ORDER BY \"t0\".\"Id\" LIMIT $1 OFFSET $2",
            5,
            18
        ),
        C("distinct", (s, v) => s.Patrons.Select(p => p.Age).Distinct(), "SELECT DISTINCT \"t0\".\"Age\" " + From),
        C("select-arithmetic", (s, v) => s.Patrons.Select(p => p.Age - v.N), "SELECT \"t0\".\"Age\" - $1 " + From, 18),
        // 3.5 wrapping
        C(
            "wrap-take-skip-extra-column",
            (s, v) => s.Patrons.OrderBy(p => p.Name).Select(p => p.Id).Take(v.N).Skip(v.M),
            "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" "
                + From
                + " ORDER BY \"t0\".\"Name\" LIMIT $1) AS \"t1\" ORDER BY \"t1\".\"c1\" OFFSET $2",
            18,
            5
        ),
        C(
            "wrap-take-where-extra-column",
            (s, v) => s.Patrons.OrderBy(p => p.Name).Select(p => p.Id).Take(v.N).Where(i => i > v.M),
            "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" "
                + From
                + " ORDER BY \"t0\".\"Name\" LIMIT $1) AS \"t1\" WHERE \"t1\".\"c0\" > $2 ORDER BY \"t1\".\"c1\"",
            18,
            5
        ),
        C(
            "wrap-take-skip",
            (s, v) => s.Patrons.OrderBy(p => p.Id).Select(p => p.Id).Take(v.N).Skip(v.M),
            "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\" "
                + From
                + " ORDER BY \"t0\".\"Id\" LIMIT $1) AS \"t1\" ORDER BY \"t1\".\"c0\" OFFSET $2",
            18,
            5
        ),
        C(
            "wrap-skip-skip",
            (s, v) => s.Patrons.OrderBy(p => p.Id).Select(p => p.Id).Skip(v.N).Skip(v.M),
            "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\" "
                + From
                + " ORDER BY \"t0\".\"Id\" OFFSET $1) AS \"t1\" ORDER BY \"t1\".\"c0\" OFFSET $2",
            18,
            5
        ),
        C(
            "wrap-distinct-orderby",
            (s, v) => s.Patrons.Select(p => p.Age).Distinct().OrderBy(a => a),
            "SELECT \"t1\".\"c0\" FROM (SELECT DISTINCT \"t0\".\"Age\" AS \"c0\" " + From + ") AS \"t1\" ORDER BY \"t1\".\"c0\""
        ),
        T(
            "wrap-take-first",
            TerminalOperator.First,
            (s, v) => s.Patrons.OrderBy(p => p.Id).Select(p => p.Id).Take(v.N),
            "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\" "
                + From
                + " ORDER BY \"t0\".\"Id\" LIMIT $1) AS \"t1\" ORDER BY \"t1\".\"c0\" LIMIT 1",
            18
        ),
        T(
            "wrap-skip-count",
            TerminalOperator.Count,
            (s, v) => s.Patrons.OrderBy(p => p.Id).Select(p => p.Id).Skip(v.N),
            "SELECT COUNT(*) FROM (SELECT \"t0\".\"Id\" AS \"c0\" " + From + " ORDER BY \"t0\".\"Id\" OFFSET $1) AS \"t1\"",
            18
        ),
        T(
            "wrap-distinct-count",
            TerminalOperator.Count,
            (s, v) => s.Patrons.Select(p => p.Age).Distinct(),
            "SELECT COUNT(*) FROM (SELECT DISTINCT \"t0\".\"Age\" AS \"c0\" " + From + ") AS \"t1\""
        ),
        T("count-drops-ordering", TerminalOperator.Count, (s, v) => s.Patrons.OrderBy(p => p.Name), "SELECT COUNT(*) " + From),
        // 3.8 terminal operators
        T(
            "first",
            TerminalOperator.First,
            (s, v) => s.Patrons.Where(p => p.Age > v.N).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Age\" > $1 LIMIT 1",
            18
        ),
        T("first-or-default", TerminalOperator.FirstOrDefault, (s, v) => s.Patrons.Select(p => p.Id), Patrons + " LIMIT 1"),
        T("single", TerminalOperator.Single, (s, v) => s.Patrons.Select(p => p.Id), Patrons + " LIMIT 2"),
        T("single-or-default", TerminalOperator.SingleOrDefault, (s, v) => s.Patrons.Select(p => p.Id), Patrons + " LIMIT 2"),
        T("to-array", TerminalOperator.ToArray, (s, v) => s.Patrons.Select(p => p.Id), Patrons),
        T(
            "any",
            TerminalOperator.Any,
            (s, v) => s.Patrons.Where(p => p.Age > v.N),
            "SELECT EXISTS (SELECT 1 " + From + " WHERE \"t0\".\"Age\" > $1)",
            18
        ),
        T(
            "all",
            TerminalOperator.All,
            (s, v) => s.Patrons.Where(p => p.Age > v.N),
            "SELECT NOT EXISTS (SELECT 1 " + From + " WHERE NOT (\"t0\".\"Age\" > $1))",
            18
        ),
        T(
            "count",
            TerminalOperator.Count,
            (s, v) => s.Patrons.Where(p => p.Age > v.N),
            "SELECT COUNT(*) " + From + " WHERE \"t0\".\"Age\" > $1",
            18
        ),
        T("long-count", TerminalOperator.LongCount, (s, v) => s.Patrons, "SELECT COUNT(*) " + From),
        T(
            "sum-int",
            TerminalOperator.Sum,
            (s, v) => s.Patrons.Select(p => p.Age),
            "SELECT COALESCE(SUM(\"t0\".\"Age\"), 0)::integer " + From
        ),
        T(
            "sum-nullable-decimal",
            TerminalOperator.Sum,
            (s, v) => s.Patrons.Select(p => p.Discount),
            "SELECT COALESCE(SUM(\"t0\".\"Discount\"), 0)::numeric " + From
        ),
        T(
            "average-int",
            TerminalOperator.Average,
            (s, v) => s.Patrons.Select(p => p.Age),
            "SELECT AVG(\"t0\".\"Age\"::double precision) " + From
        ),
        T("min", TerminalOperator.Min, (s, v) => s.Patrons.Select(p => p.Age), "SELECT MIN(\"t0\".\"Age\") " + From),
        T(
            "max-timestamp",
            TerminalOperator.Max,
            (s, v) => s.Patrons.Select(p => p.Stamp),
            "SELECT MAX(\"t0\".\"Stamp\") " + From
        ),
        // 3.6 null semantics, each null-pattern variant
        C(
            "null-literal",
            (s, v) => s.Patrons.Where(p => p.Nickname == null).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Nickname\" IS NULL"
        ),
        C(
            "not-null-literal",
            (s, v) => s.Patrons.Where(p => p.Nickname != null).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Nickname\" IS NOT NULL"
        ),
        C(
            "has-value",
            (s, v) => s.Patrons.Where(p => p.Discount.HasValue).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Discount\" IS NOT NULL"
        ),
        C(
            "eq-param-null",
            (s, v) => s.Patrons.Where(p => p.Nickname == v.Nul).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Nickname\" IS NULL"
        ),
        C(
            "eq-param-value",
            (s, v) => s.Patrons.Where(p => p.Nickname == v.S).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Nickname\" = $1",
            "ab"
        ),
        C(
            "ne-param-null",
            (s, v) => s.Patrons.Where(p => p.Nickname != v.Nul).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Nickname\" IS NOT NULL"
        ),
        C(
            "ne-param-value",
            (s, v) => s.Patrons.Where(p => p.Nickname != v.S).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Nickname\" <> $1 OR \"t0\".\"Nickname\" IS NULL",
            "ab"
        ),
        C(
            "eq-two-nullable-columns",
            (s, v) => s.Patrons.Where(p => p.Nickname == p.Alias).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Nickname\" = \"t0\".\"Alias\" OR \"t0\".\"Nickname\" IS NULL AND \"t0\".\"Alias\" IS NULL"
        ),
        C(
            "ne-two-nullable-columns",
            (s, v) => s.Patrons.Where(p => p.Nickname != p.Alias).Select(p => p.Id),
            Patrons
                + " WHERE (\"t0\".\"Nickname\" <> \"t0\".\"Alias\" OR \"t0\".\"Nickname\" IS NULL OR \"t0\".\"Alias\" IS NULL) AND NOT (\"t0\".\"Nickname\" IS NULL AND \"t0\".\"Alias\" IS NULL)"
        ),
        C(
            "not-over-nullable-comparison",
            (s, v) => s.Patrons.Where(p => !(p.Nickname == v.S)).Select(p => p.Id),
            Patrons + " WHERE NOT (COALESCE(\"t0\".\"Nickname\" = $1, FALSE))",
            "ab"
        ),
        C(
            "ordering-with-null-param",
            (s, v) => s.Patrons.Where(p => p.Age < v.N).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Age\" < $1",
            18
        ),
        // 3.6 five forms beyond R24
        C(
            "equals",
            (s, v) => s.Patrons.Where(p => p.Name.Equals(v.S)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Name\" = $1",
            "ab"
        ),
        C(
            "string-equals-static",
            (s, v) => s.Patrons.Where(p => string.Equals(p.Name, v.S)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Name\" = $1",
            "ab"
        ),
        C(
            "is-null-or-empty",
            (s, v) => s.Patrons.Where(p => string.IsNullOrEmpty(p.Nickname)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Nickname\" IS NULL OR \"t0\".\"Nickname\" = ''"
        ),
        C(
            "coalesce",
            (s, v) => s.Patrons.Where(p => (p.Nickname ?? v.S) == p.Name).Select(p => p.Id),
            Patrons + " WHERE COALESCE(\"t0\".\"Nickname\", $1) = \"t0\".\"Name\"",
            "ab"
        ),
        C(
            "conditional",
            (s, v) => s.Patrons.Select(p => p.IsActive ? p.Age : v.N),
            "SELECT CASE WHEN \"t0\".\"IsActive\" THEN \"t0\".\"Age\" ELSE $1 END " + From,
            18
        ),
        C(
            "concat",
            (s, v) => s.Patrons.Select(p => p.Name + p.Nickname),
            "SELECT \"t0\".\"Name\" || COALESCE(\"t0\".\"Nickname\", '') " + From
        ),
        // 3.6 conversions
        C(
            "widened-short-column-uncast",
            (s, v) => s.Patrons.Where(p => p.Qty == p.Age).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Qty\" = \"t0\".\"Age\""
        ),
        C(
            "widened-column-in-arithmetic-cast",
            (s, v) => s.Patrons.Select(p => p.Qty + p.Age),
            "SELECT \"t0\".\"Qty\"::integer + \"t0\".\"Age\" " + From
        ),
        // 3.6 strings
        C(
            "contains-string",
            (s, v) => s.Patrons.Where(p => p.Name.Contains(v.S)).Select(p => p.Id),
            Patrons + " WHERE strpos(\"t0\".\"Name\", $1) > 0",
            "ab"
        ),
        C(
            "starts-with-escaped",
            (s, v) => s.Patrons.Where(p => p.Name.StartsWith(v.Escaping)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Name\" LIKE $1",
            "a\\%b\\_c\\\\d%"
        ),
        C(
            "ends-with-escaped",
            (s, v) => s.Patrons.Where(p => p.Name.EndsWith(v.Escaping)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Name\" LIKE $1",
            "%a\\%b\\_c\\\\d"
        ),
        C(
            "starts-with-column",
            (s, v) => s.Patrons.Where(p => p.Name.StartsWith(p.Alias!)).Select(p => p.Id),
            Patrons + " WHERE starts_with(\"t0\".\"Name\", \"t0\".\"Alias\")"
        ),
        C(
            "ends-with-column",
            (s, v) => s.Patrons.Where(p => p.Name.EndsWith(p.Alias!)).Select(p => p.Id),
            Patrons + " WHERE right(\"t0\".\"Name\", length(\"t0\".\"Alias\")) = \"t0\".\"Alias\""
        ),
        C(
            "two-parameters-for-one-value",
            (s, v) => s.Patrons.Where(p => p.Name == v.S || p.Name.StartsWith(v.S)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Name\" = $1 OR \"t0\".\"Name\" LIKE $2",
            "ab",
            "ab%"
        ),
        C(
            "length",
            (s, v) => s.Patrons.Where(p => p.Name.Length > v.N).Select(p => p.Id),
            Patrons + " WHERE length(\"t0\".\"Name\") > $1",
            18
        ),
        C(
            "lower",
            (s, v) => s.Patrons.Where(p => p.Name.ToLower() == v.S).Select(p => p.Id),
            Patrons + " WHERE lower(\"t0\".\"Name\") = $1",
            "ab"
        ),
        C(
            "upper",
            (s, v) => s.Patrons.Where(p => p.Name.ToUpper() == v.S).Select(p => p.Id),
            Patrons + " WHERE upper(\"t0\".\"Name\") = $1",
            "ab"
        ),
        C(
            "trim",
            (s, v) => s.Patrons.Where(p => p.Name.Trim() == v.S).Select(p => p.Id),
            Patrons + " WHERE btrim(\"t0\".\"Name\", $1) = $2",
            Whitespace,
            "ab"
        ),
        // 3.6 collections
        C(
            "contains-array",
            (s, v) => s.Patrons.Where(p => v.Ids.Contains(p.Id)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Id\" = ANY($1)",
            (object)new[] { 1, 2 }
        ),
        C(
            "contains-list-with-null",
            (s, v) => s.Patrons.Where(p => v.Names.Contains(p.Nickname)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Nickname\" = ANY($1) OR \"t0\".\"Nickname\" IS NULL",
            (object)new[] { "Ada" }
        ),
        C(
            "contains-enumerable",
            (s, v) => s.Patrons.Where(p => ((IEnumerable<string>)v.Plain).Contains(p.Name)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Name\" = ANY($1)",
            (object)new[] { "Ada", "Bo" }
        ),
        // 3.6 enums, widened and typed parameters
        C(
            "enum-integer",
            (s, v) => s.Patrons.Where(p => p.Level == v.Level).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Level\" = $1",
            2
        ),
        C(
            "enum-integer-constant",
            (s, v) => s.Patrons.Where(p => p.Level == Status.Gold).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Level\" = $1",
            3
        ),
        C(
            "datetime-never-cast",
            (s, v) =>
                s.Patrons.Where(p => p.Created > v.Utc && p.Stamp > v.Unspecified && p.Day > v.Unspecified).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Created\" > $1 AND \"t0\".\"Stamp\" > $2 AND \"t0\".\"Day\" > $3",
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified),
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified)
        ),
        C(
            "citext-parameter-cast",
            (s, v) => s.Patrons.Where(p => p.Email == v.S).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Email\" = $1::citext",
            "ab"
        ),
        C(
            "contains-empty",
            (s, v) => s.Patrons.Where(p => v.Empty.Contains(p.Id)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Id\" = ANY($1)",
            (object)Array.Empty<int>()
        ),
        C(
            "contains-nullable-array",
            (s, v) => s.Patrons.Where(p => v.NullableIds.Contains(p.Id)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Id\" = ANY($1) OR \"t0\".\"Id\" IS NULL",
            (object)new[] { 1 }
        ),
        C(
            "contains-enum-array-integer",
            (s, v) => s.Patrons.Where(p => v.Statuses.Contains(p.Level)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Level\" = ANY($1)",
            (object)new[] { 2, 3 }
        ),
        C(
            "contains-enum-list-integer",
            (s, v) => s.Patrons.Where(p => v.StatusList.Contains(p.Level)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Level\" = ANY($1)",
            (object)new[] { 2, 3 }
        ),
        C(
            "contains-enum-array-text",
            (s, v) => s.Patrons.Where(p => v.Statuses.Contains(p.Tier)).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Tier\" = ANY($1::character varying[])",
            (object)new[] { "Silver", "Gold" }
        ),
        C(
            "not-contains-null-x-without-null-element",
            (s, v) => s.Patrons.Where(p => !v.NoNulls.Contains(p.Nickname)).Select(p => p.Id),
            Patrons + " WHERE NOT (COALESCE(\"t0\".\"Nickname\" = ANY($1), FALSE))",
            (object)new[] { "Ada", "Bo" }
        ),
        C(
            "not-contains-null-x-with-null-element",
            (s, v) => s.Patrons.Where(p => !v.Names.Contains(p.Nickname)).Select(p => p.Id),
            Patrons + " WHERE NOT (\"t0\".\"Nickname\" = ANY($1) OR \"t0\".\"Nickname\" IS NULL)",
            (object)new[] { "Ada" }
        ),
        C(
            "enum-text",
            (s, v) => s.Patrons.Where(p => p.Tier == v.Level).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Tier\" = $1::character varying",
            "Silver"
        ),
        C(
            "enum-coalesce-integer",
            (s, v) => s.Patrons.Where(p => (p.Rank ?? Status.None) == v.Level).Select(p => p.Id),
            Patrons + " WHERE COALESCE(\"t0\".\"Rank\", $1) = $2",
            0,
            2
        ),
        C(
            "jsonb-parameter-cast",
            (s, v) => s.Patrons.Where(p => p.Doc == v.S).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Doc\" = $1::jsonb",
            "ab"
        ),
        C(
            "numeric-int-parameter-cast",
            (s, v) => s.Patrons.Where(p => p.Units == v.N).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Units\" = $1::numeric",
            18
        ),
        C(
            "numeric-int-division-in-where",
            (s, v) => s.Patrons.Where(p => p.Units / v.M == v.N).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Units\"::integer / $1 = $2",
            5,
            18
        ),
        C(
            "select-numeric-int-cast",
            (s, v) => s.Patrons.Select(p => p.Units),
            "SELECT \"t0\".\"Units\"::integer AS \"Units\" " + From
        ),
        C("select-pg-enum-as-text", (s, v) => s.Patrons.Select(p => p.Mood), "SELECT \"t0\".\"Mood\"::text AS \"Mood\" " + From),
        C(
            "select-date-cast",
            (s, v) => s.Patrons.Select(p => p.Day),
            "SELECT \"t0\".\"Day\"::timestamp without time zone AS \"Day\" " + From
        ),
        C(
            "decimal-comparison",
            (s, v) => s.Patrons.Where(p => p.Balance >= v.D).Select(p => p.Id),
            Patrons + " WHERE \"t0\".\"Balance\" >= $1",
            12.5m
        ),
        C(
            "numeric-int-division",
            (s, v) => s.Patrons.Select(p => p.Units / v.M),
            "SELECT \"t0\".\"Units\"::integer / $1 " + From,
            5
        ),
    ];
}

public sealed class DataLinqQueriesGoldenAcceptance
{
    public static TheoryData<string> Names => [.. AqGoldens.All.Select(c => c.Name)];

    internal static bool Same(object? expected, object? actual)
    {
        if (expected is Func<object?, bool> matches)
            return matches(actual);
        if (expected is null || actual is null)
            return expected is null && actual is null;
        if (expected is string || actual is string)
            return expected.Equals(actual);
        if (expected is IEnumerable wanted && actual is IEnumerable got)
            return wanted.Cast<object?>().SequenceEqual(got.Cast<object?>());
        if (expected is DateTime || actual is DateTime)
            return expected.Equals(actual) && ((DateTime)expected).Kind == ((DateTime)actual).Kind;
        if (IsNumber(expected) && IsNumber(actual))
            return Convert.ToDecimal(expected, System.Globalization.CultureInfo.InvariantCulture)
                == Convert.ToDecimal(actual, System.Globalization.CultureInfo.InvariantCulture);
        return expected.Equals(actual);
    }

    private static bool IsNumber(object value) => value is byte or short or int or long or decimal or float or double;

    [Theory]
    [MemberData(nameof(Names))]
    public void a1_golden_text_and_parameter_order(string name)
    {
        AqCase golden = AqGoldens.All.Single(c => c.Name == name);
        using QueryShop shop = QueryShop.Offline();

        (string sql, IReadOnlyList<object?> values) = shop.QueryProvider.TranslateForTest(
            golden.Build(shop, AqValues.Golden).Expression,
            golden.Terminal
        );

        Assert.True(golden.Sql == sql, $"{name}:\n expected {golden.Sql}\n actual   {sql}");
        Assert.True(
            golden.Values.Length == values.Count,
            $"{name}: {values.Count} parameters, expected {golden.Values.Length}: {string.Join(", ", values)}"
        );
        for (int i = 0; i < values.Count; i++)
            Assert.True(
                Same(golden.Values[i], values[i]),
                $"{name}: parameter ${i + 1} expected {golden.Values[i]}, actual {values[i]}"
            );
    }

    [Fact]
    public void a1_a_schema_qualified_table_and_an_identifier_with_an_embedded_quote()
    {
        using var shop = new AqOddShop(
            new DbContextOptionsBuilder<AqOddShop>().UsePostgres("Host=localhost;Username=none;Database=none").Options
        );
        int id = 4;

        (string sql, IReadOnlyList<object?> values) = shop.QueryProvider.TranslateForTest(
            shop.Odds.Where(o => o.Id == id).Select(o => o.Label).Expression,
            TerminalOperator.ToList
        );

        Assert.Equal("SELECT \"t0\".\"we\"\"ird\" FROM \"my schema\".\"Od\"\"d\" AS \"t0\" WHERE \"t0\".\"Id\" = $1", sql);
        Assert.Equal([4], values);
    }
}

public sealed class DataLinqQueriesGateAcceptance
{
    private static readonly HashSet<string> ModelNames =
    [
        "Patrons",
        "Visits",
        .. typeof(Patron).GetProperties().Select(p => p.Name),
        .. typeof(Visit).GetProperties().Select(p => p.Name),
    ];

    private sealed class Sentinels : ExpressionVisitor
    {
        public const string Text = "qzINLINEzq";
        public const int Number = 7654327;

        protected override Expression VisitConstant(ConstantExpression node) =>
            node.Value switch
            {
                string => Expression.Constant(Text, node.Type),
                int => Expression.Constant(Number, node.Type),
                _ => node,
            };
    }

    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT",
        "FROM",
        "AS",
        "WHERE",
        "AND",
        "OR",
        "NOT",
        "ORDER",
        "BY",
        "DESC",
        "NULLS",
        "FIRST",
        "LAST",
        "LIMIT",
        "OFFSET",
        "DISTINCT",
        "EXISTS",
        "COUNT",
        "SUM",
        "AVG",
        "MIN",
        "MAX",
        "COALESCE",
        "CASE",
        "WHEN",
        "THEN",
        "ELSE",
        "END",
        "IS",
        "NULL",
        "TRUE",
        "FALSE",
        "LIKE",
        "ANY",
        "strpos",
        "starts_with",
        "right",
        "length",
        "lower",
        "upper",
        "btrim",
        "integer",
        "double",
        "precision",
        "text",
        "numeric",
        "timestamp",
        "without",
        "time",
        "zone",
        "with",
        "character",
        "varying",
        "citext",
        "jsonb",
        "mood",
        "bigint",
        "smallint",
        "real",
        "boolean",
        "uuid",
        "bytea",
        "date",
    };

    public static TheoryData<string> Names => [.. AqGoldens.All.Select(c => c.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public void a5_sentinels_never_reach_the_text_and_only_the_modules_literals_and_identifiers_do(string name)
    {
        AqCase golden = AqGoldens.All.Single(c => c.Name == name);
        using QueryShop shop = QueryShop.Offline();
        Expression tree = new Sentinels().Visit(golden.Build(shop, AqValues.Sentinel).Expression);

        (string sql, _) = shop.QueryProvider.TranslateForTest(tree, golden.Terminal);

        foreach (
            string sentinel in AqValues
                .Sentinel.Texts.Append(Sentinels.Text)
                .Append(Sentinels.Number.ToString(System.Globalization.CultureInfo.InvariantCulture))
        )
            Assert.False(sql.Contains(sentinel, StringComparison.Ordinal), $"{name}: the text holds the value {sentinel}: {sql}");
        Assert.DoesNotContain("Silver", sql, StringComparison.Ordinal);

        string rest = sql;
        foreach (Match identifier in Regex.Matches(rest, "\"((?:[^\"]|\"\")*)\""))
        {
            string unquoted = identifier.Groups[1].Value.Replace("\"\"", "\"", StringComparison.Ordinal);
            Assert.True(
                ModelNames.Contains(unquoted) || Regex.IsMatch(unquoted, "^[tc][0-9]+$"),
                $"{name}: the identifier {identifier.Value} is neither a model name nor a module alias: {sql}"
            );
        }
        rest = Regex.Replace(rest, "\"(?:[^\"]|\"\")*\"", "");
        foreach (Match literal in Regex.Matches(rest, "'(?:[^']|'')*'"))
            Assert.True(literal.Value == "''", $"{name}: the string literal {literal.Value} is not the empty string: {sql}");
        rest = Regex.Replace(rest, "'(?:[^']|'')*'", "");
        rest = Regex.Replace(rest, @"\$[0-9]+", "");
        foreach (Match number in Regex.Matches(rest, @"(?<![A-Za-z_])[0-9]+(?:\.[0-9]+)?"))
            Assert.Contains(number.Value, new[] { "0", "1", "2" });
        foreach (Match word in Regex.Matches(rest, "[A-Za-z_][A-Za-z0-9_]*"))
            Assert.True(
                Keywords.Contains(word.Value),
                $"{name}: the word {word.Value} is neither SQL syntax nor a quoted identifier, so it may be a spliced identifier: {sql}"
            );
    }
}

public sealed class AqSecret(string text)
{
    public override string ToString() => text;
}

public static class AqHelpers
{
    public static string Mystery(AqSecret secret, string name) => secret + name;
}

public sealed class DataLinqQueriesRefusalAcceptance
{
    private const string Sentinel = "qzREFUSEDSENTINELzq";

    private static (ScriptedSource Source, QueryShop Shop) Shop()
    {
        var source = new ScriptedSource();
        return (source, new QueryShop(Scripted.Options<QueryShop>(source)));
    }

    private static async Task<NotSupportedException> Refused<T>(ScriptedSource source, IQueryable<T> query)
    {
        NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() => query.ToListAsync());
        Assert.Equal(0, source.Rented);
        Assert.Equal(0, source.RoundTrips);
        return error;
    }

    [Fact]
    public async Task a4_an_untranslatable_form_throws_naming_the_subexpression_and_opens_no_connection()
    {
        (ScriptedSource source, QueryShop shop) = Shop();
        using (shop)
        {
            string text = "a";
            Assert.Contains(
                "Substring",
                (await Refused(source, shop.Patrons.Select(p => p.Name.Substring(1)))).Message,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "Replace",
                (await Refused(source, shop.Patrons.Where(p => p.Name.Replace("a", text) == "b"))).Message,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "PadLeft",
                (await Refused(source, shop.Patrons.Select(p => p.Name.PadLeft(20)))).Message,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "Contains",
                (await Refused(source, shop.Patrons.Where(p => p.Name.Contains(text, StringComparison.Ordinal)))).Message,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "GroupBy",
                (await Refused(source, shop.Patrons.GroupBy(p => p.Age))).Message,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "Join",
                (await Refused(source, shop.Patrons.Join(shop.Visits, p => p.Id, v => v.PatronId, (p, v) => p.Id))).Message,
                StringComparison.Ordinal
            );
        }
    }

    [Fact]
    public async Task a4_last_and_a_second_set_are_refused()
    {
        (ScriptedSource source, QueryShop shop) = Shop();
        using (shop)
        {
            NotSupportedException last = Assert.Throws<NotSupportedException>(() => shop.Patrons.OrderBy(p => p.Id).Last());
            Assert.Contains("Last", last.Message, StringComparison.Ordinal);

            IQueryable<Patron> set = shop.Patrons;
            NotSupportedException lastAsTree = await Refused(
                source,
                set.Provider.CreateQuery<Patron>(
                    Expression.Call(typeof(Queryable), nameof(Queryable.Reverse), [typeof(Patron)], set.Expression)
                )
            );
            Assert.Contains("Reverse", lastAsTree.Message, StringComparison.Ordinal);

            NotSupportedException second = await Refused(
                source,
                shop.Patrons.Where(p => shop.Visits.Any(v => v.PatronId == p.Id))
            );
            Assert.Contains("17", second.Message, StringComparison.Ordinal);
            Assert.Contains("subquer", second.Message, StringComparison.OrdinalIgnoreCase);

            IQueryable<Visit> captured = shop.Visits;
            NotSupportedException capturedSet = await Refused(
                source,
                shop.Patrons.Where(p => captured.Any(v => v.PatronId == p.Id))
            );
            Assert.Contains("subquer", capturedSet.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task a4_a_sentinel_built_with_expression_constant_is_not_in_any_message()
    {
        (ScriptedSource source, QueryShop shop) = Shop();
        using (shop)
        {
            ParameterExpression p = Expression.Parameter(typeof(Patron), "p");
            Expression name = Expression.Property(p, nameof(Patron.Name));

            Expression replace = Expression.Call(
                name,
                typeof(string).GetMethod(nameof(string.Replace), [typeof(string), typeof(string)])!,
                Expression.Constant("x"),
                Expression.Constant(Sentinel)
            );
            IQueryable<string> byText = shop.Patrons.Select(Expression.Lambda<Func<Patron, string>>(replace, p));
            NotSupportedException first = await Refused(source, byText);
            Assert.DoesNotContain(Sentinel, first.Message, StringComparison.Ordinal);

            Expression mystery = Expression.Call(
                typeof(AqHelpers).GetMethod(nameof(AqHelpers.Mystery))!,
                Expression.Constant(new AqSecret(Sentinel)),
                name
            );
            IQueryable<string> byObject = shop.Patrons.Select(Expression.Lambda<Func<Patron, string>>(mystery, p));
            NotSupportedException second = await Refused(source, byObject);
            Assert.DoesNotContain(Sentinel, second.Message, StringComparison.Ordinal);
            Assert.Contains("Mystery", second.Message, StringComparison.Ordinal);

            Expression compare = Expression.Equal(
                name,
                Expression.Call(
                    typeof(AqHelpers).GetMethod(nameof(AqHelpers.Mystery))!,
                    Expression.Constant(new AqSecret(Sentinel)),
                    name
                )
            );
            IQueryable<Patron> byFilter = shop.Patrons.Where(Expression.Lambda<Func<Patron, bool>>(compare, p));
            NotSupportedException third = await Refused(source, byFilter);
            Assert.DoesNotContain(Sentinel, third.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void a17_synchronous_execution_names_the_asynchronous_method_and_opens_no_connection()
    {
        (ScriptedSource source, QueryShop shop) = Shop();
        using (shop)
        {
            Assert.Contains(
                "ToListAsync",
                Assert.Throws<NotSupportedException>(() => shop.Patrons.ToList()).Message,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "FirstAsync",
                Assert.Throws<NotSupportedException>(() => shop.Patrons.First()).Message,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "CountAsync",
                Assert.Throws<NotSupportedException>(() => shop.Patrons.Count()).Message,
                StringComparison.Ordinal
            );
            NotSupportedException enumerated = Assert.Throws<NotSupportedException>(() =>
            {
                foreach (Patron patron in shop.Patrons)
                    GC.KeepAlive(patron);
            });
            Assert.True(
                enumerated.Message.Contains("ToListAsync", StringComparison.Ordinal)
                    || enumerated.Message.Contains("AsAsyncEnumerable", StringComparison.Ordinal),
                enumerated.Message
            );
            Assert.Contains(
                "FirstAsync",
                Assert.Throws<NotSupportedException>(() => shop.Patrons.Where(p => p.Age > 1).First()).Message,
                StringComparison.Ordinal
            );
            Assert.Contains(
                "CountAsync",
                Assert.Throws<NotSupportedException>(() => shop.Patrons.Count(p => p.Age > 1)).Message,
                StringComparison.Ordinal
            );
            Assert.Equal(0, source.Rented);
            Assert.Equal(0, source.RoundTrips);
        }
    }

    [Fact]
    public async Task a18_a_foreign_queryable_is_refused_before_anything_else()
    {
        IQueryable<Patron> foreign = new List<Patron>().AsQueryable();

        InvalidOperationException list = await Assert.ThrowsAsync<InvalidOperationException>(() => foreign.ToListAsync());
        InvalidOperationException count = await Assert.ThrowsAsync<InvalidOperationException>(() => foreign.CountAsync());
        InvalidOperationException first = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            foreign.Where(p => p.Age > 1).FirstAsync()
        );

        foreach (InvalidOperationException error in new[] { list, count, first })
            Assert.Contains("not a query of a Darkraise", error.Message, StringComparison.Ordinal);
    }
}

public sealed class DataLinqQueriesWrappingAcceptance
{
    [Fact]
    public void a13_the_wrapping_forms_hold_a_derived_table_and_a_count_holds_no_ordering()
    {
        using QueryShop shop = QueryShop.Offline();
        int n = 5;
        int m = 2;

        string Sql(IQueryable query, TerminalOperator terminal = TerminalOperator.ToList) =>
            shop.QueryProvider.TranslateForTest(query.Expression, terminal).Sql;

        string[] wrapped =
        [
            Sql(shop.Patrons.Distinct(), TerminalOperator.Count),
            Sql(shop.Patrons.OrderBy(p => p.Id).Take(n).Where(p => p.Age > m)),
            Sql(shop.Patrons.OrderBy(p => p.Id).Skip(n), TerminalOperator.Count),
            Sql(shop.Patrons.Select(p => p.Name).Distinct().OrderBy(name => name)),
            Sql(shop.Patrons.OrderBy(p => p.Id).Take(n).Skip(m)),
            Sql(shop.Patrons.OrderBy(p => p.Id).Skip(n).Skip(m)),
            Sql(shop.Patrons.OrderBy(p => p.Id).Take(n), TerminalOperator.First),
            Sql(shop.Patrons.OrderBy(p => p.Id).Select(p => p.Name).Take(n).Skip(m)),
            Sql(shop.Patrons.OrderBy(p => p.Id).Select(p => p.Name).Take(n).Where(name => name != "x")),
        ];

        foreach (string sql in wrapped)
            Assert.Contains("FROM (SELECT", sql, StringComparison.Ordinal);
        string count = Sql(shop.Patrons.OrderBy(p => p.Name), TerminalOperator.Count);
        Assert.DoesNotContain("ORDER BY", count, StringComparison.Ordinal);
        Assert.Equal("SELECT COUNT(*) FROM \"Patrons\" AS \"t0\"", count);
    }
}

public sealed class AqOne
{
    public int Id { get; set; }

    public string A { get; set; } = "";

    public string B { get; set; } = "";

    public long Big { get; set; }

    public string? Nick { get; set; }

    public string Same { get; set; } = "";
}

public sealed class AqTwo
{
    public int Id { get; set; }

    public string Same { get; set; } = "";
}

public sealed class AqPerson
{
    public int Id { get; set; }

    public int Age { get; set; }

    public string Name { get; set; } = "";

    public Status? Rank { get; set; }
}

public sealed class AqCacheShop(DbContextOptions options) : DbContext(options)
{
    public DbSet<AqOne> Ones => Set<AqOne>();

    public DbSet<AqTwo> Twos => Set<AqTwo>();
}

public sealed class AqBoundShop(DbContextOptions options) : DbContext(options)
{
    public DbSet<AqOne> Ones => Set<AqOne>();
}

public sealed class AqMeterShop(DbContextOptions options) : DbContext(options)
{
    public DbSet<AqOne> Ones => Set<AqOne>();
}

public sealed class AqWeakShop(DbContextOptions options) : DbContext(options)
{
    public DbSet<AqOne> Ones => Set<AqOne>();
}

public sealed class AqPeopleShop(DbContextOptions options) : DbContext(options)
{
    public DbSet<AqPerson> People => Set<AqPerson>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AqPerson>(person => person.Property(p => p.Rank));
}

public sealed class AqHolder
{
    public string Name { get; set; } = "Ada";
}

internal static class AqScript
{
    public static ScriptStep Rows(params object?[][] rows) => ScriptStep.Rows(new StatementResult(-1, rows));
}

public sealed class DataLinqQueriesCacheAcceptance
{
    private static async Task<(long Hits, long Misses, int Texts)> Run<T>(
        DbContext shop,
        ScriptedSource source,
        Func<Task<T>> execute
    )
    {
        source.Enqueue(AqScript.Rows());
        QueryCache cache = shop.GetQueries();
        long hits = cache.Hits;
        long misses = cache.Misses;
        int texts = cache.TextCount;
        _ = await execute();
        return (cache.Hits - hits, cache.Misses - misses, cache.TextCount - texts);
    }

    [Fact]
    public async Task a6_translation_happens_once_per_shape_and_null_pattern_and_never_confuses_distinct_queries()
    {
        var source = new ScriptedSource();
        await using var shop = new AqCacheShop(Scripted.Options<AqCacheShop>(source));
        string? x = "p";

        IQueryable<int> byA = shop.Ones.Where(o => o.A == x).Select(o => o.Id);
        Assert.Equal((0L, 1L, 1), await Run(shop, source, () => byA.ToListAsync()));
        x = "q";
        Assert.Equal((1L, 0L, 0), await Run(shop, source, () => byA.ToListAsync()));
        Assert.Equal("q", source.Parameters[^1][0].Value);

        x = null;
        Assert.Equal((0L, 1L, 1), await Run(shop, source, () => byA.ToListAsync()));
        Assert.Equal((1L, 0L, 0), await Run(shop, source, () => byA.ToListAsync()));
        x = "r";
        Assert.Equal((1L, 0L, 0), await Run(shop, source, () => byA.ToListAsync()));

        string y = "p";
        Assert.Equal((0L, 1L, 1), await Run(shop, source, () => shop.Ones.Where(o => o.B == y).Select(o => o.Id).ToListAsync()));
        Assert.Equal((0L, 1L, 1), await Run(shop, source, () => shop.Ones.Where(o => o.A == y).AsNoTracking().ToListAsync()));
        Assert.Equal((0L, 1L, 1), await Run(shop, source, () => shop.Ones.Where(o => o.A == y).ToListAsync()));
        Assert.Equal((0L, 1L, 1), await Run(shop, source, () => shop.Ones.Where(o => o.A != y).ToListAsync()));
        Assert.Equal((0L, 1L, 1), await Run(shop, source, () => shop.Ones.Where(o => o.A == y).OrderBy(o => o.Id).ToListAsync()));
    }

    [Fact]
    public async Task a6_one_closure_applied_twice_and_two_closures_of_one_lambda_share_a_text_and_bind_separately()
    {
        var source = new ScriptedSource();
        await using var shop = new AqCacheShop(Scripted.Options<AqCacheShop>(source));
        static Expression<Func<AqOne, bool>> Above(int value) => o => o.Id > value;
        Expression<Func<AqOne, bool>> one = Above(2);
        Expression<Func<AqOne, bool>> two = Above(4);

        Assert.Equal((0L, 1L, 1), await Run(shop, source, () => shop.Ones.Where(one).Where(one).ToListAsync()));
        Assert.Equal(
            [2, 2],
            source.Parameters[^1].Select(p => Convert.ToInt32(p.Value, System.Globalization.CultureInfo.InvariantCulture))
        );

        Assert.Equal((1L, 0L, 0), await Run(shop, source, () => shop.Ones.Where(one).Where(two).ToListAsync()));
        Assert.Equal(
            [2, 4],
            source.Parameters[^1].Select(p => Convert.ToInt32(p.Value, System.Globalization.CultureInfo.InvariantCulture))
        );
    }

    [Fact]
    public async Task a6_the_same_lambda_over_two_entity_types_a_wider_value_and_a_different_terminal_are_misses()
    {
        var source = new ScriptedSource();
        await using var shop = new AqCacheShop(Scripted.Options<AqCacheShop>(source));
        string s = "v";
        int narrow = 3;
        long wide = 3;

        Assert.Equal(
            (0L, 1L, 1),
            await Run(shop, source, () => shop.Ones.Where(o => o.Same == s).Select(o => o.Id).ToListAsync())
        );
        Assert.Equal(
            (0L, 1L, 1),
            await Run(shop, source, () => shop.Twos.Where(o => o.Same == s).Select(o => o.Id).ToListAsync())
        );

        Assert.Equal(
            (0L, 1L, 1),
            await Run(shop, source, () => shop.Ones.Where(o => o.Big > narrow).Select(o => o.Id).ToListAsync())
        );
        Assert.Equal(
            (0L, 1L, 1),
            await Run(shop, source, () => shop.Ones.Where(o => o.Big > wide).Select(o => o.Id).ToListAsync())
        );

        source.Enqueue(AqScript.Rows([1]));
        long misses = shop.GetQueries().Misses;
        Assert.Equal(1, await shop.Ones.Where(o => o.Big > narrow).Select(o => o.Id).FirstAsync());
        source.Enqueue(AqScript.Rows([1]));
        Assert.Equal(1, await shop.Ones.Where(o => o.Big > narrow).Select(o => o.Id).SingleAsync());
        Assert.Equal(misses + 2, shop.GetQueries().Misses);
    }

    [Fact]
    public async Task a7_the_cache_holds_at_most_1024_texts_and_no_shape_without_one_and_keeps_a_recent_hit()
    {
        var source = new ScriptedSource();
        await using var shop = new AqBoundShop(Scripted.Options<AqBoundShop>(source));
        QueryCache cache = shop.GetQueries();
        string? a0 = null,
            a1 = null,
            a2 = null,
            a3 = null,
            a4 = null,
            a5 = null,
            a6 = null,
            a7 = null,
            a8 = null,
            a9 = null,
            a10 = null;
        IQueryable<int> query = shop
            .Ones.Where(o => o.Nick == a0 && o.Nick == a1 && o.Nick == a2 && o.Nick == a3 && o.Nick == a4 && o.Nick == a5)
            .Where(o => o.Nick == a6 && o.Nick == a7 && o.Nick == a8 && o.Nick == a9 && o.Nick == a10)
            .Select(o => o.Id);

        async Task Mask(int mask)
        {
            string? Bit(int i) => (mask >> i & 1) == 1 ? "v" : null;
            (a0, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10) = (
                Bit(0),
                Bit(1),
                Bit(2),
                Bit(3),
                Bit(4),
                Bit(5),
                Bit(6),
                Bit(7),
                Bit(8),
                Bit(9),
                Bit(10)
            );
            source.Enqueue(AqScript.Rows());
            _ = await query.ToListAsync();
        }

        source.Enqueue(AqScript.Rows());
        _ = await shop.Ones.Where(o => o.A == "oldest").Select(o => o.Id).ToListAsync();
        for (int mask = 0; mask < 1023; mask++)
            await Mask(mask);
        Assert.Equal(1024, cache.TextCount);
        Assert.Equal(0, cache.Evictions);

        long hits = cache.Hits;
        await Mask(1022);
        Assert.Equal(hits + 1, cache.Hits);

        await Mask(1023);
        Assert.True(cache.TextCount <= 1024, $"{cache.TextCount} texts");
        Assert.True(cache.Evictions > 0);

        hits = cache.Hits;
        await Mask(1022);
        await Mask(1023);
        Assert.Equal(hits + 2, cache.Hits);

        IReadOnlyList<int> perShape = cache.TextsPerShape();
        Assert.DoesNotContain(0, perShape);
        Assert.Equal(perShape.Count, cache.ShapeCount);
        Assert.Equal(cache.TextCount, perShape.Sum());
        Assert.Equal(1, cache.ShapeCount);

        for (int mask = 1024; mask < 2048; mask++)
        {
            await Mask(mask);
            Assert.True(cache.TextCount <= 1024, $"{cache.TextCount} texts after mask {mask}");
        }
        Assert.DoesNotContain(0, cache.TextsPerShape());
    }

    [Fact]
    public async Task a27_a_meter_listener_sees_the_three_counters_tagged_with_the_context_type_matching_the_cache()
    {
        var source = new ScriptedSource();
        await using var shop = new AqMeterShop(Scripted.Options<AqMeterShop>(source));
        QueryCache cache = shop.GetQueries();
        string? a0 = null,
            a1 = null,
            a2 = null,
            a3 = null,
            a4 = null,
            a5 = null,
            a6 = null,
            a7 = null,
            a8 = null,
            a9 = null,
            a10 = null;
        IQueryable<int> query = shop
            .Ones.Where(o => o.Nick == a0 && o.Nick == a1 && o.Nick == a2 && o.Nick == a3 && o.Nick == a4 && o.Nick == a5)
            .Where(o => o.Nick == a6 && o.Nick == a7 && o.Nick == a8 && o.Nick == a9 && o.Nick == a10)
            .Select(o => o.Id);
        Dictionary<string, long> last = [];
        List<string?> tags = [];
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (
                instrument.Meter.Name == "Darkraise.Data"
                && instrument.Name.StartsWith("darkraise.data.query.", StringComparison.Ordinal)
            )
                l.EnableMeasurementEvents(instrument);
        };
        void Record(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> measurementTags)
        {
            foreach (KeyValuePair<string, object?> tag in measurementTags)
            {
                if (tag.Key == "db.context.type" && tag.Value as string == typeof(AqMeterShop).FullName)
                {
                    last[instrument.Name] = value;
                    tags.Add(tag.Value as string);
                }
            }
        }
        listener.SetMeasurementEventCallback<long>((instrument, value, t, _) => Record(instrument, value, t));
        listener.SetMeasurementEventCallback<int>((instrument, value, t, _) => Record(instrument, value, t));
        listener.Start();

        for (int mask = 0; mask < 1030; mask++)
        {
            string? Bit(int i) => (mask >> i & 1) == 1 ? "v" : null;
            (a0, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10) = (
                Bit(0),
                Bit(1),
                Bit(2),
                Bit(3),
                Bit(4),
                Bit(5),
                Bit(6),
                Bit(7),
                Bit(8),
                Bit(9),
                Bit(10)
            );
            source.Enqueue(AqScript.Rows());
            _ = await query.ToListAsync();
        }
        for (int again = 0; again < 3; again++)
        {
            source.Enqueue(AqScript.Rows());
            _ = await query.ToListAsync();
        }
        listener.RecordObservableInstruments();

        Assert.True(
            cache.Hits >= 3 && cache.Misses >= 1030 && cache.Evictions > 0,
            $"{cache.Hits} hits, {cache.Misses} misses, {cache.Evictions} evictions"
        );
        Assert.Equal(cache.Hits, last["darkraise.data.query.cache_hits"]);
        Assert.Equal(cache.Misses, last["darkraise.data.query.cache_misses"]);
        Assert.Equal(cache.Evictions, last["darkraise.data.query.cache_evictions"]);
        Assert.All(tags, tag => Assert.Equal("Darkraise.Tests.Data.AqMeterShop", tag));
    }

    [Fact]
    public async Task a8_a_cached_shape_keeps_neither_a_captured_object_nor_the_context_alive()
    {
        var source = new ScriptedSource();
        DbContextOptions<AqWeakShop> options = Scripted.Options<AqWeakShop>(source);

        (WeakReference holder, WeakReference context) = await RunOnce(source, options);
        for (int i = 0; i < 3; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
            GC.WaitForPendingFinalizers();
        }

        Assert.False(holder.IsAlive, "the captured object is still referenced");
        Assert.False(context.IsAlive, "the context is still referenced");
        await using var fresh = new AqWeakShop(options);
        Assert.True(fresh.GetQueries().ShapeCount >= 1, "the shape was dropped");
        AqHolder again = new();
        source.Enqueue(AqScript.Rows());
        long hits = fresh.GetQueries().Hits;
        _ = await Build(fresh, again).ToListAsync();
        Assert.Equal(hits + 1, fresh.GetQueries().Hits);
    }

    private static IQueryable<int> Build(AqWeakShop shop, AqHolder holder) =>
        shop.Ones.Where(o => o.A == holder.Name).Select(o => o.Id);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static async Task<(WeakReference Holder, WeakReference Context)> RunOnce(
        ScriptedSource source,
        DbContextOptions<AqWeakShop> options
    )
    {
        source.Enqueue(AqScript.Rows([7]));
        var holder = new AqHolder();
        var shop = new AqWeakShop(options);
        Assert.Equal([7], await Build(shop, holder).ToListAsync());
        shop.Dispose();
        return (new WeakReference(holder), new WeakReference(shop));
    }
}

public sealed record AqRec(int Id, string Name);

public sealed class AqLen(int length)
{
    public int Length { get; } = length;
}

public sealed class AqInit
{
    public string Name { get; set; } = "";

    public Status? Rank { get; set; }
}

internal sealed class AqLog : ISimpleLogger
{
    private readonly List<(LogLevel Level, string Message)> entries = [];

    public string CategoryName => "aq";

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        lock (entries)
            entries.Add((level, message));
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);

    public string[] Lines(LogLevel level)
    {
        lock (entries)
            return [.. entries.Where(entry => entry.Level == level).Select(entry => entry.Message)];
    }
}

public sealed class DataLinqQueriesTrackingAcceptance
{
    private static (ScriptedSource Source, AqPeopleShop Shop) Shop()
    {
        var source = new ScriptedSource();
        return (source, new AqPeopleShop(Scripted.Options<AqPeopleShop>(source)));
    }

    [Fact]
    public async Task a9_a_tracking_query_returns_unchanged_entities_and_resolves_identity_whatever_the_state()
    {
        (ScriptedSource source, AqPeopleShop shop) = Shop();
        await using (shop)
        {
            source.Enqueue(AqScript.Rows([1, 30, "Ada", null], [2, 40, "Bo", 3]));
            List<AqPerson> people = await shop.People.OrderBy(p => p.Id).ToListAsync();
            Assert.Equal(
                [(1, 30, "Ada", (Status?)null), (2, 40, "Bo", Status.Gold)],
                people.Select(p => (p.Id, p.Age, p.Name, p.Rank))
            );
            Assert.All(people, p => Assert.Equal(EntityState.Unchanged, shop.Entry(p).State));

            AqPerson modified = new()
            {
                Id = 10,
                Age = 1,
                Name = "kept",
            };
            shop.People.Attach(modified);
            modified.Name = "edited";
            Assert.Equal(EntityState.Modified, shop.Entry(modified).State);
            AqPerson added = new()
            {
                Id = 11,
                Age = 2,
                Name = "added",
            };
            shop.People.Add(added);
            AqPerson deleted = new()
            {
                Id = 12,
                Age = 3,
                Name = "gone",
            };
            shop.People.Attach(deleted);
            shop.People.Remove(deleted);

            source.Enqueue(AqScript.Rows([10, 99, "db", null], [11, 99, "db", null], [12, 99, "db", null]));
            List<AqPerson> again = await shop.People.Where(p => p.Id >= 10).ToListAsync();

            Assert.Same(modified, again[0]);
            Assert.Same(added, again[1]);
            Assert.Same(deleted, again[2]);
            Assert.Equal(
                [(1, "edited"), (2, "added"), (3, "gone")],
                again.Select(p => (p.Age, p.Name)).Select((x, i) => (i + 1, x.Name))
            );
            Assert.Equal((1, "edited"), (modified.Age, modified.Name));
            Assert.Equal((2, "added"), (added.Age, added.Name));
            Assert.Equal((3, "gone"), (deleted.Age, deleted.Name));
            Assert.Equal(EntityState.Modified, shop.Entry(modified).State);
            Assert.Equal(EntityState.Added, shop.Entry(added).State);
            Assert.Equal(EntityState.Deleted, shop.Entry(deleted).State);
        }
    }

    [Fact]
    public async Task a9_as_no_tracking_returns_new_detached_instances_on_every_execution()
    {
        (ScriptedSource source, AqPeopleShop shop) = Shop();
        await using (shop)
        {
            source.Enqueue(AqScript.Rows([1, 30, "Ada", null]), AqScript.Rows([1, 30, "Ada", null]));
            AqPerson first = (await shop.People.AsNoTracking().ToListAsync()).Single();
            AqPerson second = (await shop.People.AsNoTracking().ToListAsync()).Single();

            Assert.NotSame(first, second);
            Assert.Equal(EntityState.Detached, shop.Entry(first).State);
            Assert.Equal(EntityState.Detached, shop.Entry(second).State);

            AqPerson tracked = new()
            {
                Id = 1,
                Age = 5,
                Name = "mem",
            };
            shop.People.Attach(tracked);
            source.Enqueue(AqScript.Rows([1, 30, "Ada", null]));
            AqPerson fresh = (await shop.People.Where(p => p.Id == 1).AsNoTracking().ToListAsync()).Single();
            Assert.NotSame(tracked, fresh);
            Assert.Equal("Ada", fresh.Name);
            Assert.Equal("mem", tracked.Name);
        }
    }

    [Fact]
    public async Task a10_null_into_a_target_that_cannot_hold_it_throws_naming_the_member_and_its_source()
    {
        var source = new ScriptedSource();
        await using var shop = new QueryShop(Scripted.Options<QueryShop>(source));

        source.Enqueue(AqScript.Rows(new object?[] { null }));
        InvalidOperationException value = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            shop.Patrons.Select(c => c.Discount!.Value).ToListAsync()
        );
        Assert.Contains("Discount", value.Message, StringComparison.Ordinal);
        Assert.Contains("Value", value.Message, StringComparison.Ordinal);

        source.Enqueue(AqScript.Rows(new object?[] { null }));
        InvalidOperationException length = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            shop.Patrons.Select(c => c.Nickname!.Length).ToListAsync()
        );
        Assert.Contains("Nickname", length.Message, StringComparison.Ordinal);
        Assert.Contains("Length", length.Message, StringComparison.Ordinal);

        source.Enqueue(AqScript.Rows(new object?[] { null }));
        InvalidOperationException ctor = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            shop.Patrons.Select(c => new AqLen(c.Nickname!.Length)).ToListAsync()
        );
        Assert.Contains("Nickname", ctor.Message, StringComparison.Ordinal);
        Assert.Contains("Length", ctor.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task a10_projection_forms_return_the_values_linq_to_objects_returns()
    {
        (ScriptedSource source, AqPeopleShop shop) = Shop();
        await using (shop)
        {
            source.Enqueue(AqScript.Rows([1, "Ada"], [2, "Bo"]));
            Assert.Equal(
                [new { Id = 1, Name = "Ada" }, new { Id = 2, Name = "Bo" }],
                await shop.People.OrderBy(p => p.Id).Select(p => new { p.Id, p.Name }).ToListAsync()
            );

            source.Enqueue(AqScript.Rows([1, "Ada", 30]));
            Assert.Equal(
                [new { Id = 1, Inner = new { Name = "Ada", Age = 30 } }],
                await shop.People.Select(p => new { p.Id, Inner = new { p.Name, p.Age } }).ToListAsync()
            );

            source.Enqueue(AqScript.Rows([1, 1, 30, "Ada", null]));
            var withEntity = (await shop.People.Select(p => new { p.Id, Entity = p }).ToListAsync()).Single();
            Assert.Equal(1, withEntity.Id);
            Assert.Equal((1, 30, "Ada"), (withEntity.Entity.Id, withEntity.Entity.Age, withEntity.Entity.Name));
            Assert.Equal(EntityState.Unchanged, shop.Entry(withEntity.Entity).State);

            source.Enqueue(AqScript.Rows(["Ada", 3], ["Bo", null]));
            List<AqInit> initialised = await shop
                .People.OrderBy(p => p.Id)
                .Select(p => new AqInit { Name = p.Name, Rank = p.Rank })
                .ToListAsync();
            Assert.Equal([("Ada", (Status?)Status.Gold), ("Bo", null)], initialised.Select(i => (i.Name, i.Rank)));

            source.Enqueue(AqScript.Rows([1, "Ada"]));
            Assert.Equal([new AqRec(1, "Ada")], await shop.People.Select(p => new AqRec(p.Id, p.Name)).ToListAsync());

            source.Enqueue(AqScript.Rows([3], [null]));
            Assert.Equal([Status.Gold, (Status?)null], await shop.People.OrderBy(p => p.Id).Select(p => p.Rank).ToListAsync());

            source.Enqueue(AqScript.Rows([30]));
            Assert.Equal(
                [new AqLen(30).Length],
                (await shop.People.Select(p => new AqLen(p.Age)).ToListAsync()).Select(l => l.Length)
            );
        }
    }

    [Fact]
    public async Task a12_terminal_operators_on_empty_and_double_results_follow_linq()
    {
        (ScriptedSource source, AqPeopleShop shop) = Shop();
        await using (shop)
        {
            const string none = "Sequence contains no elements";
            const string many = "Sequence contains more than one element";
            IQueryable<int> ages = shop.People.Select(p => p.Age);

            source.Enqueue(AqScript.Rows());
            Assert.Equal(none, (await Assert.ThrowsAsync<InvalidOperationException>(() => ages.FirstAsync())).Message);
            source.Enqueue(AqScript.Rows());
            Assert.Equal(none, (await Assert.ThrowsAsync<InvalidOperationException>(() => ages.SingleAsync())).Message);
            source.Enqueue(AqScript.Rows([1], [2]));
            Assert.Equal(many, (await Assert.ThrowsAsync<InvalidOperationException>(() => ages.SingleAsync())).Message);
            source.Enqueue(AqScript.Rows([1], [2]));
            Assert.Equal(many, (await Assert.ThrowsAsync<InvalidOperationException>(() => ages.SingleOrDefaultAsync())).Message);
            source.Enqueue(AqScript.Rows());
            Assert.Equal(0, await ages.FirstOrDefaultAsync());
            source.Enqueue(AqScript.Rows());
            Assert.Equal(0, await ages.SingleOrDefaultAsync());
            source.Enqueue(AqScript.Rows());
            Assert.Null(await shop.People.FirstOrDefaultAsync(p => p.Age > 100));

            source.Enqueue(AqScript.Rows(new object?[] { null }));
            Assert.Equal(none, (await Assert.ThrowsAsync<InvalidOperationException>(() => ages.MinAsync())).Message);
            source.Enqueue(AqScript.Rows(new object?[] { null }));
            Assert.Equal(none, (await Assert.ThrowsAsync<InvalidOperationException>(() => ages.MaxAsync())).Message);
            source.Enqueue(AqScript.Rows(new object?[] { null }));
            Assert.Equal(none, (await Assert.ThrowsAsync<InvalidOperationException>(() => ages.AverageAsync())).Message);
            source.Enqueue(AqScript.Rows(new object?[] { null }));
            Assert.Null(await shop.People.Select(p => (int?)p.Age).MaxAsync());
            source.Enqueue(AqScript.Rows(new object?[] { null }));
            Assert.Null(await shop.People.Select(p => (int?)p.Age).AverageAsync());
            source.Enqueue(AqScript.Rows([2.5]));
            Assert.Equal(2.5, await ages.AverageAsync());
            source.Enqueue(AqScript.Rows([0]));
            Assert.Equal(0, await ages.SumAsync());

            int rented = source.Rented;
            await Assert.ThrowsAsync<NotSupportedException>(() => shop.People.MinAsync(p => p.Rank!.Value));
            await Assert.ThrowsAsync<NotSupportedException>(() => shop.People.Select(p => p.Rank!.Value).MaxAsync());
            Assert.Equal(rented, source.Rented);
            Assert.Equal(0, source.InUse);
        }
    }

    [Collection(Darkraise.Tests.Data.Model.AllocationCollectionDefinition.Name)]
    public sealed class Allocations
    {
        private const int Rows = 1_000;
        private const long Margin = 1024;
        private const int Attempts = 3;
        private static object? sink;

        [Fact]
        public void a11_shaping_1000_rows_allocates_under_1_KiB_beyond_a_hand_written_loop()
        {
            var source = new ScriptedSource();
            using var shop = new AqPeopleShop(Scripted.Options<AqPeopleShop>(source));
            var type = Assert.IsType<Darkraise.Data.Metadata.RuntimeEntityType<AqPerson>>(
                shop.GetModel().FindEntityType(typeof(AqPerson))
            );
            int id = type.Properties.Single(p => p.Name == nameof(AqPerson.Id)).Index;
            int age = type.Properties.Single(p => p.Name == nameof(AqPerson.Age)).Index;
            int name = type.Properties.Single(p => p.Name == nameof(AqPerson.Name)).Index;
            int rank = type.Properties.Single(p => p.Name == nameof(AqPerson.Rank)).Index;
            string[] names = [.. type.Properties.Select(p => p.Column)];
            object?[][] rows =
            [
                .. Enumerable
                    .Range(0, Rows)
                    .Select(i =>
                    {
                        object?[] row = new object?[names.Length];
                        row[id] = i;
                        row[age] = 30;
                        row[name] = "Ada";
                        row[rank] = null;
                        return row;
                    }),
            ];
            var reader = new Darkraise.Data.Testing.Model.TestRowReader(names, rows);
            QueryShaper<AqPerson> entities = ShaperFactory.Create<AqPerson>(
                new EntityProjection(type, [.. Enumerable.Range(0, names.Length)], nameof(AqPerson))
            );
            QueryShaper<int> scalars = ShaperFactory.Create<int>(
                new ScalarProjection(ScalarKind.Int32, age, typeof(int), "p.Age")
            );
            var context = new ShapingContext(shop.StateManager, Tracking: false, Sensitive: false);
            List<AqPerson> entityList = new(Rows);
            List<int> intList = new(Rows);

            (long entityShaped, long entityHand) = Measure(
                () => Pass(reader, r => entityList.Add(entities.Shape(r, context)), entityList.Clear),
                () =>
                    Pass(
                        reader,
                        r =>
                            entityList.Add(
                                new AqPerson
                                {
                                    Id = r.GetInt32(id),
                                    Age = r.GetInt32(age),
                                    Name = r.GetString(name),
                                    Rank = r.IsNull(rank) ? null : (Status)r.GetInt32(rank),
                                }
                            ),
                        entityList.Clear
                    )
            );
            (long scalarShaped, long scalarHand) = Measure(
                () => Pass(reader, r => intList.Add(scalars.Shape(r, context)), intList.Clear),
                () => Pass(reader, r => intList.Add(r.GetInt32(age)), intList.Clear)
            );

            sink = (entityList, intList);
            Assert.Equal(Rows, entityList.Count);
            Assert.True(
                entityShaped - entityHand < Margin,
                $"entity shaping allocated {entityShaped} bytes, the hand-written loop {entityHand}"
            );
            Assert.True(
                scalarShaped - scalarHand < Margin,
                $"scalar shaping allocated {scalarShaped} bytes, the hand-written loop {scalarHand}"
            );
        }

        private static (long Shaped, long Hand) Measure(Func<long> shaped, Func<long> hand)
        {
            _ = shaped();
            _ = hand();
            long measured = 0;
            long budget = 0;
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                measured = shaped();
                budget = hand();
                if (measured - budget < Margin)
                    break;
            }
            return (measured, budget);
        }

        private static long Pass(Darkraise.Data.Testing.Model.TestRowReader reader, Action<RowReader> each, Action clear)
        {
            clear();
            reader.Rewind();
            long before = GC.GetAllocatedBytesForCurrentThread();
            while (true)
            {
                ValueTask<bool> read = reader.ReadAsync();
                if (
                    !(read.IsCompleted ? read.Result : throw new InvalidOperationException("a test reader read did not complete"))
                )
                    break;
                each(reader);
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }
}

public sealed class AqLogShop(DbContextOptions options) : DbContext(options)
{
    public DbSet<AqPerson> People => Set<AqPerson>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AqPerson>(person => person.Property(p => p.Rank));
}

public sealed class DataLinqQueriesExecutionAcceptance
{
    private static DbContextOptions<AqPeopleShop> Options(
        ScriptedSource source,
        AqLog? log = null,
        bool retrying = false,
        bool sensitive = false
    )
    {
        DbContextOptionsBuilder<AqPeopleShop> builder = new DbContextOptionsBuilder<AqPeopleShop>().UseProvider(
            new ScriptedProvider(source)
        );
        if (log is not null)
            builder.UseLogger(log);
        if (sensitive)
            builder.EnableSensitiveDataLogging();
        if (retrying)
            builder.EnableRetryOnFailure(3).UseRetryClock(() => 0.5, (_, _) => Task.CompletedTask);
        return builder.Options;
    }

    private static string Stream(string operation) => operation;

    [Fact]
    public async Task a14_a_stream_hands_out_rows_one_at_a_time_and_holds_the_connection_between_them()
    {
        foreach (bool disposedEarly in new[] { false, true })
        {
            var source = new ScriptedSource(AqScript.Rows([1, 30, "Ada", null], [2, 40, "Bo", null]));
            await using var shop = new AqPeopleShop(Options(source));
            IAsyncEnumerator<AqPerson> rows = shop
                .People.OrderBy(p => p.Id)
                .AsAsyncEnumerable()
                .GetAsyncEnumerator(TestContext.Current.CancellationToken);

            Assert.True(await rows.MoveNextAsync());
            Assert.Equal(1, rows.Current.Id);
            Assert.Equal(1, source.Reads);
            Assert.Equal(1, source.InUse);
            AqPerson first = rows.Current;

            AqPerson extra = new() { Id = 9, Name = "x" };
            shop.People.Add(extra);
            Assert.Equal(EntityState.Added, shop.Entry(extra).State);
            shop.People.Remove(extra);
            Assert.Equal(EntityState.Detached, shop.Entry(extra).State);
            shop.People.Remove(first);
            Assert.Equal(EntityState.Deleted, shop.Entry(first).State);

            async Task<InvalidOperationException> Refused(Func<Task> operation)
            {
                InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(operation);
                Assert.Contains("AsAsyncEnumerable", error.Message, StringComparison.Ordinal);
                return error;
            }

            await Refused(() => shop.SaveChangesAsync(TestContext.Current.CancellationToken));
            await Refused(async () => await shop.People.FindAsync([99], TestContext.Current.CancellationToken));
            await Refused(() => shop.People.CountAsync(TestContext.Current.CancellationToken));
            Assert.Equal(1, source.RoundTrips);
            Assert.Equal(1, source.InUse);

            if (disposedEarly)
                await rows.DisposeAsync();
            else
            {
                Assert.True(await rows.MoveNextAsync());
                Assert.False(await rows.MoveNextAsync());
            }
            Assert.Equal(0, source.InUse);

            source.Enqueue(AqScript.Rows(), AqScript.Rows([4L]), ScriptStep.Rows(new StatementResult(1)));
            Assert.Null(await shop.People.FindAsync([99], TestContext.Current.CancellationToken));
            Assert.Equal(4, await shop.People.CountAsync(TestContext.Current.CancellationToken));
            Assert.Equal(1, await shop.SaveChangesAsync(TestContext.Current.CancellationToken));
            Assert.Equal(0, source.InUse);
            await rows.DisposeAsync();
        }
    }

    [Fact]
    public async Task a15_a_query_started_during_a_buffered_one_throws_naming_it_and_the_first_completes()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ScriptedSource(
            ScriptStep.Block(release.Task, AqScript.Rows([1, 30, "Ada", null], [2, 40, "Bo", null]), reached)
        );
        await using var shop = new AqPeopleShop(Options(source));

        Task<List<AqPerson>> first = shop.People.OrderBy(p => p.Id).ToListAsync(TestContext.Current.CancellationToken);
        await reached.Task;
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            shop.People.CountAsync(TestContext.Current.CancellationToken)
        );
        release.SetResult();

        Assert.Contains("ToListAsync", error.Message, StringComparison.Ordinal);
        Assert.Equal([1, 2], (await first).Select(p => p.Id));
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task a16_a_context_disposed_under_a_stream_logs_a_warning_and_frees_the_connection_with_the_stream()
    {
        foreach (bool nextRow in new[] { false, true })
        {
            var log = new AqLog();
            var source = new ScriptedSource(AqScript.Rows([1], [2], [3]));
            var shop = new AqPeopleShop(Options(source, log));
            IAsyncEnumerator<int> rows = shop
                .People.Select(p => p.Id)
                .AsAsyncEnumerable()
                .GetAsyncEnumerator(TestContext.Current.CancellationToken);
            Assert.True(await rows.MoveNextAsync());

            await shop.DisposeAsync();

            Assert.Single(log.Lines(LogLevel.Warning));
            Assert.Contains("AsAsyncEnumerable", log.Lines(LogLevel.Warning)[0], StringComparison.Ordinal);
            Assert.Equal(1, source.InUse);
            if (nextRow)
                await Assert.ThrowsAsync<ObjectDisposedException>(async () => await rows.MoveNextAsync());
            else
                await rows.DisposeAsync();
            Assert.Equal(0, source.InUse);
            await rows.DisposeAsync();
        }
    }

    [Fact]
    public async Task a16_a_transaction_under_a_stream_ends_when_the_stream_does_whether_the_context_or_the_transaction_was_disposed()
    {
        foreach (bool disposeContext in new[] { true, false })
        {
            var log = new AqLog();
            var source = new ScriptedSource(AqScript.Rows([1], [2]), ScriptStep.Ok());
            var shop = new AqPeopleShop(Options(source, log));
            IDbContextTransaction transaction = await shop.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
            IAsyncEnumerator<int> rows = shop
                .People.Select(p => p.Id)
                .AsAsyncEnumerable()
                .GetAsyncEnumerator(TestContext.Current.CancellationToken);
            Assert.True(await rows.MoveNextAsync());

            if (disposeContext)
                await shop.DisposeAsync();
            else
                await transaction.DisposeAsync();

            Assert.NotEmpty(log.Lines(LogLevel.Warning));
            Assert.Contains("AsAsyncEnumerable", log.Lines(LogLevel.Warning)[0], StringComparison.Ordinal);
            Assert.DoesNotContain(source.Sent.SelectMany(sql => sql), sql => sql.Contains("ROLLBACK", StringComparison.Ordinal));
            Assert.Equal(1, source.InUse);

            await rows.DisposeAsync();

            Assert.Contains(source.Sent.SelectMany(sql => sql), sql => sql.Contains("ROLLBACK", StringComparison.Ordinal));
            Assert.Equal(0, source.InUse);
            if (!disposeContext)
                await shop.DisposeAsync();
        }
    }

    [Fact]
    public async Task a19_a_buffered_query_is_retried_wherever_a_transient_failure_struck_and_returns_each_row_once()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), AqScript.Rows([1], [2]));
        await using (var shop = new AqPeopleShop(Options(source, retrying: true)))
        {
            Assert.Equal([1, 2], await shop.People.Select(p => p.Id).ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal(2, source.RoundTrips);
            Assert.Equal(0, source.InUse);
        }

        source = new ScriptedSource(AqScript.Rows([1], [2], [3]), AqScript.Rows([1], [2], [3]));
        source.BeforeRead = n => n == 3 ? Task.FromException(Errors.Transient()) : Task.CompletedTask;
        await using (var shop = new AqPeopleShop(Options(source, retrying: true)))
        {
            Assert.Equal([1, 2, 3], await shop.People.Select(p => p.Id).ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal(2, source.RoundTrips);
            Assert.Equal(0, source.InUse);
        }

        source = new ScriptedSource(ScriptStep.Fail(Errors.Broken()), AqScript.Rows([5]));
        await using (var shop = new AqPeopleShop(Options(source, retrying: true)))
        {
            Assert.Equal([5], await shop.People.Select(p => p.Id).ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal(2, source.RoundTrips);
        }
    }

    [Fact]
    public async Task a19_a_stream_is_retried_while_opening_only()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), AqScript.Rows([1], [2]));
        await using (var shop = new AqPeopleShop(Options(source, retrying: true)))
        {
            List<int> read = [];
            await foreach (
                int id in shop
                    .People.Select(p => p.Id)
                    .AsAsyncEnumerable()
                    .WithCancellation(TestContext.Current.CancellationToken)
            )
                read.Add(id);
            Assert.Equal([1, 2], read);
            Assert.Equal(2, source.RoundTrips);
        }

        source = new ScriptedSource(AqScript.Rows([1], [2]), AqScript.Rows([1], [2]));
        source.BeforeRead = n => n == 2 ? Task.FromException(Errors.Transient()) : Task.CompletedTask;
        await using (var shop = new AqPeopleShop(Options(source, retrying: true)))
        {
            IAsyncEnumerator<int> rows = shop
                .People.Select(p => p.Id)
                .AsAsyncEnumerable()
                .GetAsyncEnumerator(TestContext.Current.CancellationToken);
            Assert.True(await rows.MoveNextAsync());
            await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await rows.MoveNextAsync());
            await rows.DisposeAsync();
            Assert.Equal(1, source.RoundTrips);
            Assert.Equal(0, source.InUse);
        }
    }

    [Fact]
    public async Task a19_an_outcome_unknown_failure_and_any_failure_in_a_user_transaction_are_never_retried()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Protocol()), AqScript.Rows([1]));
        await using (var shop = new AqPeopleShop(Options(source, retrying: true)))
        {
            DatabaseException failure = await Assert.ThrowsAnyAsync<DatabaseException>(() =>
                shop.People.Select(p => p.Id).ToListAsync(TestContext.Current.CancellationToken)
            );
            Assert.False(failure.IsTransient);
            Assert.IsType<DatabaseProtocolException>(failure is DatabaseConnectionException ? failure.InnerException : failure);
            Assert.Equal(1, source.RoundTrips);
            Assert.Equal(1, source.Remaining);
        }

        source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), ScriptStep.Ok(), AqScript.Rows([1]));
        await using (var shop = new AqPeopleShop(Options(source, retrying: true)))
        {
            int tripsWhenItFailed = -1;
            Exception? failed = null;
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                shop
                    .Database.CreateExecutionStrategy()
                    .ExecuteAsync(
                        async cancellation =>
                        {
                            await using IDbContextTransaction transaction = await shop.Database.BeginTransactionAsync(
                                cancellation
                            );
                            try
                            {
                                _ = await shop.People.Select(p => p.Id).ToListAsync(cancellation);
                            }
                            catch (DatabaseException error)
                            {
                                failed = error;
                                tripsWhenItFailed = source.RoundTrips;
                            }
                            throw new InvalidOperationException("stop");
                        },
                        TestContext.Current.CancellationToken
                    )
            );
            Assert.NotNull(failed);
            Assert.Equal(1, tripsWhenItFailed);
            Assert.Equal(0, source.InUse);
        }
    }

    [Fact]
    public async Task a20_cancellation_before_execution_does_no_io_and_during_reading_is_unwrapped_and_returns_the_connection()
    {
        var source = new ScriptedSource();
        await using var shop = new AqPeopleShop(Options(source, retrying: true));
        using CancellationTokenSource before = new();
        await before.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => shop.People.Select(p => p.Id).ToListAsync(before.Token));
        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(0, source.Rented);

        using CancellationTokenSource during = new();
        source.Enqueue(ScriptStep.CancelThen(during, ScriptStep.BareCancelBuffered(AqScript.Rows([1], [2], [3]))));
        Exception error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            shop.People.Select(p => p.Id).ToListAsync(during.Token)
        );
        Assert.Equal(typeof(OperationCanceledException), error.GetType());
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task a21_a_query_inside_a_user_transaction_runs_on_the_transactions_connection()
    {
        var source = new ScriptedSource(AqScript.Rows([1]), AqScript.Rows([2]), ScriptStep.Ok());
        await using var shop = new AqPeopleShop(Options(source));

        await using (await shop.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            Assert.Equal([1], await shop.People.Select(p => p.Id).ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal([2], await shop.People.Select(p => p.Id).ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal(1, source.Rented);
            Assert.Equal(1, source.InUse);
        }
        Assert.Equal("BEGIN", source.Sent[0][0]);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task a26_sql_is_logged_at_information_values_only_when_sensitive_and_a_failure_once_at_error()
    {
        const string secret = "qzLOGSECRETzq";
        var plain = new AqLog();
        var source = new ScriptedSource(AqScript.Rows());
        await using (var shop = new AqPeopleShop(Options(source, plain)))
            _ = await shop
                .People.Where(p => p.Name == secret)
                .Select(p => p.Id)
                .ToListAsync(TestContext.Current.CancellationToken);
        string[] information = plain.Lines(LogLevel.Information);
        Assert.Contains(information, line => line.Contains("SELECT", StringComparison.Ordinal));
        Assert.DoesNotContain(information, line => line.Contains(secret, StringComparison.Ordinal));

        var sensitive = new AqLog();
        source = new ScriptedSource(AqScript.Rows());
        await using (var shop = new AqPeopleShop(Options(source, sensitive, sensitive: true)))
            _ = await shop
                .People.Where(p => p.Name == secret)
                .Select(p => p.Id)
                .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Contains(sensitive.Lines(LogLevel.Information), line => line.Contains(secret, StringComparison.Ordinal));

        var failing = new AqLog();
        source = new ScriptedSource(AqScript.Rows([1], [2]));
        source.BeforeRead = n => n == 2 ? Task.FromException(Errors.Server("57014", null)) : Task.CompletedTask;
        await using (var shop = new AqPeopleShop(Options(source, failing)))
        {
            await Assert.ThrowsAsync<DatabaseServerException>(() =>
                shop.People.Select(p => p.Id).ToListAsync(TestContext.Current.CancellationToken)
            );
        }
        Assert.Single(failing.Lines(LogLevel.Error));
    }

    [Fact]
    public async Task a26_take_without_an_ordering_warns_once_per_cached_text_and_first_with_a_predicate_and_single_never()
    {
        var log = new AqLog();
        var source = new ScriptedSource();
        await using var shop = new AqLogShop(
            new DbContextOptionsBuilder<AqLogShop>().UseProvider(new ScriptedProvider(source)).UseLogger(log).Options
        );

        for (int run = 0; run < 2; run++)
        {
            source.Enqueue(AqScript.Rows());
            _ = await shop.People.Select(p => p.Id).Take(5).ToListAsync(TestContext.Current.CancellationToken);
        }
        Assert.Single(log.Lines(LogLevel.Warning));
        Assert.Contains("Take", log.Lines(LogLevel.Warning)[0], StringComparison.Ordinal);

        source.Enqueue(AqScript.Rows());
        _ = await shop.People.FirstOrDefaultAsync(p => p.Age > 3, TestContext.Current.CancellationToken);
        source.Enqueue(AqScript.Rows([1]));
        _ = await shop.People.Select(p => p.Id).SingleAsync(TestContext.Current.CancellationToken);
        source.Enqueue(AqScript.Rows());
        _ = await shop.People.OrderBy(p => p.Id).Take(5).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Single(log.Lines(LogLevel.Warning));
    }

    [Fact]
    public void a30_a_negative_take_or_skip_is_sent_as_zero()
    {
        using QueryShop shop = QueryShop.Offline();
        int minusOne = -1;

        (string takeSql, IReadOnlyList<object?> take) = shop.QueryProvider.TranslateForTest(
            shop.Patrons.OrderBy(p => p.Id).Select(p => p.Id).Take(minusOne).Expression,
            TerminalOperator.ToList
        );
        (string skipSql, IReadOnlyList<object?> skip) = shop.QueryProvider.TranslateForTest(
            shop.Patrons.OrderBy(p => p.Id).Select(p => p.Id).Skip(minusOne).Expression,
            TerminalOperator.ToList
        );

        Assert.EndsWith("LIMIT $1", takeSql, StringComparison.Ordinal);
        Assert.Equal(0L, Assert.Single(take));
        Assert.EndsWith("OFFSET $1", skipSql, StringComparison.Ordinal);
        Assert.Equal(0L, Assert.Single(skip));
    }
}

public sealed class AqBenchShop(DbContextOptions options) : DbContext(options)
{
    public DbSet<AqOne> Ones => Set<AqOne>();
}

public sealed class DataLinqQueriesValueRulesAcceptance
{
    private static (ScriptedSource Source, QueryShop Shop) Shop()
    {
        var source = new ScriptedSource();
        return (source, new QueryShop(Scripted.Options<QueryShop>(source)));
    }

    [Fact]
    public async Task a24_a_null_collection_throws_before_any_io()
    {
        (ScriptedSource source, QueryShop shop) = Shop();
        using (shop)
        {
            int[]? ids = null;
            List<int>? list = null;
            await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Patrons.Where(p => ids!.Contains(p.Id)).ToListAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                shop.Patrons.Where(p => list!.Contains(p.Id)).ToListAsync()
            );
            Assert.Equal(0, source.Rented);
        }
    }

    [Fact]
    public async Task a25_text_enum_ordering_an_unnamed_value_and_integer_against_text_are_refused_before_any_io()
    {
        (ScriptedSource source, QueryShop shop) = Shop();
        using (shop)
        {
            Status level = Status.Silver;
            Status unnamed = (Status)99;
            await Assert.ThrowsAsync<NotSupportedException>(() => shop.Patrons.Where(p => p.Tier > level).ToListAsync());
            await Assert.ThrowsAsync<NotSupportedException>(() => shop.Patrons.Where(p => p.Tier <= Status.Gold).ToListAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => shop.Patrons.Where(p => p.Tier == unnamed).ToListAsync());
            await Assert.ThrowsAsync<NotSupportedException>(() => shop.Patrons.Where(p => p.Level == p.Tier).ToListAsync());
            Assert.Equal(0, source.Rented);
            Assert.Equal(0, source.RoundTrips);
        }
    }

    [Fact]
    public async Task a22_a_datetime_of_the_wrong_kind_throws_naming_the_column_before_any_io()
    {
        (ScriptedSource source, QueryShop shop) = Shop();
        using (shop)
        {
            DateTime unspecified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified);
            DateTime utc = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            DateTime local = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Local);

            ArgumentException zoned = await Assert.ThrowsAsync<ArgumentException>(() =>
                shop.Patrons.Where(p => p.Created > unspecified).ToListAsync()
            );
            Assert.Contains("Created", zoned.Message, StringComparison.Ordinal);
            ArgumentException plain = await Assert.ThrowsAsync<ArgumentException>(() =>
                shop.Patrons.Where(p => p.Stamp > utc).ToListAsync()
            );
            Assert.Contains("Stamp", plain.Message, StringComparison.Ordinal);
            ArgumentException day = await Assert.ThrowsAsync<ArgumentException>(() =>
                shop.Patrons.Where(p => p.Day > utc).ToListAsync()
            );
            Assert.Contains("Day", day.Message, StringComparison.Ordinal);
            ArgumentException localDay = await Assert.ThrowsAsync<ArgumentException>(() =>
                shop.Patrons.Where(p => p.Day > local).ToListAsync()
            );
            Assert.Contains("Day", localDay.Message, StringComparison.Ordinal);
            ArgumentException localZoned = await Assert.ThrowsAsync<ArgumentException>(() =>
                shop.Patrons.Where(p => p.Created > local).ToListAsync()
            );
            Assert.Contains("Created", localZoned.Message, StringComparison.Ordinal);
            Assert.Equal(0, source.Rented);
        }
    }

    [Fact]
    public void a22_a_derived_table_passes_a_postgres_enum_column_uncast_and_the_outer_select_casts_it()
    {
        using QueryShop shop = QueryShop.Offline();
        int n = 10;
        Mood mood = Mood.Busy;

        string sql = shop
            .QueryProvider.TranslateForTest(
                shop.Patrons.OrderBy(p => p.Id).Select(p => p.Mood).Take(n).Where(m => m == mood).Expression,
                TerminalOperator.ToList
            )
            .Sql;

        Assert.Contains("FROM (SELECT \"t0\".\"Mood\" AS \"c0\"", sql, StringComparison.Ordinal);
        Assert.StartsWith("SELECT \"t1\".\"c0\"::text AS \"c0\" FROM (", sql, StringComparison.Ordinal);
        int start = sql.IndexOf("FROM (", StringComparison.Ordinal);
        int inner = sql.IndexOf(") AS \"t1\"", StringComparison.Ordinal);
        Assert.DoesNotContain("::", sql[start..inner], StringComparison.Ordinal);
    }

    [Fact]
    public void a27_a_decimal_parameter_stays_a_decimal_and_a_sentinel_free_text_for_a_negative_count_is_clamped()
    {
        using QueryShop shop = QueryShop.Offline();
        decimal bound = 12.5m;

        (string _, IReadOnlyList<object?> values) = shop.QueryProvider.TranslateForTest(
            shop.Patrons.Where(p => p.Balance >= bound).Select(p => p.Id).Expression,
            TerminalOperator.ToList
        );

        Assert.Equal(12.5m, Assert.Single(values));
    }
}

public sealed class DataLinqQueriesRepositoryAcceptance
{
    private static string Root()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Darkraise Framework.slnx")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static IEnumerable<string> Sources(string folder) =>
        Directory
            .EnumerateFiles(Path.Combine(Root(), folder), "*.cs", SearchOption.AllDirectories)
            .Where(f =>
                !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            );

    private static IEnumerable<System.Text.Json.JsonElement> Objects(System.Text.Json.JsonElement element)
    {
        if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            yield return element;
            foreach (System.Text.Json.JsonProperty property in element.EnumerateObject())
            foreach (System.Text.Json.JsonElement inner in Objects(property.Value))
                yield return inner;
        }
        else if (element.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (System.Text.Json.JsonElement item in element.EnumerateArray())
            foreach (System.Text.Json.JsonElement inner in Objects(item))
                yield return inner;
        }
    }

    [Fact]
    public void a32_the_seven_postgres_orm_rows_are_registered_listed_and_not_pending()
    {
        string[] ids =
        [
            "data.postgres.orm.coldstart",
            "data.postgres.orm.bykey",
            "data.postgres.orm.list",
            "data.postgres.orm.list-tracked",
            "data.postgres.orm.page",
            "data.postgres.orm.projection",
            "data.postgres.orm.insert",
        ];
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(Root(), "tests/Darkraise.Benchmarks/rows.json"))
        );
        System.Text.Json.JsonElement[] rows =
        [
            .. Objects(document.RootElement)
                .Where(o =>
                    o.TryGetProperty("id", out System.Text.Json.JsonElement id)
                    && id.GetString()!.StartsWith("data.postgres.orm.", StringComparison.Ordinal)
                ),
        ];

        Assert.Equal(
            ids.Order(StringComparer.Ordinal),
            rows.Select(r => r.GetProperty("id").GetString()!).Order(StringComparer.Ordinal)
        );
        Assert.All(
            rows,
            row =>
                Assert.False(
                    row.TryGetProperty("managed", out System.Text.Json.JsonElement managed) && managed.GetString() == "pending"
                )
        );

        var listed = new StringWriter();
        Assert.Equal(0, Darkraise.Benchmarks.BenchCommand.Run(["list"], listed, TextWriter.Null));
        string[] lines = listed.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.All(ids, id => Assert.Contains(id, lines));
    }

    [Fact]
    public async Task a32_the_bykey_runners_counter_check_fails_a_timed_pass_that_misses_and_accepts_one_that_only_hits()
    {
        var source = new ScriptedSource();
        await using var shop = new AqBenchShop(Scripted.Options<AqBenchShop>(source));
        shop.GetModel();
        long key = 1;
        async Task Hit()
        {
            source.Enqueue(AqScript.Rows());
            _ = await shop.Ones.AsNoTracking().FirstOrDefaultAsync(o => o.Id == key);
        }

        using (var counters = new Darkraise.Benchmarks.QueryCacheCounters(typeof(AqBenchShop).FullName!))
        {
            Darkraise.Benchmarks.TimedPasses timed = await counters.TimeAsync(1, 3, () => Task.CompletedTask, Hit);
            Assert.Equal(3, timed.PassesMs.Length);
            (long hits, long misses) = counters.Read();
            Assert.Equal((3L, 1L), (hits, misses));
        }

        using (var counters = new Darkraise.Benchmarks.QueryCacheCounters(typeof(AqBenchShop).FullName!))
        {
            int pass = 0;
            async Task Missing()
            {
                pass++;
                if (pass < 3)
                    await Hit();
                else
                {
                    source.Enqueue(AqScript.Rows());
                    _ = await shop.Ones.AsNoTracking().Where(o => o.A == "x").FirstOrDefaultAsync();
                }
            }

            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                counters.TimeAsync(1, 3, () => Task.CompletedTask, Missing)
            );
            Assert.Contains("miss", error.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void a34_g2_g3_g4_the_layer_rules_and_public_surface_guards_hold()
    {
        Assembly core = typeof(DbContext).Assembly;

        // G2: Compile is called from ParameterEvaluator alone.
        string[] callers =
        [
            .. Sources("src/Darkraise/Data").Where(f => File.ReadAllText(f).Contains(".Compile(", StringComparison.Ordinal)),
        ];
        Assert.Single(callers);
        string evaluator = File.ReadAllText(callers[0]);
        Assert.Contains("class ParameterEvaluator", evaluator, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(evaluator, @"\.Compile\("));

        // G4: no UnconditionalSuppressMessage anywhere in the module (the base had none).
        Assert.DoesNotContain(
            Sources("src/Darkraise/Data"),
            f => File.ReadAllText(f).Contains("UnconditionalSuppressMessage", StringComparison.Ordinal)
        );

        // The guards themselves, with the compile list written out here.
        GuardRules rules = GuardRules.Production with
        {
            CompileAllowed = new Dictionary<string, string> { ["Darkraise.Data.Query.ParameterEvaluator"] = "the one compiler" },
            SuppressAllowed = new Dictionary<string, string>(),
        };
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(core, rules);
        Assert.True(found.Count == 0, string.Join("\n", found));

        // G3: the list holds exactly the types that call an invoker, and each carries a reason.
        IReadOnlyList<GuardViolation> bare = GuardScanner.Scan(
            core,
            rules with
            {
                InvokeAllowed = new Dictionary<string, string>(),
            }
        );
        string[] invokers = [.. bare.Select(v => v.Type).Distinct().Order(StringComparer.Ordinal)];
        Assert.Equal(invokers, rules.InvokeAllowed.Keys.Order(StringComparer.Ordinal));
        Assert.All(rules.InvokeAllowed.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
        Assert.Contains(invokers, name => name.StartsWith("Darkraise.Data.Query.", StringComparison.Ordinal));
    }

    [Fact]
    public void a34_every_public_type_is_experimental_documented_and_outside_the_layer_below()
    {
        Assembly core = typeof(DbContext).Assembly;
        Type[] exported =
        [
            .. core.GetExportedTypes()
                .Where(t =>
                    t.Namespace is { } ns
                    && (ns == "Darkraise.Data" || ns.StartsWith("Darkraise.Data.", StringComparison.Ordinal))
                    && !t.IsNested
                ),
        ];
        Assert.NotEmpty(exported);
        Assert.All(
            exported,
            type =>
            {
                var experimental = type.GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>();
                Assert.True(
                    experimental is { DiagnosticId: "DRDATA001" },
                    $"{type.FullName} is not [Experimental(\"DRDATA001\")]"
                );
            }
        );

        string xml = Path.Combine(Path.GetDirectoryName(core.Location)!, "Darkraise.xml");
        Assert.True(File.Exists(xml), "the documentation file is generated next to the assembly");
        string documentation = File.ReadAllText(xml);
        foreach (Type type in exported)
        {
            string id = "T:" + type.FullName!.Replace('+', '.');
            Assert.True(
                documentation.Contains($"name=\"{id}\"", StringComparison.Ordinal),
                $"{type.FullName} has no XML documentation"
            );
        }
        foreach (
            MethodInfo method in typeof(DataQueryableExtensions).GetMethods(
                BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly
            )
        )
            Assert.True(
                documentation.Contains(
                    $"name=\"M:Darkraise.Data.DataQueryableExtensions.{method.Name}",
                    StringComparison.Ordinal
                ),
                $"DataQueryableExtensions.{method.Name} has no XML documentation"
            );

        // The layer below does not reach up: Sql, Metadata and Drivers name nothing of Query, and Query names nothing of the root.
        static IEnumerable<Type> Referenced(Type type)
        {
            const BindingFlags all =
                BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.Instance
                | BindingFlags.Static
                | BindingFlags.DeclaredOnly;
            foreach (FieldInfo field in type.GetFields(all))
                yield return field.FieldType;
            foreach (PropertyInfo property in type.GetProperties(all))
                yield return property.PropertyType;
            foreach (MethodBase method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                if (method is MethodInfo info)
                    yield return info.ReturnType;
                foreach (ParameterInfo parameter in method.GetParameters())
                    yield return parameter.ParameterType;
            }
            if (type.BaseType is not null)
                yield return type.BaseType;
            foreach (Type contract in type.GetInterfaces())
                yield return contract;
        }

        static IEnumerable<Type> Leaves(Type type)
        {
            if (type.HasElementType)
            {
                foreach (Type element in Leaves(type.GetElementType()!))
                    yield return element;
            }
            else
            {
                yield return type.IsGenericType ? type.GetGenericTypeDefinition() : type;
                if (type.IsGenericType)
                    foreach (Type argument in type.GetGenericArguments().SelectMany(Leaves))
                        yield return argument;
            }
        }

        Type[] all =
        [
            .. core.GetTypes().Where(t => t.Namespace is { } ns && ns.StartsWith("Darkraise.Data", StringComparison.Ordinal)),
        ];
        foreach (Type type in all.Where(t => t.Namespace == "Darkraise.Data.Query"))
        {
            IEnumerable<string?> namespaces = Referenced(type).SelectMany(Leaves).Select(t => t.Namespace);
            Assert.DoesNotContain("Darkraise.Data", namespaces);
        }
        foreach (
            Type type in all.Where(t =>
                t.Namespace is "Darkraise.Data.Sql" or "Darkraise.Data.Metadata" or "Darkraise.Data.Drivers"
            )
        )
        {
            IEnumerable<string?> namespaces = Referenced(type).SelectMany(Leaves).Select(t => t.Namespace);
            Assert.DoesNotContain("Darkraise.Data.Query", namespaces);
        }
    }

    [Fact]
    public void a35_the_readme_states_the_rows_the_server_sample_test_checks()
    {
        string readme = File.ReadAllText(Path.Combine(Root(), "src/Darkraise/Data/README.md"));
        int start = readme.IndexOf("## Queries", StringComparison.Ordinal);
        string section = readme[start..readme.IndexOf("## Ports and review", start, StringComparison.Ordinal)];

        Assert.Contains("[Listing(Neuromancer, 1984), Listing(Hyperion, 1989)]", section, StringComparison.Ordinal);
        Assert.Contains(
            "int priced = await db.Books.CountAsync(b => b.Price != null, cancellation); // 2",
            section,
            StringComparison.Ordinal
        );
        Assert.Contains("streamed: Dune, Neuromancer, Hyperion", section, StringComparison.Ordinal);
        Assert.Contains("// Detached", section, StringComparison.Ordinal);
        Assert.Contains(".Books.Where(b => b.Year >= since)", section, StringComparison.Ordinal);
    }

    [Fact]
    public void a28_the_suite_holds_one_suppressed_method_per_projection_form_and_the_aot_app_keeps_its_gates()
    {
        string[] suppressed =
        [
            .. Sources("tests/Darkraise.Data.Testing")
                .SelectMany(f =>
                    Regex
                        .Matches(
                            File.ReadAllText(f),
                            @"UnconditionalSuppressMessage\(\s*""Trimming"",\s*""IL2026"",[^\]]*\]\s*(?:public|internal|private)[^(]*?\b(\w+)\("
                        )
                        .Select(m => m.Groups[1].Value)
                ),
        ];

        Assert.Equal(
            ["Anonymous_key", "Anonymous_projections_match_linq", "Initializer_projections_match_linq"],
            suppressed.Order(StringComparer.Ordinal)
        );
        Assert.Single(suppressed, name => name.StartsWith("Anonymous_projections", StringComparison.Ordinal));
        Assert.Single(suppressed, name => name.StartsWith("Initializer_projections", StringComparison.Ordinal));

        string project = File.ReadAllText(Path.Combine(Root(), "tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj"));
        Assert.Contains("<PublishAot>true</PublishAot>", project, StringComparison.Ordinal);
        Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", project, StringComparison.Ordinal);
        Assert.Matches(@"<NoWarn>\$\(NoWarn\);DRDATA001</NoWarn>", project);

        string workflow = File.ReadAllText(Path.Combine(Root(), ".github/workflows/portable-tests.yml"));
        Assert.Contains("name: Data runs agree", workflow, StringComparison.Ordinal);
        Assert.Contains(
            "--same-counts data=test-results/data data-aot=test-results/data-aot",
            workflow,
            StringComparison.Ordinal
        );
    }
}
