#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Behaviour.Postgres;

namespace Darkraise.Data.Testing.Query;

/// <summary>
/// A schema holding <see cref="QueryShop"/>'s <c>Patrons</c> table seeded with <see cref="QuerySeed.Rows"/>, and the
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

    private QueryOracle(SchemaScope scope) => Scope = scope;

    /// <summary>The schema the table is in.</summary>
    public SchemaScope Scope { get; }

    /// <summary>Creates the schema, the <c>mood</c> enum type and the table, and inserts every seeded row.</summary>
    public static async Task<QueryOracle> CreateAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        var oracle = new QueryOracle(await SchemaScope.CreateAsync(server, cancellationToken).ConfigureAwait(false));
        try
        {
            string schema = oracle.Scope.Schema;
            await oracle
                .Scope.ExecuteAsync($"CREATE TYPE {schema}.mood AS ENUM ('Calm', 'Busy')", cancellationToken)
                .ConfigureAwait(false);
            await oracle.Scope.ExecuteAsync($"CREATE TABLE {schema}.{PatronsTable}", cancellationToken).ConfigureAwait(false);
            await using QueryShop seeding = oracle.Context();
            seeding.Patrons.AddRange(QuerySeed.Rows.Select(Copy));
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
