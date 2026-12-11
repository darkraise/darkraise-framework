namespace Darkraise.Data.Testing.Query;

/// <summary>A keyless entity type read from the view <c>book_stats</c>.</summary>
public sealed class BookStat
{
    public string Title { get; set; } = "";

    public int Copies { get; set; }
}

/// <summary>A keyless entity type with no table or view, read only through raw SQL.</summary>
public sealed class Unmapped
{
    public string Name { get; set; } = "";
}

/// <summary>An ad hoc row type, in no model, read by <c>SqlQuery</c>.</summary>
public sealed class TitleYear
{
    public string Title { get; set; } = "";

    public int Year { get; set; }
}

#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
/// <summary>The raw SQL tests' context: the query tests' tables plus the keyless types.</summary>
public sealed class RawBookContext(DbContextOptions options) : DbContext(options)
{
#if DATA_DRIVER_POSTGRES
    private const string OfflineConnection = "Host=localhost;Username=none;Database=none";
#endif

    public DbSet<Patron> Patrons => Set<Patron>();

    public DbSet<Visit> Visits => Set<Visit>();

    public DbSet<BookStat> BookStats => Set<BookStat>();

#if DATA_DRIVER_POSTGRES
    /// <summary>A context over a source it never connects to, for model and translation tests.</summary>
    public static RawBookContext Offline() =>
        new(new DbContextOptionsBuilder<RawBookContext>().UsePostgres(OfflineConnection).Options);
#endif

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        QueryShop.ConfigureTables(modelBuilder, Options.Provider?.ProductName == "MySQL");
        modelBuilder.Entity<BookStat>(stat =>
        {
            stat.HasNoKey().ToView("book_stats");
            stat.Property(s => s.Title).HasColumnName("title_text");
        });
        modelBuilder.Entity<Unmapped>().HasNoKey().ToView(null);
    }
}
#endif
