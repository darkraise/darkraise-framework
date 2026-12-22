namespace Darkraise.Data.Testing.Query;

public enum Status
{
    None,
    Bronze,
    Silver,
    Gold,
}

public enum Mood
{
    Calm,
    Busy,
}

/// <summary>The query tests' entity: one property per kind and store type a query reads, compares or casts.</summary>
public sealed class Patron
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Nickname { get; set; }

    public string? Alias { get; set; }

    public int Age { get; set; }

    public short Qty { get; set; }

    public long Points { get; set; }

    public decimal Balance { get; set; }

    public decimal? Discount { get; set; }

    public double Score { get; set; }

    public float Ratio { get; set; }

    public bool IsActive { get; set; }

    public Status Level { get; set; }

    public Status Tier { get; set; }

    public Status? Rank { get; set; }

    public Mood? Mood { get; set; }

    public DateTime Created { get; set; }

    public DateTime Stamp { get; set; }

    public DateTime Day { get; set; }

    public int Units { get; set; }

    public string Doc { get; set; } = "{}";

    public string Email { get; set; } = "";

    public Guid ExternalId { get; set; }

    public byte[]? Photo { get; set; }
}

/// <summary>A second set, for the refusal of a query over two sets.</summary>
public sealed class Visit
{
    public int Id { get; set; }

    public int PatronId { get; set; }
}

#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
/// <summary>The query tests' context.</summary>
public sealed class QueryShop(DbContextOptions options) : DbContext(options)
{
#if DATA_DRIVER_POSTGRES
    private const string OfflineConnection = "Host=localhost;Username=none;Database=none";
#endif

    public DbSet<Patron> Patrons => Set<Patron>();

    public DbSet<Visit> Visits => Set<Visit>();

#if DATA_DRIVER_POSTGRES
    /// <summary>A context over a source it never connects to, for translation and golden tests.</summary>
    public static QueryShop Offline() => new(new DbContextOptionsBuilder<QueryShop>().UsePostgres(OfflineConnection).Options);
#endif

    protected override void OnModelCreating(ModelBuilder modelBuilder) => ConfigureTables(modelBuilder, Options);

    /// <summary>The mapping of <see cref="Patron"/>, shared by every context over the query tests' tables.</summary>
    public static void ConfigureTables(ModelBuilder modelBuilder, DbContextOptions options) =>
        options.By<Action<ModelBuilder>>(ConfigurePostgresTables, ConfigureMySqlTables, ConfigureSqlServerTables)(modelBuilder);

    private static void ConfigurePostgresTables(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Patron>(patron =>
        {
            patron.ToTable("Patrons");
            patron.Property(p => p.Balance).HasColumnType("numeric(12,2)");
            patron.Property(p => p.Discount).HasColumnType("numeric(12,2)");
            patron.Property(p => p.Tier).HasConversion<string>().HasColumnType("character varying(20)");
            patron.Property(p => p.Rank);
            patron.Property(p => p.Mood).HasConversion<string>().HasColumnType("mood");
            patron.Property(p => p.Created).HasColumnType("timestamp with time zone");
            patron.Property(p => p.Stamp).HasColumnType("timestamp without time zone");
            patron.Property(p => p.Day).HasColumnType("date");
            patron.Property(p => p.Units).HasColumnType("numeric");
            patron.Property(p => p.Doc).HasColumnType("jsonb");
            patron.Property(p => p.Email).HasColumnType("citext");
        });

    // QueryOracle's MySQL table: the same columns in MySQL's types.
    private static void ConfigureMySqlTables(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Patron>(patron =>
        {
            patron.ToTable("Patrons");
            patron.Property(p => p.Balance).HasColumnType("decimal(12,2)");
            patron.Property(p => p.Discount).HasColumnType("decimal(12,2)");
            patron.Property(p => p.Tier).HasConversion<string>().HasColumnType("varchar(20)");
            patron.Property(p => p.Rank);
            patron.Property(p => p.Mood).HasConversion<string>().HasColumnType("enum('Calm','Busy')");
            patron.Property(p => p.Doc).HasColumnType("longtext");
            patron.Property(p => p.Email).HasColumnType("varchar(255)").UseCollation("utf8mb4_0900_as_ci");
        });

    // QueryOracle's SQL Server table: the same columns in SQL Server's types.
    private static void ConfigureSqlServerTables(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Patron>(patron =>
        {
            patron.ToTable("Patrons");
            patron.Property(p => p.Balance).HasColumnType("decimal(12,2)");
            patron.Property(p => p.Discount).HasColumnType("decimal(12,2)");
            patron.Property(p => p.Tier).HasConversion<string>().HasColumnType("varchar(20)");
            patron.Property(p => p.Rank);
            patron.Property(p => p.Mood).HasConversion<string>().HasColumnType("varchar(20)");
            patron.Property(p => p.Email).HasColumnType("nvarchar(255)").UseCollation("Latin1_General_100_CI_AS");
        });
}
#endif

/// <summary>The rows the server query tests insert.</summary>
public static class QuerySeed
{
    /// <summary>
    /// Unique keys; NULL in every nullable column of some row; strings holding <c>%</c>, <c>_</c>, <c>\</c>, a tab, a
    /// newline and U+3000; every <see cref="Status"/> value.
    /// </summary>
    public static IReadOnlyList<Patron> Rows { get; } =
    [
        Row(1, "Ada", "a%b", null, 36, Status.Gold, Status.Gold, Status.Gold, Mood.Calm, 1.25m, [1, 2, 3]),
        Row(2, "Bo_b", null, "bob", 17, Status.Silver, Status.Silver, null, null, null, null),
        Row(3, "C\\d", "tab\there", "tab\there", 52, Status.Bronze, Status.Bronze, Status.Bronze, Mood.Busy, 0m, []),
        Row(4, "line\nbreak", "　wide", null, 29, Status.None, Status.None, Status.None, Mood.Busy, 2.5m, [9]),
        Row(5, "Eve", "Eve", "Eve", 36, Status.Gold, Status.Silver, Status.Silver, Mood.Calm, 0.75m, [4, 5]),
        Row(6, "100%", null, null, 61, Status.Bronze, Status.Gold, null, null, null, null),
    ];

    private static Patron Row(
        int id,
        string name,
        string? nickname,
        string? alias,
        int age,
        Status level,
        Status tier,
        Status? rank,
        Mood? mood,
        decimal? discount,
        byte[]? photo
    ) =>
        new()
        {
            Id = id,
            Name = name,
            Nickname = nickname,
            Alias = alias,
            Age = age,
            Qty = (short)(id * 3),
            Points = 1_000L * id * id,
            Balance = 10.5m * id,
            Discount = discount,
            Score = id * 1.5,
            Ratio = id / 4f,
            IsActive = id % 2 == 1,
            Level = level,
            Tier = tier,
            Rank = rank,
            Mood = mood,
            Created = new DateTime(2026, 1, id, 3, 4, 5, DateTimeKind.Utc),
            Stamp = new DateTime(2026, 2, id, 6, 7, 8, DateTimeKind.Unspecified),
            Day = new DateTime(2026, 3, id, 0, 0, 0, DateTimeKind.Unspecified),
            Units = id * 7,
            Doc = $$"""{"n": {{id}}}""",
            Email = $"{name.Length}.Patron{id}@Example.com",
            ExternalId = new Guid(id, 2, 3, [4, 5, 6, 7, 8, 9, 10, 11]),
            Photo = photo,
        };
}
