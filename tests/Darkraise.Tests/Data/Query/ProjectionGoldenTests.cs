// The lambdas are translated to SQL, never run: Equals without a comparison is the form the translator takes.
#pragma warning disable CA1309
using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Tests.Data.Query;

public sealed class ProjectionGoldenTests
{
    private const string From = " FROM \"Patrons\" AS \"t0\"";

    private const string Entity = "{entity}";

    private static readonly Dictionary<string, Case> SelectCases = BuildSelectCases();

    private static readonly Dictionary<string, Case> ExtraCases = BuildExtraCases();

    public static TheoryData<string> SelectNames => [.. SelectCases.Keys];

    public static TheoryData<string> ExtraNames => [.. ExtraCases.Keys];

    // The cases that produce SQL text, for the gate check (GateCheckTests); the refusals stay with their own theories.
    internal static IEnumerable<KeyValuePair<string, GoldenQuery>> GateQueries =>
        SelectCases
            .Select(c => new KeyValuePair<string, GoldenQuery>(
                "Selects/" + c.Key,
                new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
            ))
            .Concat(
                ExtraCases.Select(c => new KeyValuePair<string, GoldenQuery>(
                    "Extras/" + c.Key,
                    new GoldenQuery(shop => c.Value.Query(shop).Expression, c.Value.Terminal)
                ))
            );

    [Theory]
    [MemberData(nameof(SelectNames))]
    public void Select_forms(string name) => AssertGolden(SelectCases[name]);

    [Theory]
    [MemberData(nameof(ExtraNames))]
    public void Extra_forms(string name) => AssertGolden(ExtraCases[name]);

    [Theory]
    [InlineData("user-method", "ProjectionGoldenTests.Format(p.Name): the expression cannot be translated to SQL.")]
    [InlineData("substring", "p.Name.Substring(<Int32>): the expression cannot be translated to SQL.")]
    public void Untranslatable_member(string name, string message)
    {
        using QueryShop shop = QueryShop.Offline();
        IQueryable query =
            name == "user-method" ? shop.Patrons.Select(p => Format(p.Name)) : shop.Patrons.Select(p => p.Name.Substring(1));

        NotSupportedException error = Assert.Throws<NotSupportedException>(() =>
            shop.QueryProvider.TranslateForTest(query.Expression, TerminalOperator.ToList)
        );

        Assert.Equal(message, error.Message);
    }

    private static string Format(string value) => value;

    private static void AssertGolden(Case golden)
    {
        using QueryShop shop = QueryShop.Offline();
        (string entitySql, _) = shop.QueryProvider.TranslateForTest(
            ((IQueryable)shop.Patrons).Expression,
            TerminalOperator.ToList
        );
        string entityList = entitySql["SELECT ".Length..entitySql.IndexOf(From, StringComparison.Ordinal)];
        int columns = shop.GetModel().FindEntityType(typeof(Patron))!.Properties.Count;
        Expression tree = golden.Query(shop).Expression;

        (string sql, IReadOnlyList<object?> values) = shop.QueryProvider.TranslateForTest(tree, golden.Terminal);
        ShapeKey key = ShapeKey.Capture(tree, golden.Terminal);
        Assert.True(key.TryMatch(tree, golden.Terminal, out object?[] slotValues));
        TranslatedQuery translated = QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, slotValues),
            shop.GetModel(),
            shop.Options.Provider!.Dialect,
            sensitive: false
        );

        Assert.Equal(golden.Sql.Replace(Entity, entityList, StringComparison.Ordinal), sql);
        Assert.Equal(golden.Values, values);
        if (golden.Plan is not null)
        {
            string expected = golden
                .Plan.Replace(
                    "{last}",
                    (columns - 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    StringComparison.Ordinal
                )
                .Replace("{next}", columns.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            Assert.Equal(expected, Describe(translated.Projection));
        }
    }

    private static string Describe(ProjectionPlan plan) =>
        plan switch
        {
            EntityProjection entity => Contiguous(entity.Ordinals)
                ? $"{entity.Type.ClrType.Name}[{entity.Ordinals[0]}..{entity.Ordinals[^1]}]"
                : $"{entity.Type.ClrType.Name}[{string.Join(",", entity.Ordinals)}]",
            ScalarProjection scalar => $"{scalar.ResultType.Name}@{scalar.Ordinal}",
            NewProjection creation => (
                creation.ResultType.Name.Contains("AnonymousType", StringComparison.Ordinal) ? "new" : creation.ResultType.Name
            )
                + "("
                + string.Join(",", creation.Arguments.Select(Describe))
                + ")"
                + (
                    creation.Bindings.Count == 0
                        ? ""
                        : "{" + string.Join(",", creation.Bindings.Select(b => b.Property.Name + "=" + Describe(b.Value))) + "}"
                ),
            _ => throw new ArgumentOutOfRangeException(nameof(plan)),
        };

    private static bool Contiguous(int[] ordinals) =>
        ordinals.Length > 0 && ordinals.Select((ordinal, i) => ordinal - i).Distinct().Count() == 1;

    private static Dictionary<string, Case> BuildSelectCases()
    {
        string s = "Ann";
        return new()
        {
            ["entity"] = new(q => q.Patrons, "SELECT " + Entity + From, "Patron[0..{last}]"),
            ["entity-identity"] = new(q => q.Patrons.Select(p => p), "SELECT " + Entity + From, "Patron[0..{last}]"),
            ["scalar"] = new(q => q.Patrons.Select(p => p.Name), "SELECT \"t0\".\"Name\"" + From, "String@0"),
            ["anonymous"] = new(
                q => q.Patrons.Select(p => new { p.Id, Twice = p.Age * 2 }),
                "SELECT \"t0\".\"Id\", \"t0\".\"Age\" * $1" + From,
                "new(Int32@0,Int32@1)",
                2
            ),
            ["record"] = new(
                q => q.Patrons.Select(p => new NameRecord(p.Id, p.Name)),
                "SELECT \"t0\".\"Id\", \"t0\".\"Name\"" + From,
                "NameRecord(Int32@0,String@1)"
            ),
            ["constructor-dto"] = new(
                q => q.Patrons.Select(p => new ConstructorDto(p.Id, p.Nickname)),
                "SELECT \"t0\".\"Id\", \"t0\".\"Nickname\"" + From,
                "ConstructorDto(Int32@0,String@1)"
            ),
            ["initializer-dto"] = new(
                q => q.Patrons.Select(p => new InitializerDto { Id = p.Id, Name = p.Name }),
                "SELECT \"t0\".\"Id\", \"t0\".\"Name\"" + From,
                "InitializerDto(){Id=Int32@0,Name=String@1}"
            ),
            ["nested-anonymous"] = new(
                q => q.Patrons.Select(p => new { p.Id, Inner = new { p.Name, p.Age } }),
                "SELECT \"t0\".\"Id\", \"t0\".\"Name\", \"t0\".\"Age\"" + From,
                "new(Int32@0,new(String@1,Int32@2))"
            ),
            ["entity-inside-anonymous"] = new(
                q => q.Patrons.Select(p => new { p, p.Id }),
                "SELECT " + Entity + ", \"t0\".\"Id\"" + From,
                "new(Patron[0..{last}],Int32@{next})"
            ),
            ["where-on-projected-member"] = new(
                q => q.Patrons.Select(p => new { T = p.Age * 2 }).Where(x => x.T > 4),
                "SELECT \"t0\".\"Age\" * $1" + From + " WHERE \"t0\".\"Age\" * $1 > $2",
                "new(Int32@0)",
                2,
                4
            ),
            ["where-on-record-member"] = new(
                q => q.Patrons.Select(p => new NameRecord(p.Id, p.Name)).Where(r => r.Name == s),
                "SELECT \"t0\".\"Id\", \"t0\".\"Name\"" + From + " WHERE \"t0\".\"Name\" = $1",
                "NameRecord(Int32@0,String@1)",
                "Ann"
            ),
        };
    }

    private static Dictionary<string, Case> BuildExtraCases()
    {
        string s = "Ann";
        const string count = "SELECT COUNT(*)" + From + " WHERE ";
        return new()
        {
            ["concatenation"] = new(
                q => q.Patrons.Select(p => p.Name + p.Nickname),
                "SELECT \"t0\".\"Name\" || COALESCE(\"t0\".\"Nickname\", '')" + From,
                "String@0"
            ),
            ["coalesce"] = new(
                q => q.Patrons.Select(p => p.Nickname ?? p.Name),
                "SELECT COALESCE(\"t0\".\"Nickname\", \"t0\".\"Name\")" + From,
                "String@0"
            ),
            ["conditional"] = new(
                q => q.Patrons.Select(p => p.IsActive ? p.Name : p.Email),
                "SELECT CASE WHEN \"t0\".\"IsActive\" THEN \"t0\".\"Name\" ELSE \"t0\".\"Email\"::text END" + From,
                "String@0"
            ),
            ["is-null-or-empty"] = new(
                q => q.Patrons.Where(p => string.IsNullOrEmpty(p.Nickname)),
                count + "\"t0\".\"Nickname\" IS NULL OR \"t0\".\"Nickname\" = ''",
                null
            )
            {
                Terminal = TerminalOperator.Count,
            },
            ["equals"] = new(q => q.Patrons.Where(p => p.Name.Equals(s)), count + "\"t0\".\"Name\" = $1", null, "Ann")
            {
                Terminal = TerminalOperator.Count,
            },
        };
    }

    public sealed record NameRecord(int Id, string Name);

    public sealed class ConstructorDto(int id, string? nickname)
    {
        public int Id { get; } = id;

        public string? Nickname { get; } = nickname;
    }

    public sealed class InitializerDto
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    private sealed record Case(Func<QueryShop, IQueryable> Query, string Sql, string? Plan, params object?[] Values)
    {
        public TerminalOperator Terminal { get; init; } = TerminalOperator.ToList;
    }
}
