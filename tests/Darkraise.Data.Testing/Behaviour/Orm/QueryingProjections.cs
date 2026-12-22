#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Projections read back from the server, each against the same projection of QuerySeed.Rows in LINQ to Objects
// (spec §3.11). Every query orders by the unique key, so results compare in order. Anonymous and initializer
// projections build expression nodes the trimmer cannot follow, so each family sits in one suppressed method (A28).
public static class QueryingProjections
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    private static IEnumerable<Patron> Ordered(QueryOracle oracle) => Rows.Select(oracle.Stored).OrderBy(p => p.Id);

    public static async Task Constructor_projections_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons.OrderBy(p => p.Id);

        List<Patron> entities = await patrons.ToListAsync(cancellation).ConfigureAwait(false);
        SameEntities(oracle, entities, "the entity");
        foreach (Patron entity in entities)
            Check.Equal(EntityState.Unchanged, shop.Entry(entity).State, $"the state of Patron {entity.Id}");
        List<Patron> identity = await patrons.Select(p => p).ToListAsync(cancellation).ConfigureAwait(false);
        Check.True(identity.SequenceEqual(entities), "Select(p => p) returns the instances the context tracks");

        await SameAsync(patrons, p => p.IsActive, p => p.IsActive, "bool", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => (bool?)p.IsActive, p => p.IsActive, "bool?", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Qty, p => p.Qty, "short", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => (short?)p.Qty, p => p.Qty, "short?", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Age, p => p.Age, "int", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => (int?)p.Age, p => p.Age, "int?", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Points, p => p.Points, "long", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => (long?)p.Points, p => p.Points, "long?", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Ratio, p => p.Ratio, "float", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => (float?)p.Ratio, p => p.Ratio, "float?", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Score, p => p.Score, "double", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => (double?)p.Score, p => p.Score, "double?", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Balance, p => p.Balance, "decimal", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Discount, p => p.Discount, "decimal?", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.ExternalId, p => p.ExternalId, "Guid", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => (Guid?)p.ExternalId, p => p.ExternalId, "Guid?", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Name, p => p.Name, "string", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Nickname, p => p.Nickname, "string holding NULL", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Level, p => p.Level, "enum stored as integer", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => (Status?)p.Level, p => p.Level, "nullable enum stored as integer", cancellation)
            .ConfigureAwait(false);
        await SameAsync(patrons, p => p.Rank, p => p.Rank, "nullable enum holding NULL", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => p.Tier, p => p.Tier, "enum stored as text", cancellation).ConfigureAwait(false);
        await SameAsync(patrons, p => (Status?)p.Tier, p => p.Tier, "nullable enum stored as text", cancellation)
            .ConfigureAwait(false);
        await SameAsync(patrons, p => p.Mood, p => p.Mood, "named nullable enum", cancellation).ConfigureAwait(false);

        foreach ((string what, Expression<Func<Patron, DateTime>> column, Func<Patron, DateTime> oracleColumn) in Timestamps())
        {
            List<DateTime> read = await patrons.Select(column).ToListAsync(cancellation).ConfigureAwait(false);
            QueryOracle.SameOrder(Ordered(oracle).Select(oracleColumn).Select(Exact), read.Select(Exact), what);
        }
        List<DateTime?> nullableStamps = await patrons
            .Select(p => (DateTime?)p.Stamp)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(
            Ordered(oracle).Select(p => Exact(p.Stamp)),
            nullableStamps.Select(stamp => Exact(stamp!.Value)),
            "DateTime? from a timestamp"
        );

        List<byte[]?> photos = await patrons.Select(p => p.Photo).ToListAsync(cancellation).ConfigureAwait(false);
        QueryOracle.SameOrder(Ordered(oracle).Select(p => Hex(p.Photo)), photos.Select(Hex), "byte[] holding NULL");

        QueryOracle.SameOrder(
            Ordered(oracle).Select(p => new PatronRecord(p.Id, p.Name, p.Discount, p.Tier, p.Mood)),
            await patrons
                .Select(p => new PatronRecord(p.Id, p.Name, p.Discount, p.Tier, p.Mood))
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "a record"
        );
        List<PatronDto> dtos = await patrons
            .Select(p => new PatronDto(p.Id, p.Nickname, p.Rank, p.Points))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(
            Ordered(oracle).Select(p => (p.Id, p.Nickname, p.Rank, p.Points)),
            dtos.Select(d => (d.Id, d.Nickname, d.Rank, d.Points)),
            "a constructor DTO"
        );

        await NullIntoValueAsync(patrons.Select(p => p.Discount!.Value), "the result from p.Discount.Value", cancellation)
            .ConfigureAwait(false);
        await NullIntoValueAsync(patrons.Select(p => p.Nickname!.Length), "the result from p.Nickname.Length", cancellation)
            .ConfigureAwait(false);
        await NullIntoValueAsync(
                patrons.Select(p => new LengthDto(p.Nickname!.Length)),
                "LengthDto(length) from p.Nickname.Length",
                cancellation
            )
            .ConfigureAwait(false);
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "Anonymous projections bind the constructor the query tree references (spec §3.11)."
    )]
    public static async Task Anonymous_projections_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons.OrderBy(p => p.Id);

        QueryOracle.SameOrder(
            Ordered(oracle)
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    Twice = p.Age * 2,
                    p.Discount,
                    p.Tier,
                    p.Mood,
                }),
            await patrons
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    Twice = p.Age * 2,
                    p.Discount,
                    p.Tier,
                    p.Mood,
                })
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "an anonymous type"
        );
        QueryOracle.SameOrder(
            Ordered(oracle)
                .Select(p => new
                {
                    p.Id,
                    Inner = new
                    {
                        p.Nickname,
                        p.Rank,
                        p.Balance,
                    },
                }),
            await patrons
                .Select(p => new
                {
                    p.Id,
                    Inner = new
                    {
                        p.Nickname,
                        p.Rank,
                        p.Balance,
                    },
                })
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "a nested anonymous type"
        );

        var holding = await patrons.Select(p => new { Patron = p, p.Age }).ToListAsync(cancellation).ConfigureAwait(false);
        SameEntities(oracle, [.. holding.Select(h => h.Patron)], "the entity inside an anonymous type");
        QueryOracle.SameOrder(Ordered(oracle).Select(p => p.Age), holding.Select(h => h.Age), "the value beside the entity");
        foreach (var item in holding)
            Check.Equal(EntityState.Unchanged, shop.Entry(item.Patron).State, $"the state of Patron {item.Patron.Id}");
        List<Patron> again = await patrons.ToListAsync(cancellation).ConfigureAwait(false);
        Check.True(
            again.SequenceEqual(holding.Select(h => h.Patron)),
            "a later query returns the instances the projection tracked"
        );
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "Initializer projections bind the setters the query tree references (spec §3.11)."
    )]
    public static async Task Initializer_projections_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons.OrderBy(p => p.Id);

        List<PatronView> views = await patrons
            .Select(p => new PatronView
            {
                Id = p.Id,
                Name = p.Name,
                Level = p.Level,
                Tier = p.Tier,
                Rank = p.Rank,
                Mood = p.Mood,
                Discount = p.Discount,
                Created = p.Created,
                Photo = p.Photo,
            })
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(
            Ordered(oracle)
                .Select(p => (p.Id, p.Name, p.Level, p.Tier, p.Rank, p.Mood, p.Discount, Exact(p.Created), Hex(p.Photo))),
            views.Select(v => (v.Id, v.Name, v.Level, v.Tier, v.Rank, v.Mood, v.Discount, Exact(v.Created), Hex(v.Photo))),
            "an initializer DTO with plain and nullable enum properties"
        );

        List<PatronView> partial = await patrons
            .Select(p => new PatronView { Id = p.Id, Mood = p.Mood })
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(
            Ordered(oracle).Select(p => (p.Id, p.Mood, "")),
            partial.Select(v => (v.Id, v.Mood, v.Name)),
            "an initializer DTO setting two properties"
        );
    }

    private static IEnumerable<(string, Expression<Func<Patron, DateTime>>, Func<Patron, DateTime>)> Timestamps() =>
        [
            ("DateTime from timestamp with time zone", p => p.Created, p => p.Created),
            ("DateTime from timestamp without time zone", p => p.Stamp, p => p.Stamp),
            ("DateTime from date", p => p.Day, p => p.Day),
        ];

    private static async Task SameAsync<T>(
        IQueryable<Patron> patrons,
        Expression<Func<Patron, T>> selector,
        Func<Patron, T> oracle,
        string what,
        CancellationToken cancellation
    ) =>
        QueryOracle.SameOrder(
            Rows.OrderBy(p => p.Id).Select(oracle),
            await patrons.Select(selector).ToListAsync(cancellation).ConfigureAwait(false),
            what
        );

    private static async Task NullIntoValueAsync<T>(IQueryable<T> query, string member, CancellationToken cancellation)
    {
        InvalidOperationException error = await Check
            .ThrowsAsync<InvalidOperationException>(() => query.ToListAsync(cancellation), member)
            .ConfigureAwait(false);
        Check.Equal(member + ": the column holds NULL and the target cannot.", error.Message, "the NULL message");
    }

    // Every mapped column of each entity against its seeded row, in key order.
    private static void SameEntities(QueryOracle oracle, IReadOnlyList<Patron> entities, string what)
    {
        QueryOracle.SameOrder(Ordered(oracle).Select(Columns), entities.Select(Columns), what);
    }

    private static string Columns(Patron p) =>
        string.Join(
            "|",
            p.Id,
            p.Name,
            p.Nickname ?? "NULL",
            p.Alias ?? "NULL",
            p.Age,
            p.Qty,
            p.Points,
            Number(p.Balance),
            p.Discount is { } discount ? Number(discount) : "NULL",
            p.Score.ToString("R", CultureInfo.InvariantCulture),
            p.Ratio.ToString("R", CultureInfo.InvariantCulture),
            p.IsActive,
            p.Level,
            p.Tier,
            p.Rank?.ToString() ?? "NULL",
            p.Mood?.ToString() ?? "NULL",
            Exact(p.Created),
            Exact(p.Stamp),
            Exact(p.Day),
            p.Units,
            p.Doc,
            p.Email,
            p.ExternalId,
            Hex(p.Photo)
        );

    // numeric(12,2) reads 10.5 back as 10.50: compare without trailing zeros.
    private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    // DateTime equality ignores Kind: the ticks and the Kind together.
    private static string Exact(DateTime value) => $"{value.Ticks}/{value.Kind}";

    private static string Hex(byte[]? bytes) => bytes is null ? "NULL" : Convert.ToHexString(bytes);

    private sealed record PatronRecord(int Id, string Name, decimal? Discount, Status Tier, Mood? Mood);

    private sealed class PatronDto(int id, string? nickname, Status? rank, long points)
    {
        public int Id { get; } = id;

        public string? Nickname { get; } = nickname;

        public Status? Rank { get; } = rank;

        public long Points { get; } = points;
    }

    private sealed class LengthDto(int length)
    {
        public int Length { get; } = length;
    }

    private sealed class PatronView
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public Status Level { get; set; }

        public Status Tier { get; set; }

        public Status? Rank { get; set; }

        public Mood? Mood { get; set; }

        public decimal? Discount { get; set; }

        public DateTime Created { get; set; }

        public byte[]? Photo { get; set; }
    }
}
#endif
