#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.Testing.Query;

// The query lambdas call the overloads the module translates (ToLower(), ToUpper(), Equals(string), string.Equals(a, b));
// the culture and StringComparison overloads these rules ask for are the ones it refuses.
#pragma warning disable CA1304, CA1309, CA1311, CA1862

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Values a query compares, tests or selects on the server: strings, collections, enums, casts, decimals and timestamps,
// each against LINQ to Objects over QuerySeed.Rows (spec §3.11). The server compares strings ordinally, so the oracle
// uses the ordinal overloads, and it guards every nullable receiver.
public static class QueryingValues
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    public static async Task Strings_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        string s = "Bo";
        string percent = "%";
        string underscore = "_";
        string backslash = "\\";

        await SameIdsAsync(
                p => p.Name == s || p.Name.StartsWith(s, StringComparison.Ordinal),
                patrons.Where(p => p.Name == s || p.Name.StartsWith(s)),
                "== or StartsWith of one value",
                cancellation
            )
            .ConfigureAwait(false);
        foreach (string special in new[] { percent, underscore, backslash })
        {
            await SameIdsAsync(
                    p => p.Name.Contains(special, StringComparison.Ordinal),
                    patrons.Where(p => p.Name.Contains(special)),
                    $"Contains of {special} matched literally",
                    cancellation
                )
                .ConfigureAwait(false);
            await SameIdsAsync(
                    p => p.Nickname != null && p.Nickname.Contains(special, StringComparison.Ordinal),
                    patrons.Where(p => p.Nickname!.Contains(special)),
                    $"Contains of {special} over a nullable column",
                    cancellation
                )
                .ConfigureAwait(false);
        }
        string percentEnd = "0%";
        string underscoreEnd = "_b";
        string backslashStart = "C\\";
        await SameIdsAsync(
                p => p.Name.EndsWith(percentEnd, StringComparison.Ordinal),
                patrons.Where(p => p.Name.EndsWith(percentEnd)),
                "EndsWith of a value holding %",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => p.Name.EndsWith(underscoreEnd, StringComparison.Ordinal),
                patrons.Where(p => p.Name.EndsWith(underscoreEnd)),
                "EndsWith of a value holding _",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => p.Name.StartsWith(backslashStart, StringComparison.Ordinal),
                patrons.Where(p => p.Name.StartsWith(backslashStart)),
                "StartsWith of a value holding \\",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => p.Nickname != null && p.Nickname.StartsWith("a%", StringComparison.Ordinal),
                patrons.Where(p => p.Nickname!.StartsWith("a%")),
                "StartsWith of a constant holding %",
                cancellation
            )
            .ConfigureAwait(false);
        // Computed arguments take the function form, whose MySQL text writes an argument twice or out of order.
        string bang = "!";
        await SameIdsAsync(
                p => (p.Name + bang).Contains(s, StringComparison.Ordinal),
                patrons.Where(p => (p.Name + bang).Contains(s)),
                "Contains over a computed text",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => (p.Name + bang).EndsWith(p.Name.ToLowerInvariant() + bang, StringComparison.Ordinal),
                patrons.Where(p => (p.Name + bang).EndsWith(p.Name.ToLower() + bang)),
                "EndsWith of a computed value",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => (bang + p.Name).StartsWith(bang + p.Name.ToUpperInvariant(), StringComparison.Ordinal),
                patrons.Where(p => (bang + p.Name).StartsWith(bang + p.Name.ToUpper())),
                "StartsWith of a computed value",
                cancellation
            )
            .ConfigureAwait(false);

        QueryOracle.SameRows(
            Rows.Select(p => p.Name.Length),
            await patrons.Select(p => p.Name.Length).ToListAsync(cancellation).ConfigureAwait(false),
            "Length"
        );
        await SameIdsAsync(
                p => p.Nickname != null && p.Nickname.Length == 5,
                patrons.Where(p => p.Nickname!.Length == 5),
                "Length over a nullable column with U+3000",
                cancellation
            )
            .ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Select(p => p.Name.ToLowerInvariant()),
            await patrons.Select(p => p.Name.ToLower()).ToListAsync(cancellation).ConfigureAwait(false),
            "ToLower"
        );
        QueryOracle.SameRows(
            Rows.Select(p => p.Name.ToUpperInvariant()),
            await patrons.Select(p => p.Name.ToUpper()).ToListAsync(cancellation).ConfigureAwait(false),
            "ToUpper"
        );
        QueryOracle.SameRows(
            Rows.Select(p => p.Nickname?.Trim()),
            await patrons.Select(p => p.Nickname!.Trim()).ToListAsync(cancellation).ConfigureAwait(false),
            "Trim over tabs, a newline and U+3000"
        );
        await SameIdsAsync(
                p => p.Nickname != null && p.Nickname.Trim() == "wide",
                patrons.Where(p => p.Nickname!.Trim() == "wide"),
                "Trim in a predicate",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => p.Name.ToUpperInvariant() == "EVE",
                patrons.Where(p => p.Name.ToUpper() == "EVE"),
                "ToUpper in a predicate",
                cancellation
            )
            .ConfigureAwait(false);
    }

    public static async Task Enums_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        Status gold = Status.Gold;
        Status none = Status.None;
        Mood calm = Mood.Calm;
        Status unnamed = (Status)42;

        await SameIdsAsync(p => p.Level == gold, patrons.Where(p => p.Level == gold), "integer enum == captured", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => p.Level == Status.Silver,
                patrons.Where(p => p.Level == Status.Silver),
                "integer enum == constant",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => p.Level > Status.Bronze,
                patrons.Where(p => p.Level > Status.Bronze),
                "integer enum > constant",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(p => p.Tier == gold, patrons.Where(p => p.Tier == gold), "text enum == captured", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => p.Tier != Status.Gold,
                patrons.Where(p => p.Tier != Status.Gold),
                "text enum != constant",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => (p.Mood ?? Mood.Calm) == calm,
                patrons.Where(p => (p.Mood ?? Mood.Calm) == calm),
                "(Mood ?? Calm) == captured",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => (p.Rank ?? Status.None) == none,
                patrons.Where(p => (p.Rank ?? Status.None) == none),
                "(Rank ?? None) == captured",
                cancellation
            )
            .ConfigureAwait(false);

        await Check
            .ThrowsAsync<NotSupportedException>(
                () => patrons.Where(p => p.Tier > Status.Bronze).ToListAsync(cancellation),
                "an ordering comparison on a text enum"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                () => patrons.Where(p => p.Tier == unnamed).ToListAsync(cancellation),
                "a text enum compared with a value that has no member name"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<NotSupportedException>(
                () => patrons.Where(p => p.Level == p.Tier).ToListAsync(cancellation),
                "an integer enum compared with a text enum"
            )
            .ConfigureAwait(false);
    }

    public static async Task Casts_on_the_server(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        Mood busy = Mood.Busy;
        string email = "4.patron2@example.com";
        string doc = """{"n": 3}""";
        int units = 21;

        await SameIdsAsync(
                p => p.Mood == busy,
                patrons.Take(10).Where(p => p.Mood == busy),
                "Take(10).Where(Mood == m) over the PostgreSQL enum type",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => string.Equals(p.Email, email, StringComparison.OrdinalIgnoreCase),
                patrons.Where(p => p.Email == email),
                "a parameter against citext",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(p => p.Doc == doc, patrons.Where(p => p.Doc == doc), "a parameter against jsonb", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => p.Units == units,
                patrons.Where(p => p.Units == units),
                "a parameter against a numeric-mapped int",
                cancellation
            )
            .ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Select(p => p.Units / 2),
            await patrons.Select(p => p.Units / 2).ToListAsync(cancellation).ConfigureAwait(false),
            "Select(Units / 2) divides as C# does"
        );
        await SameIdsAsync(
                p => p.Units / 2 == 10,
                patrons.Where(p => p.Units / 2 == 10),
                "Where(Units / 2 == 10) divides as C# does",
                cancellation
            )
            .ConfigureAwait(false);

        IEnumerable<Patron> byId = Rows.OrderBy(p => p.Id);
        IQueryable<Patron> ordered = patrons.OrderBy(p => p.Id);
        QueryOracle.SameOrder(
            byId.Select(p => p.Units),
            await ordered.Select(p => p.Units).ToListAsync(cancellation).ConfigureAwait(false),
            "a selected numeric-mapped int"
        );
        QueryOracle.SameOrder(
            byId.Select(p => p.Mood),
            await ordered.Select(p => p.Mood).ToListAsync(cancellation).ConfigureAwait(false),
            "a selected text enum in the enum-typed column"
        );
        QueryOracle.SameOrder(
            byId.Select(p => p.Day),
            await ordered.Select(p => p.Day).ToListAsync(cancellation).ConfigureAwait(false),
            "a selected date"
        );
        QueryOracle.SameOrder(
            byId.Select(p => p.Tier),
            await ordered.Select(p => p.Tier).ToListAsync(cancellation).ConfigureAwait(false),
            "a selected text enum in character varying(20)"
        );

        var since = new DateTime(2026, 1, 4, 0, 0, 0, DateTimeKind.Utc);
        await SameIdsAsync(
                p => p.Created >= since,
                patrons.Where(p => p.Created >= since),
                "a Utc DateTime against timestamptz",
                cancellation
            )
            .ConfigureAwait(false);
        DateTime local = DateTime.Now;
        DateTime utc = DateTime.UtcNow;
        var unspecified = new DateTime(2026, 2, 3, 0, 0, 0, DateTimeKind.Unspecified);
        await WrongKindAsync(patrons.Where(p => p.Created < local), "Patron.Created", "a Local DateTime", cancellation)
            .ConfigureAwait(false);
        await WrongKindAsync(
                patrons.Where(p => p.Created < unspecified),
                "Patron.Created",
                "an Unspecified DateTime",
                cancellation
            )
            .ConfigureAwait(false);
        await WrongKindAsync(patrons.Where(p => p.Stamp < local), "Patron.Stamp", "a Local DateTime", cancellation)
            .ConfigureAwait(false);
        // A wall-clock column takes Unspecified on PostgreSQL (timestamp, date) and Utc on MySQL (datetime(6)).
        DateTime otherKind = oracle.WallClockKind == DateTimeKind.Utc ? unspecified : utc;
        string otherWhat = oracle.WallClockKind == DateTimeKind.Utc ? "an Unspecified DateTime" : "a Utc DateTime";
        await WrongKindAsync(patrons.Where(p => p.Stamp < otherKind), "Patron.Stamp", otherWhat, cancellation)
            .ConfigureAwait(false);
        await WrongKindAsync(patrons.Where(p => p.Day == otherKind), "Patron.Day", otherWhat, cancellation).ConfigureAwait(false);
    }

    public static async Task Decimal_comparison(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        decimal x = 31.5m;
        decimal y = 0.75m;

        await SameIdsAsync(p => p.Balance >= x, patrons.Where(p => p.Balance >= x), "Balance >= x", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(p => p.Discount <= y, patrons.Where(p => p.Discount <= y), "Discount <= y", cancellation)
            .ConfigureAwait(false);
    }

    public static async Task Max_of_timestamp(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();

        DateTime max = await shop.Patrons.MaxAsync(p => p.Stamp, cancellation).ConfigureAwait(false);
        Check.Equal(Rows.Max(p => p.Stamp).Ticks, max.Ticks, "the latest Stamp, unshifted");
        Check.Equal(oracle.WallClockKind, max.Kind, "the latest Stamp's Kind");
    }

    public static async Task Extra_forms_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int id = 3;

        QueryOracle.SameRows(
            Rows.Select(p => p.Name + "/" + p.Nickname),
            await patrons.Select(p => p.Name + "/" + p.Nickname).ToListAsync(cancellation).ConfigureAwait(false),
            "string + with a nullable operand"
        );
        await SameIdsAsync(
                p => p.Nickname + p.Alias == "",
                patrons.Where(p => p.Nickname + p.Alias == ""),
                "two NULLs concatenate to the empty string",
                cancellation
            )
            .ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Select(p => p.Nickname ?? p.Name),
            await patrons.Select(p => p.Nickname ?? p.Name).ToListAsync(cancellation).ConfigureAwait(false),
            "?? in a projection"
        );
        await SameIdsAsync(
                p => (p.Discount ?? 0m) > 1m,
                patrons.Where(p => (p.Discount ?? 0m) > 1m),
                "?? in a predicate",
                cancellation
            )
            .ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Select(p => p.IsActive ? p.Name : "inactive"),
            await patrons.Select(p => p.IsActive ? p.Name : "inactive").ToListAsync(cancellation).ConfigureAwait(false),
            "?: in a projection"
        );
        await SameIdsAsync(
                p => (p.Rank == null ? 0 : 1) == 0,
                patrons.Where(p => (p.Rank == null ? 0 : 1) == 0),
                "?: in a predicate",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => string.IsNullOrEmpty(p.Nickname),
                patrons.Where(p => string.IsNullOrEmpty(p.Nickname)),
                "string.IsNullOrEmpty",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => !string.IsNullOrEmpty(p.Alias),
                patrons.Where(p => !string.IsNullOrEmpty(p.Alias)),
                "! string.IsNullOrEmpty",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => string.Equals(p.Name, "Eve", StringComparison.Ordinal),
                patrons.Where(p => p.Name.Equals("Eve")),
                "string.Equals(string)",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(p => p.Age.Equals(36), patrons.Where(p => p.Age.Equals(36)), "int.Equals(int)", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => string.Equals(p.Nickname, p.Alias, StringComparison.Ordinal),
                patrons.Where(p => string.Equals(p.Nickname, p.Alias)),
                "static string.Equals over two nullable columns",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => p.Id.Equals((object)id),
                patrons.Where(p => p.Id.Equals((object)id)),
                "object.Equals(object) of the receiver's type",
                cancellation
            )
            .ConfigureAwait(false);
    }

    public static async Task Arithmetic_and_aggregates(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using MeasureShop shop = await MeasureShop.SeedAsync(scope, cancellation).ConfigureAwait(false);
        IQueryable<Measure> measures = shop.Measures.OrderBy(m => m.Id);
        IReadOnlyList<Measure> rows = MeasureShop.Rows;
        int two = 2;

        QueryOracle.SameOrder(
            rows.Select(m => m.Count / two),
            await measures.Select(m => m.Count / two).ToListAsync(cancellation).ConfigureAwait(false),
            "integer division by a parameter truncates toward zero"
        );
        QueryOracle.SameOrder(
            rows.Select(m => m.Count / 5),
            await measures.Select(m => m.Count / 5).ToListAsync(cancellation).ConfigureAwait(false),
            "integer division by a constant"
        );
        int sum = await shop.Measures.SumAsync(m => m.Count, cancellation).ConfigureAwait(false);
        Check.Equal(rows.Sum(m => m.Count), sum, "Sum over int");
        int empty = await shop.Measures.Where(m => m.Id > 99).SumAsync(m => m.Count, cancellation).ConfigureAwait(false);
        Check.Equal(0, empty, "Sum over no rows");
        double average = await shop.Measures.AverageAsync(m => m.Count, cancellation).ConfigureAwait(false);
        Check.Equal(rows.Average(m => m.Count), average, "Average over int is a double");
        QueryOracle.SameOrder(
            rows.Select(m => m.Count > 6),
            await measures.Select(m => m.Count > 6).ToListAsync(cancellation).ConfigureAwait(false),
            "a projected comparison reads as bool"
        );

        // MySQL keeps 30 fractional digits of a decimal(65,28) division or AVG, read back at 28: C#'s value exactly.
        // PostgreSQL's numeric division keeps fewer, so there the values agree to 15 places.
        decimal nine = 9m;
        List<decimal> divided = await measures.Select(m => m.Amount / nine).ToListAsync(cancellation).ConfigureAwait(false);
        decimal mean = await shop.Measures.AverageAsync(m => m.Amount, cancellation).ConfigureAwait(false);
        Decimals(scope, rows.Select(m => m.Amount / nine), divided, "a decimal division by a parameter");
        Decimals(scope, [rows.Average(m => m.Amount)], [mean], "Average over decimal");
    }

    public static async Task Trim_removes_csharp_whitespace(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using MeasureShop shop = await MeasureShop.SeedAsync(scope, cancellation).ConfigureAwait(false);
        IQueryable<Measure> measures = shop.Measures.OrderBy(m => m.Id);
        IReadOnlyList<Measure> rows = MeasureShop.Rows;

        QueryOracle.SameOrder(
            rows.Select(m => m.Text.Trim()),
            await measures.Select(m => m.Text.Trim()).ToListAsync(cancellation).ConfigureAwait(false),
            "Trim() removes every character C#'s Trim() removes"
        );
        QueryOracle.SameOrder(
            rows.Where(m => m.Text.Trim() == "x").Select(m => m.Id),
            await measures.Where(m => m.Text.Trim() == "x").Select(m => m.Id).ToListAsync(cancellation).ConfigureAwait(false),
            "Trim() in a predicate"
        );
    }

    public static async Task Collections_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int[] ids = [1, 3, 99];
        List<int> list = [2, 4];
        HashSet<int> set = [5, 6];
        IEnumerable<int> sequence = new List<int> { 1, 6 };
        List<Status> levels = [Status.Gold, Status.None];
        List<Status> tiers = [Status.Silver];
        Status[] levelArray = [Status.Bronze];
        int[] none = [];
        int?[] withNull = [1, null];
        Status?[] ranks = [Status.Gold, null];
        Mood?[] moods = [Mood.Busy];
        int[]? missing = null;

        await SameIdsAsync(p => ids.Contains(p.Id), patrons.Where(p => ids.Contains(p.Id)), "int[]", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(p => list.Contains(p.Id), patrons.Where(p => list.Contains(p.Id)), "List<int>", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(p => set.Contains(p.Id), patrons.Where(p => set.Contains(p.Id)), "HashSet<int>", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => sequence.Contains(p.Id),
                patrons.Where(p => sequence.Contains(p.Id)),
                "IEnumerable<int>",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => levels.Contains(p.Level),
                patrons.Where(p => levels.Contains(p.Level)),
                "a list of integer enums",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => tiers.Contains(p.Tier),
                patrons.Where(p => tiers.Contains(p.Tier)),
                "a list of text enums",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => levelArray.Contains(p.Level),
                patrons.Where(p => levelArray.Contains(p.Level)),
                "an enum array",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(p => none.Contains(p.Id), patrons.Where(p => none.Contains(p.Id)), "an empty array", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => !none.Contains(p.Id),
                patrons.Where(p => !none.Contains(p.Id)),
                "! over an empty array",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => withNull.Contains(p.Id),
                patrons.Where(p => withNull.Contains(p.Id)),
                "a nullable array holding null",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => ranks.Contains(p.Rank),
                patrons.Where(p => ranks.Contains(p.Rank)),
                "a nullable enum array holding null over a nullable column",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => moods.Contains(p.Mood),
                patrons.Where(p => moods.Contains(p.Mood)),
                "an array against a column of a PostgreSQL enum type",
                cancellation
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                () => patrons.Where(p => missing!.Contains(p.Id)).ToListAsync(cancellation),
                "a null collection"
            )
            .ConfigureAwait(false);
    }

    private static void Decimals(ServerScope scope, IEnumerable<decimal> expected, IEnumerable<decimal> actual, string what)
    {
        if (scope.By(postgres: false, mysql: true, sqlserver: false))
        {
            QueryOracle.SameOrder(expected, actual, what);
            return;
        }
        decimal[] wanted = [.. expected];
        decimal[] got = [.. actual];
        Check.True(
            wanted.Length == got.Length && wanted.Zip(got).All(pair => Math.Abs(pair.First - pair.Second) < 1e-15m),
            $"{what}: expected [{string.Join(", ", wanted)}], actual [{string.Join(", ", got)}]"
        );
    }

    private static async Task SameIdsAsync(
        Func<Patron, bool> expected,
        IQueryable<Patron> query,
        string what,
        CancellationToken cancellation
    )
    {
        List<Patron> rows = await query.ToListAsync(cancellation).ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Where(expected).Select(p => p.Id), rows.Select(p => p.Id), what);
    }

    private static async Task WrongKindAsync(IQueryable<Patron> query, string column, string what, CancellationToken cancellation)
    {
        ArgumentException error = await Check
            .ThrowsAsync<ArgumentException>(() => query.ToListAsync(cancellation), $"{what} against {column}")
            .ConfigureAwait(false);
        Check.True(
            error.Message.StartsWith(column + ":", StringComparison.Ordinal),
            $"the message names {column}: {error.Message}"
        );
    }
}
#endif
