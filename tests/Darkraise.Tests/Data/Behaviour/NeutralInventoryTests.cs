using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Darkraise.Data.Testing;
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Data.Testing.Behaviour.Postgres;
using Xunit;
using PostgresModel = Darkraise.Data.Testing.Behaviour.Postgres.Model;

namespace Darkraise.Tests.Data.Behaviour;

// A3: every provider-neutral row runs on every provider compiled in, and every ORM row left under Behaviour/Postgres says
// why it is PostgreSQL's alone or which task moves it.
public sealed partial class NeutralInventoryTests
{
    private const string OrmNamespace = "Darkraise.Data.Testing.Behaviour.Orm";
    private const string PostgresNamespace = "Darkraise.Data.Testing.Behaviour.Postgres";

    [Fact]
    public void Every_neutral_row_has_every_provider()
    {
        string[] compiled = [.. BehaviourSuite.Neutral(Scope.Round_trip_through_scope).Providers];
        Assert.Equal(["postgres", "mysql"], compiled);

        MethodInfo[] neutral = NeutralMethods();
        Assert.NotEmpty(neutral);
        Assert.Empty(NeutralProblems(neutral, BehaviourSuite.All, compiled));
    }

    [Fact]
    public void A_neutral_row_registered_by_hand_is_convicted()
    {
        MethodInfo method = typeof(Scope).GetMethod(nameof(Scope.Round_trip_through_scope))!;
        string[] compiled = ["postgres", "mysql"];

        Assert.Equal(
            ["Round_trip_through_scope: registered for postgres, not for every provider compiled in (mysql, postgres)"],
            NeutralProblems([method], [BehaviourSuite.Test(Scope.Round_trip_through_scope, "postgres")], compiled)
        );
        Assert.Equal(
            ["Round_trip_through_scope: not registered in BehaviourSuite.All (register it with BehaviourSuite.Neutral)"],
            NeutralProblems([method], [], compiled)
        );
        Assert.Equal(
            ["Round_trip_through_scope: registered 2 times"],
            NeutralProblems(
                [method],
                [BehaviourSuite.Neutral(Scope.Round_trip_through_scope), BehaviourSuite.Neutral(Scope.Round_trip_through_scope)],
                compiled
            )
        );
        Assert.Empty(NeutralProblems([method], [BehaviourSuite.Neutral(Scope.Round_trip_through_scope)], compiled));
    }

    [Fact]
    public void Postgres_orm_rows_are_listed_with_reasons()
    {
        HashSet<string> ormClasses = OrmClasses();
        Assert.NotEmpty(ormClasses);

        Assert.Empty(ListingProblems(BehaviourSuite.All, ormClasses, PostgresOnlyRows.Reasons));
    }

    [Fact]
    public void An_unlisted_postgres_orm_row_is_convicted()
    {
        BehaviourTest row = BehaviourSuite.Test(PostgresModel.Entities_round_trip_through_the_binders, "postgres");
        HashSet<string> ormClasses = [typeof(PostgresModel).Name];

        Assert.Equal(
            ["Entities_round_trip_through_the_binders: an ORM row of Behaviour/Postgres missing from PostgresOnlyRows.Reasons"],
            ListingProblems([row], ormClasses, new Dictionary<string, string>())
        );
        Assert.Equal(
            ["Entities_round_trip_through_the_binders: PostgresOnlyRows.Reasons gives no reason"],
            ListingProblems(
                [row],
                ormClasses,
                new Dictionary<string, string> { ["Entities_round_trip_through_the_binders"] = " " }
            )
        );
        Assert.Equal(
            ["Entities_round_trip_through_the_binders: moves in Task 9, a task outside 10 to 21"],
            ListingProblems(
                [row],
                ormClasses,
                new Dictionary<string, string> { ["Entities_round_trip_through_the_binders"] = "moves in Task 9" }
            )
        );
        Assert.Equal(
            ["Gone: PostgresOnlyRows.Reasons names no ORM row of Behaviour/Postgres"],
            ListingProblems(
                [row],
                ormClasses,
                new Dictionary<string, string>
                {
                    ["Entities_round_trip_through_the_binders"] = "moves in Task 10",
                    ["Gone"] = "moves in Task 11",
                }
            )
        );
        Assert.Empty(
            ListingProblems(
                [row],
                ormClasses,
                new Dictionary<string, string> { ["Entities_round_trip_through_the_binders"] = "uses xmin" }
            )
        );
    }

    // The public static methods of Behaviour/Orm with a behaviour row's signature.
    private static MethodInfo[] NeutralMethods() =>
        [
            .. typeof(ServerScope)
                .Assembly.GetTypes()
                .Where(type => type.Namespace == OrmNamespace)
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(method =>
                    method.ReturnType == typeof(Task)
                    && method
                        .GetParameters()
                        .Select(p => p.ParameterType)
                        .SequenceEqual([typeof(DatabaseServer), typeof(CancellationToken)])
                ),
        ];

    internal static IReadOnlyList<string> NeutralProblems(
        IEnumerable<MethodInfo> neutral,
        IReadOnlyList<BehaviourTest> registry,
        IReadOnlyList<string> compiled
    )
    {
        string[] every = [.. compiled.Order(StringComparer.Ordinal)];
        List<string> problems = [];
        foreach (MethodInfo method in neutral)
        {
            BehaviourTest[] rows = [.. registry.Where(test => test.Run.Method == method)];
            if (rows.Length == 0)
            {
                problems.Add($"{method.Name}: not registered in BehaviourSuite.All (register it with BehaviourSuite.Neutral)");
                continue;
            }
            if (rows.Length > 1)
            {
                problems.Add($"{method.Name}: registered {rows.Length} times");
                continue;
            }
            string[] providers = [.. rows[0].Providers.Order(StringComparer.Ordinal)];
            if (!providers.SequenceEqual(every))
                problems.Add(
                    $"{method.Name}: registered for {string.Join(", ", providers)}, not for every provider compiled in ({string.Join(", ", every)})"
                );
        }
        return problems;
    }

    // An ORM row: its file uses the data module's context (DbContext, DbContextOptions, ...), queries, schema creation or
    // job store.
    private static HashSet<string> OrmClasses()
    {
        string folder = Path.Combine(RepositoryRoot(), "tests", "Darkraise.Data.Testing", "Behaviour", "Postgres");
        HashSet<string> classes = new(StringComparer.Ordinal);
        foreach (string file in Directory.GetFiles(folder, "*.cs"))
        {
            string source = File.ReadAllText(file);
            if (!OrmUse().IsMatch(source))
                continue;
            foreach (Match declared in ClassDeclaration().Matches(source))
                classes.Add(declared.Groups["name"].Value);
        }
        return classes;
    }

    internal static IReadOnlyList<string> ListingProblems(
        IReadOnlyList<BehaviourTest> registry,
        IReadOnlySet<string> ormClasses,
        IReadOnlyDictionary<string, string> reasons
    )
    {
        List<string> problems = [];
        HashSet<string> ormRows = new(StringComparer.Ordinal);
        foreach (BehaviourTest row in registry)
        {
            Type? type = row.Run.Method.DeclaringType;
            if (type?.Namespace != PostgresNamespace || !ormClasses.Contains(type.Name) || !row.Providers.Contains("postgres"))
                continue;
            ormRows.Add(row.Name);
            if (!reasons.TryGetValue(row.Name, out string? reason))
            {
                problems.Add($"{row.Name}: an ORM row of Behaviour/Postgres missing from PostgresOnlyRows.Reasons");
                continue;
            }
            if (string.IsNullOrWhiteSpace(reason))
            {
                problems.Add($"{row.Name}: PostgresOnlyRows.Reasons gives no reason");
                continue;
            }
            Match moves = MovesInTask().Match(reason);
            if (moves.Success && int.Parse(moves.Groups["task"].Value, CultureInfo.InvariantCulture) is < 10 or > 21)
                problems.Add($"{row.Name}: {reason}, a task outside 10 to 21");
        }
        foreach (string name in reasons.Keys.Where(name => !ormRows.Contains(name)).Order(StringComparer.Ordinal))
            problems.Add($"{name}: PostgresOnlyRows.Reasons names no ORM row of Behaviour/Postgres");
        return problems;
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
    }

    [GeneratedRegex(@"DbContext|SaveChangesAsync|ToListAsync|EnsureCreatedAsync|DatabaseJobStorage|JobStoreScope")]
    private static partial Regex OrmUse();

    [GeneratedRegex(@"\bclass\s+(?<name>\w+)")]
    private static partial Regex ClassDeclaration();

    [GeneratedRegex(@"^moves in Task (?<task>\d+)$")]
    private static partial Regex MovesInTask();
}
