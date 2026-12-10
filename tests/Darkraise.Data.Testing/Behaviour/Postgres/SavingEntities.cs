#if DATA_DRIVER_POSTGRES
namespace Darkraise.Data.Testing.Behaviour.Postgres;

public sealed class Cast
{
    public int Id { get; set; }

    public string Document { get; set; } = "";

    public string Name { get; set; } = "";

    public int Whole { get; set; }

    public decimal Price { get; set; }

    public string Label { get; set; } = "";
}

/// <summary>The context of <c>Saving.Cast_columns_round_trip</c>, whose row creates its table in its own schema.</summary>
public sealed class CastContext(DbContextOptions<CastContext> options) : DbContext(options)
{
    public DbSet<Cast> Cast => Set<Cast>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Cast>(cast =>
        {
            cast.Property(c => c.Id).ValueGeneratedNever();
            cast.Property(c => c.Document).HasColumnType("jsonb");
            cast.Property(c => c.Name).HasColumnType("citext");
            cast.Property(c => c.Whole).HasColumnType("numeric(12,2)");
            cast.Property(c => c.Price).HasColumnType("numeric(12,2)");
            cast.Property(c => c.Label).HasColumnType("varchar(20)");
        });
    }
}
#endif
