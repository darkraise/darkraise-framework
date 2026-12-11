#if DATA_DRIVER_POSTGRES
namespace Darkraise.Data.Testing.Behaviour.Postgres;

public sealed class Note
{
    public int Id { get; set; }

    public string Body { get; set; } = "";

    public string Topic { get; set; } = "";

    public DateTime Created { get; set; }
}

public sealed class Tag
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class Stamp
{
    public int Id { get; set; }

    public string Label { get; set; } = "";

    public long Version { get; set; }
}

public sealed class Coded
{
    public int Id { get; set; }

    public string Code { get; set; } = "";
}

public sealed class Cast
{
    public int Id { get; set; }

    public string Document { get; set; } = "";

    public string Name { get; set; } = "";

    public int Whole { get; set; }

    public decimal Price { get; set; }

    public string Label { get; set; } = "";
}

public sealed class DefaultsOnly
{
    public int Id { get; set; }

    public DateTime Created { get; set; }
}

public sealed class Link
{
    public int A { get; set; }

    public int B { get; set; }
}

/// <summary>The context of the saving rows; each row creates the tables it uses in its own schema.</summary>
public sealed class SavingContext(DbContextOptions<SavingContext> options) : DbContext(options)
{
    public DbSet<Note> Note => Set<Note>();

    public DbSet<Tag> Tag => Set<Tag>();

    public DbSet<Stamp> Stamp => Set<Stamp>();

    public DbSet<Coded> Coded => Set<Coded>();

    public DbSet<Cast> Cast => Set<Cast>();

    public DbSet<DefaultsOnly> DefaultsOnly => Set<DefaultsOnly>();

    public DbSet<Link> Link => Set<Link>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Note>(note => note.Property(n => n.Created).HasDefaultValueSql("now()"));
        modelBuilder.Entity<Tag>(tag => tag.Property(t => t.Id).ValueGeneratedOnAdd());
        modelBuilder.Entity<Stamp>(stamp =>
        {
            stamp.Property(s => s.Id).ValueGeneratedNever();
            stamp.Property(s => s.Version).ValueGeneratedOnAddOrUpdate();
        });
        modelBuilder.Entity<Coded>(coded => coded.Property(c => c.Id).ValueGeneratedNever());
        modelBuilder.Entity<Cast>(cast =>
        {
            cast.Property(c => c.Id).ValueGeneratedNever();
            cast.Property(c => c.Document).HasColumnType("jsonb");
            cast.Property(c => c.Name).HasColumnType("citext");
            cast.Property(c => c.Whole).HasColumnType("numeric(12,2)");
            cast.Property(c => c.Price).HasColumnType("numeric(12,2)");
            cast.Property(c => c.Label).HasColumnType("varchar(20)");
        });
        modelBuilder.Entity<DefaultsOnly>(defaults => defaults.Property(d => d.Created).HasDefaultValueSql("now()"));
        // The names form: the anonymous-type form raises IL2026 in the NativeAOT host.
        modelBuilder.Entity<Link>(link => link.HasKey(nameof(Postgres.Link.A), nameof(Postgres.Link.B)));
    }
}
#endif
