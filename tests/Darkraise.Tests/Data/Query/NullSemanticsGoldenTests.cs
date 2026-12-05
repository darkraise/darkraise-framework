using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Tests.Data.Query;

public sealed class NullSemanticsGoldenTests
{
    private const string Count = "SELECT COUNT(*) FROM \"Patrons\" AS \"t0\" WHERE ";

    private const string From = " FROM \"Patrons\" AS \"t0\"";

    private static readonly Dictionary<string, Case> RewriteCases = BuildRewriteCases();

    private static readonly Dictionary<string, Case> OrderingCases = BuildOrderingCases();

    private static readonly Dictionary<string, Derivation> DerivationCases = BuildDerivationCases();

    public static TheoryData<string> RewriteNames => [.. RewriteCases.Keys];

    public static TheoryData<string> OrderingNames => [.. OrderingCases.Keys];

    public static TheoryData<string> DerivationNames => [.. DerivationCases.Keys];

    // The cases that produce SQL text, for the gate check (GateCheckTests); the refusals stay with their own theories.
    internal static IEnumerable<KeyValuePair<string, GoldenQuery>> GateQueries =>
        RewriteCases
            .Select(c => new KeyValuePair<string, GoldenQuery>(
                "Rewrites/" + c.Key,
                new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
            ))
            .Concat(
                OrderingCases.Select(c => new KeyValuePair<string, GoldenQuery>(
                    "Orderings/" + c.Key,
                    new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
                ))
            )
            .Concat(
                DerivationCases.Select(c => new KeyValuePair<string, GoldenQuery>(
                    "Derivations/" + c.Key,
                    new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
                ))
            );

    [Theory]
    [MemberData(nameof(RewriteNames))]
    public void Rewrites(string name) => AssertGolden(RewriteCases[name]);

    [Theory]
    [MemberData(nameof(OrderingNames))]
    public void Null_ordering(string name) => AssertGolden(OrderingCases[name]);

    [Theory]
    [MemberData(nameof(DerivationNames))]
    public void May_be_null(string name)
    {
        Derivation derivation = DerivationCases[name];
        using QueryShop shop = QueryShop.Offline();
        Expression tree = derivation.Query(shop).Expression;
        ShapeKey key = ShapeKey.Capture(tree, derivation.Terminal);
        Assert.True(key.TryMatch(tree, derivation.Terminal, out object?[] values));

        TranslatedQuery translated = QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, values),
            shop.GetModel(),
            shop.GetRowTypes(),
            shop.Options.Provider!.Dialect,
            sensitive: false
        );

        SqlExpression node =
            derivation.Terminal == TerminalOperator.Count
                ? translated.Select.Predicate!
                : translated.Select.Projection[0].Expression;
        Assert.IsType(derivation.NodeType, node);
        Assert.Equal(derivation.MayBeNull, node.MayBeNull);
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

    private static Dictionary<string, Case> BuildRewriteCases()
    {
        string? missing = null;
        string? ann = "Ann";
        string s = "Bo";
        decimal? noDiscount = null;
        Status?[] gold = [Status.Gold];
        Status?[] goldOrNull = [Status.Gold, null];
        const string nick = "\"t0\".\"Nickname\"";
        const string alias = "\"t0\".\"Alias\"";
        const string name = "\"t0\".\"Name\"";
        const string rank = "\"t0\".\"Rank\"";
        return new()
        {
            ["equal-null-parameter"] = Where(p => p.Nickname == missing, nick + " IS NULL"),
            ["equal-set-parameter"] = Where(p => p.Nickname == ann, nick + " = $1", "Ann"),
            ["equal-one-nullable"] = Where(p => p.Nickname == p.Name, nick + " = " + name),
            ["equal-one-nullable-negated"] = Where(
                p => !(p.Nickname == p.Name),
                "NOT (COALESCE(" + nick + " = " + name + ", FALSE))"
            ),
            ["equal-two-nullable"] = Where(
                p => p.Nickname == p.Alias,
                nick + " = " + alias + " OR " + nick + " IS NULL AND " + alias + " IS NULL"
            ),
            ["equal-two-nullable-negated"] = Where(
                p => !(p.Nickname == p.Alias),
                "NOT (COALESCE(" + nick + " = " + alias + ", FALSE) OR " + nick + " IS NULL AND " + alias + " IS NULL)"
            ),
            ["not-equal-one-nullable"] = Where(p => p.Nickname != p.Name, nick + " <> " + name + " OR " + nick + " IS NULL"),
            ["not-equal-two-nullable"] = Where(
                p => p.Nickname != p.Alias,
                "("
                    + nick
                    + " <> "
                    + alias
                    + " OR "
                    + nick
                    + " IS NULL OR "
                    + alias
                    + " IS NULL) AND NOT ("
                    + nick
                    + " IS NULL AND "
                    + alias
                    + " IS NULL)"
            ),
            ["not-equal-not-nullable"] = Where(p => p.Name != s, name + " <> $1", "Bo"),
            ["negated-ordering"] = Where(p => !(p.Rank > Status.Bronze), "NOT (COALESCE(" + rank + " > $1, FALSE))", 1),
            ["negated-and"] = Where(
                p => !(p.Discount > 1m && p.IsActive),
                "NOT (COALESCE(\"t0\".\"Discount\" > $1, FALSE) AND \"t0\".\"IsActive\")",
                1m
            ),
            ["all-starts-with"] = new(
                q => q.Patrons.Where(p => p.Nickname!.StartsWith("ab")),
                TerminalOperator.All,
                "SELECT NOT EXISTS (SELECT 1" + From + " WHERE NOT (COALESCE(" + nick + " LIKE $1, FALSE)))",
                ["ab%"]
            ),
            ["starts-with-null"] = Where(p => p.Name.StartsWith(missing!), "FALSE"),
            ["ordering-null-parameter"] = Where(p => p.Discount > noDiscount, "FALSE"),
            ["negated-contains"] = Where(
                p => !gold.Contains(p.Rank),
                "NOT (COALESCE(" + rank + " = ANY($1), FALSE))",
                new[] { 3 }
            ),
            ["negated-contains-null-element"] = Where(
                p => !goldOrNull.Contains(p.Rank),
                "NOT (" + rank + " = ANY($1) OR " + rank + " IS NULL)",
                new[] { 3 }
            ),
            ["projected-bool"] = new(
                q => q.Patrons.Select(p => p.Rank > Status.Bronze),
                TerminalOperator.ToList,
                "SELECT COALESCE(" + rank + " > $1, FALSE)" + From,
                [1]
            ),
            ["projected-equality"] = new(
                q => q.Patrons.Select(p => p.Nickname == p.Alias),
                TerminalOperator.ToList,
                "SELECT COALESCE(" + nick + " = " + alias + ", FALSE) OR " + nick + " IS NULL AND " + alias + " IS NULL" + From,
                []
            ),
        };
    }

    private static Dictionary<string, Case> BuildOrderingCases()
    {
        const string select = "SELECT \"t0\".\"Id\"" + From + " ORDER BY ";
        return new()
        {
            ["nullable-ascending"] = Ordered(
                q => q.Patrons.OrderBy(p => p.Nickname).Select(p => p.Id),
                select + "\"t0\".\"Nickname\" NULLS FIRST"
            ),
            ["nullable-descending"] = Ordered(
                q => q.Patrons.OrderByDescending(p => p.Nickname).Select(p => p.Id),
                select + "\"t0\".\"Nickname\" DESC NULLS LAST"
            ),
            ["not-nullable"] = Ordered(q => q.Patrons.OrderBy(p => p.Name).Select(p => p.Id), select + "\"t0\".\"Name\""),
            ["coalesced"] = Ordered(
                q => q.Patrons.OrderBy(p => p.Nickname ?? p.Name).Select(p => p.Id),
                select + "COALESCE(\"t0\".\"Nickname\", \"t0\".\"Name\")"
            ),
        };
    }

    private static Dictionary<string, Derivation> BuildDerivationCases()
    {
        decimal? none = null;
        decimal? some = 2m;
        float? noRatio = null;
        return new()
        {
            ["column-nullable"] = Projected(q => q.Patrons.Select(p => p.Nickname), typeof(SqlColumnRef), true),
            ["column-required"] = Projected(q => q.Patrons.Select(p => p.Name), typeof(SqlColumnRef), false),
            ["coalesce-all-null-parameter"] = Projected(
                q => q.Patrons.Select(p => p.Discount ?? none),
                typeof(SqlCoalesce),
                true
            ),
            ["coalesce-set-parameter"] = Projected(q => q.Patrons.Select(p => p.Discount ?? some), typeof(SqlCoalesce), false),
            ["coalesce-any"] = Projected(q => q.Patrons.Select(p => p.Nickname ?? p.Name), typeof(SqlCoalesce), false),
            ["arithmetic-nullable"] = Projected(q => q.Patrons.Select(p => p.Discount + 1m), typeof(SqlBinary), true),
            ["arithmetic-required"] = Projected(q => q.Patrons.Select(p => p.Balance + 1m), typeof(SqlBinary), false),
            ["function-nullable"] = Projected(q => q.Patrons.Select(p => p.Nickname!.Length), typeof(SqlStringFunction), true),
            ["function-required"] = Projected(q => q.Patrons.Select(p => p.Name.Length), typeof(SqlStringFunction), false),
            ["cast-nullable"] = Projected(q => q.Patrons.Select(p => (double?)(p.Ratio + noRatio)), typeof(SqlCast), true),
            ["cast-required"] = Projected(q => q.Patrons.Select(p => (double)p.Ratio), typeof(SqlCast), false),
            ["comparison-nullable"] = Filtered(q => q.Patrons.Where(p => p.Discount > 1m), typeof(SqlBinary), true),
            ["comparison-required"] = Filtered(q => q.Patrons.Where(p => p.Balance > 1m), typeof(SqlBinary), false),
            ["case-any-branch"] = Projected(q => q.Patrons.Select(p => p.IsActive ? p.Nickname : p.Name), typeof(SqlCase), true),
            ["case-no-branch"] = Projected(q => q.Patrons.Select(p => p.IsActive ? p.Name : "x"), typeof(SqlCase), false),
            ["is-null"] = Filtered(q => q.Patrons.Where(p => p.Nickname == null), typeof(SqlUnary), false),
            ["exists"] = new(q => q.Patrons, TerminalOperator.Any, typeof(SqlExists), false),
        };
    }

    private static Case Where(Expression<Func<Patron, bool>> predicate, string sql, params object?[] values) =>
        new(q => q.Patrons.Where(predicate), TerminalOperator.Count, Count + sql, values);

    private static Case Ordered(Func<QueryShop, IQueryable> query, string sql) => new(query, TerminalOperator.ToList, sql, []);

    private static Derivation Projected(Func<QueryShop, IQueryable> query, Type nodeType, bool mayBeNull) =>
        new(query, TerminalOperator.ToList, nodeType, mayBeNull);

    private static Derivation Filtered(Func<QueryShop, IQueryable> query, Type nodeType, bool mayBeNull) =>
        new(query, TerminalOperator.Count, nodeType, mayBeNull);

    private sealed record Case(Func<QueryShop, IQueryable> Query, TerminalOperator Terminal, string Sql, object?[] Values);

    private sealed record Derivation(Func<QueryShop, IQueryable> Query, TerminalOperator Terminal, Type NodeType, bool MayBeNull);
}
