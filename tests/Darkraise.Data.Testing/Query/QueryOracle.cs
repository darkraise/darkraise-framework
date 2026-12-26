#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.Testing.Behaviour.Orm;
#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Behaviour.Postgres;
#endif

namespace Darkraise.Data.Testing.Query;

/// <summary>
/// A server scope holding <see cref="QueryShop"/>'s <c>Patrons</c> table seeded with <see cref="QuerySeed.Rows"/>, and the
/// comparisons of the server query tests (spec §3.11): as a multiset, in order, and by count and membership for an
/// unordered <c>First</c> or <c>Take</c>.
/// </summary>
public sealed class QueryOracle : IAsyncDisposable
{
    private const string PatronsTable =
        "\"Patrons\" (\"Id\" integer PRIMARY KEY, \"Name\" text NOT NULL, \"Nickname\" text, \"Alias\" text, "
        + "\"Age\" integer NOT NULL, \"Qty\" smallint NOT NULL, \"Points\" bigint NOT NULL, "
        + "\"Balance\" numeric(12,2) NOT NULL, \"Discount\" numeric(12,2), \"Score\" double precision NOT NULL, "
        + "\"Ratio\" real NOT NULL, \"IsActive\" boolean NOT NULL, \"Level\" integer NOT NULL, "
        + "\"Tier\" character varying(20) NOT NULL, \"Rank\" integer, \"Mood\" mood, "
        + "\"Created\" timestamp with time zone NOT NULL, \"Stamp\" timestamp without time zone NOT NULL, "
        + "\"Day\" date NOT NULL, \"Units\" numeric NOT NULL, \"Doc\" jsonb NOT NULL, \"Email\" citext NOT NULL, "
        + "\"ExternalId\" uuid NOT NULL, \"Photo\" bytea)";

    // MySQL has no named enum type, citext or uuid: an ENUM column, a case-insensitive, accent-sensitive collation and
    // char(36) stand in for them; every DateTime column is datetime(6) (decision 6) and Units an int. Doc is longtext:
    // MySQL compares a json column as a document, so the module refuses equality and DISTINCT over one (A30).
    private const string MySqlPatronsTable =
        "`Patrons` (`Id` int PRIMARY KEY, `Name` longtext NOT NULL, `Nickname` longtext, `Alias` longtext, "
        + "`Age` int NOT NULL, `Qty` smallint NOT NULL, `Points` bigint NOT NULL, "
        + "`Balance` decimal(12,2) NOT NULL, `Discount` decimal(12,2), `Score` double NOT NULL, "
        + "`Ratio` float NOT NULL, `IsActive` tinyint(1) NOT NULL, `Level` int NOT NULL, "
        + "`Tier` varchar(20) NOT NULL, `Rank` int, `Mood` enum('Calm','Busy'), "
        + "`Created` datetime(6) NOT NULL, `Stamp` datetime(6) NOT NULL, "
        + "`Day` datetime(6) NOT NULL, `Units` int NOT NULL, `Doc` longtext NOT NULL, "
        + "`Email` varchar(255) COLLATE utf8mb4_0900_as_ci NOT NULL, `ExternalId` char(36) NOT NULL, `Photo` longblob)";

    // SQL Server has no enum type or citext: a varchar and a case-insensitive, accent-sensitive collation stand in for
    // them; every DateTime column is datetime2, which holds UTC as on MySQL, and Doc is compared as text.
    private const string SqlServerPatronsTable =
        "[Patrons] ([Id] int PRIMARY KEY, [Name] nvarchar(max) NOT NULL, [Nickname] nvarchar(max), [Alias] nvarchar(max), "
        + "[Age] int NOT NULL, [Qty] smallint NOT NULL, [Points] bigint NOT NULL, "
        + "[Balance] decimal(12,2) NOT NULL, [Discount] decimal(12,2), [Score] float NOT NULL, "
        + "[Ratio] real NOT NULL, [IsActive] bit NOT NULL, [Level] int NOT NULL, "
        + "[Tier] varchar(20) NOT NULL, [Rank] int, [Mood] varchar(20), "
        + "[Created] datetime2(7) NOT NULL, [Stamp] datetime2(7) NOT NULL, "
        + "[Day] datetime2(7) NOT NULL, [Units] int NOT NULL, [Doc] nvarchar(max) NOT NULL, "
        + "[Email] nvarchar(255) COLLATE Latin1_General_100_CI_AS NOT NULL, [ExternalId] uniqueidentifier NOT NULL, "
        + "[Photo] varbinary(max))";

    private QueryOracle(ServerScope scope) => Scope = scope;

    /// <summary>The scope the table is in.</summary>
    public ServerScope Scope { get; }

#if DATA_DRIVER_POSTGRES
    /// <summary>The PostgreSQL schema the table is in, for the PostgreSQL-only rows.</summary>
    public SchemaScope PostgresScope => ((PostgresServerScope)Scope).Schema;
#endif

    /// <summary>Creates the scope, PostgreSQL's <c>mood</c> enum type and the table, and inserts every seeded row.</summary>
    public static async Task<QueryOracle> CreateAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        var oracle = new QueryOracle(await ServerScope.OpenAsync(server, cancellationToken).ConfigureAwait(false));
        try
        {
            ServerScope scope = oracle.Scope;
            if (scope.By(postgres: true, mysql: false, sqlserver: false))
                await scope.ExecuteAsync("CREATE TYPE mood AS ENUM ('Calm', 'Busy')", cancellationToken).ConfigureAwait(false);
            string table = scope.Ddl(PatronsTable, MySqlPatronsTable, SqlServerPatronsTable);
            await scope.ExecuteAsync($"CREATE TABLE {table}", cancellationToken).ConfigureAwait(false);
            await using QueryShop seeding = oracle.Context();
            // MySQL's datetime(6) and SQL Server's datetime2 columns hold UTC: the unspecified seed values go in as the same wall clock.
            seeding.Patrons.AddRange(QuerySeed.Rows.Select(oracle.Stored));
            int saved = await seeding.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            Check.Equal(QuerySeed.Rows.Count, saved, "seeded rows");
        }
        catch
        {
            await oracle.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return oracle;
    }

    /// <summary>
    /// The Kind a DateTime read from <c>Stamp</c> or <c>Day</c> has: Unspecified from PostgreSQL's <c>timestamp</c> and
    /// <c>date</c>, Utc from MySQL's <c>datetime(6)</c> and SQL Server's <c>datetime2</c>.
    /// </summary>
    public DateTimeKind WallClockKind =>
        Scope.By(postgres: DateTimeKind.Unspecified, mysql: DateTimeKind.Utc, sqlserver: DateTimeKind.Utc);

    /// <summary>A copy of a seeded row as the server stores and reads it back: <see cref="WallClockKind"/> on its wall clocks.</summary>
    public Patron Stored(Patron row)
    {
        Patron copy = Copy(row);
        copy.Stamp = DateTime.SpecifyKind(copy.Stamp, WallClockKind);
        copy.Day = DateTime.SpecifyKind(copy.Day, WallClockKind);
        return copy;
    }

    /// <summary>A new context over the schema.</summary>
    public QueryShop Context() => new(Scope.Options<QueryShop>());

    /// <summary>A copy of a seeded row, so a context never tracks the shared seed instances.</summary>
    public static Patron Copy(Patron row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new Patron
        {
            Id = row.Id,
            Name = row.Name,
            Nickname = row.Nickname,
            Alias = row.Alias,
            Age = row.Age,
            Qty = row.Qty,
            Points = row.Points,
            Balance = row.Balance,
            Discount = row.Discount,
            Score = row.Score,
            Ratio = row.Ratio,
            IsActive = row.IsActive,
            Level = row.Level,
            Tier = row.Tier,
            Rank = row.Rank,
            Mood = row.Mood,
            Created = row.Created,
            Stamp = row.Stamp,
            Day = row.Day,
            Units = row.Units,
            Doc = row.Doc,
            Email = row.Email,
            ExternalId = row.ExternalId,
            Photo = row.Photo is null ? null : [.. row.Photo],
        };
    }

    /// <summary>The same elements, each as many times, in any order: a query whose order is not total.</summary>
    public static void SameRows<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what)
    {
        T[] wanted = [.. expected];
        List<T> remaining = [.. actual];
        string got = Describe(remaining);
        if (remaining.Count != wanted.Length || !wanted.All(remaining.Remove))
            throw new BehaviourFailedException($"{what}: expected {Describe(wanted)} in any order, actual {got}");
    }

    /// <summary>The same elements in the same order: a query ordered by a unique key last.</summary>
    public static void SameOrder<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what)
    {
        T[] wanted = [.. expected];
        T[] got = [.. actual];
        if (!wanted.SequenceEqual(got))
            throw new BehaviourFailedException($"{what}: expected {Describe(wanted)}, actual {Describe(got)}");
    }

    /// <summary><paramref name="count"/> distinct elements, each one of <paramref name="candidates"/>: an unordered <c>Take</c>.</summary>
    public static void Within<T>(IEnumerable<T> candidates, int count, IEnumerable<T> actual, string what)
    {
        T[] got = [.. actual];
        HashSet<T> allowed = [.. candidates];
        if (got.Length != count || got.Distinct().Count() != count || !got.All(allowed.Contains))
            throw new BehaviourFailedException($"{what}: expected {count} of {Describe(allowed)}, actual {Describe(got)}");
    }

    public ValueTask DisposeAsync() => Scope.DisposeAsync();

    private static string Describe<T>(IEnumerable<T> items) => "[" + string.Join(", ", items) + "]";
}
#endif
