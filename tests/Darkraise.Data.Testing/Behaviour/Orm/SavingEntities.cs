#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
namespace Darkraise.Data.Testing.Behaviour.Orm;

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

/// <summary>A principal with a generated key and a defaulted column.</summary>
public sealed class Author
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public DateTime Joined { get; set; }

    public List<Post> Posts { get; set; } = [];
}

/// <summary>A dependent with a generated key, a defaulted text column and a defaulted integer.</summary>
public sealed class Post
{
    public int Id { get; set; }

    public int AuthorId { get; set; }

    public Author Author { get; set; } = null!;

    public string Title { get; set; } = "";

    public string? Summary { get; set; }

    public int Stars { get; set; }
}

/// <summary>The context of the saving rows; each row creates the tables it uses in its own scope.</summary>
public sealed class SavingContext(DbContextOptions<SavingContext> options) : DbContext(options)
{
    public DbSet<Note> Note => Set<Note>();

    public DbSet<Tag> Tag => Set<Tag>();

    public DbSet<Stamp> Stamp => Set<Stamp>();

    public DbSet<Coded> Coded => Set<Coded>();

    public DbSet<DefaultsOnly> DefaultsOnly => Set<DefaultsOnly>();

    public DbSet<Link> Link => Set<Link>();

    public DbSet<Author> Author => Set<Author>();

    public DbSet<Post> Post => Set<Post>();

    // The default texts only mark the columns read back: each row writes its own DDL.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Note>(note => note.Property(n => n.Created).HasDefaultValueSql("now()"));
        modelBuilder.Entity<Tag>(tag => tag.Property(t => t.Id).ValueGeneratedOnAdd());
        modelBuilder.Entity<Stamp>(stamp =>
        {
            stamp.Property(s => s.Id).ValueGeneratedNever();
            // MySQL's model rules want a default on a column the database generates.
            stamp.Property(s => s.Version).ValueGeneratedOnAddOrUpdate().HasDefaultValueSql("1");
            // SQL Server reads the values of a table with triggers back after them; the others ignore the declaration.
            stamp.ToTable(table => table.HasTrigger("drt_bump"));
        });
        modelBuilder.Entity<Coded>(coded => coded.Property(c => c.Id).ValueGeneratedNever());
        modelBuilder.Entity<DefaultsOnly>(defaults => defaults.Property(d => d.Created).HasDefaultValueSql("now()"));
        // The names form: the anonymous-type form raises IL2026 in the NativeAOT host.
        modelBuilder.Entity<Link>(link => link.HasKey(nameof(Orm.Link.A), nameof(Orm.Link.B)));
        modelBuilder.Entity<Author>(author => author.Property(a => a.Joined).HasDefaultValueSql("now()"));
        modelBuilder.Entity<Post>(post =>
        {
            post.Property(p => p.Summary).HasDefaultValueSql("'none'");
            post.Property(p => p.Stars).HasDefaultValueSql("5");
        });
    }
}
#endif
