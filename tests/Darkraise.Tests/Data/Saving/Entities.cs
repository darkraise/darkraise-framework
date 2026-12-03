using Darkraise.Data;

namespace Darkraise.Tests.Data.Saving;

public sealed class Note
{
    public int Id { get; set; }

    public string Body { get; set; } = "";

    public DateTime Created { get; set; }
}

public sealed class Tag
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class Pair
{
    public int A { get; set; }

    public int B { get; set; }

    public string Value { get; set; } = "";
}

public sealed class Stamp
{
    public int Id { get; set; }

    public string Label { get; set; } = "";

    public long Version { get; set; }
}

public sealed class DefaultsOnly
{
    public int Id { get; set; }

    public DateTime Created { get; set; }
}

public sealed class Blob
{
    public int Id { get; set; }

    public byte[] Data { get; set; } = [];
}

public sealed class Link
{
    public int A { get; set; }

    public int B { get; set; }
}

public enum Mood
{
    Calm = 1,
    Cross = 2,
}

public sealed class Mooded
{
    public int Id { get; set; }

    public Mood Mood { get; set; }

    public DateTime Plain { get; set; }

    public DateTime Day { get; set; }
}

public sealed class Coded
{
    public string? Code { get; set; }

    public string Name { get; set; } = "";
}

public sealed class Touchy
{
    private string body = "";

    public int Id { get; set; }

    public string Body
    {
        get => body;
        set => body = value == "boom" ? throw new InvalidOperationException("Touchy.Body refuses boom.") : value;
    }
}

public sealed class SavingContext(DbContextOptions options) : DbContext(options)
{
    public const string ConnectionString = "Host=localhost;Username=u;Password=p";

    public DbSet<Note> Note => Set<Note>();

    public DbSet<Tag> Tag => Set<Tag>();

    public DbSet<Pair> Pair => Set<Pair>();

    public DbSet<Stamp> Stamp => Set<Stamp>();

    public DbSet<DefaultsOnly> DefaultsOnly => Set<DefaultsOnly>();

    public DbSet<Blob> Blob => Set<Blob>();

    public DbSet<Link> Link => Set<Link>();

    public DbSet<Mooded> Mooded => Set<Mooded>();

    public DbSet<Coded> Coded => Set<Coded>();

    public DbSet<Touchy> Touchy => Set<Touchy>();

    public static DbContextOptions<SavingContext> Postgres() =>
        new DbContextOptionsBuilder<SavingContext>().UsePostgres(ConnectionString).Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Note>(note => note.Property(n => n.Created).HasDefaultValueSql("now()"));
        modelBuilder.Entity<Tag>(tag => tag.Property(t => t.Id).ValueGeneratedOnAdd());
        modelBuilder.Entity<Pair>(pair => pair.HasKey(p => new { p.A, p.B }));
        modelBuilder.Entity<Stamp>(stamp =>
        {
            stamp.Property(s => s.Id).ValueGeneratedNever();
            stamp.Property(s => s.Version).ValueGeneratedOnAddOrUpdate();
        });
        modelBuilder.Entity<DefaultsOnly>(defaults => defaults.Property(d => d.Created).HasDefaultValueSql("now()"));
        modelBuilder.Entity<Link>(link => link.HasKey(l => new { l.A, l.B }));
        modelBuilder.Entity<Mooded>(mooded =>
        {
            mooded.Property(m => m.Id).ValueGeneratedNever();
            mooded.Property(m => m.Mood).HasConversion<string>();
            mooded.Property(m => m.Plain).HasColumnType("timestamp without time zone");
            mooded.Property(m => m.Day).HasColumnType("date");
        });
        modelBuilder.Entity<Coded>(coded => coded.HasKey(c => c.Code));
    }
}
