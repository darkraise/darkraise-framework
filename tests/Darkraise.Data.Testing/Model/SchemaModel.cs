namespace Darkraise.Data.Testing.Model;

/// <summary>A shelf: an identity key, a <see cref="Guid"/> the database generates and a unique name.</summary>
public sealed class Shelf
{
    public int Id { get; set; }

    public Guid Ref { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>A loan of one copy from a shelf, keyed by both.</summary>
public sealed class Loan
{
    public int ShelfId { get; set; }

    public int Copy { get; set; }

    public DateTime Due { get; set; }
}

/// <summary>A keyless entity type with a table.</summary>
public sealed class Note
{
    public string Text { get; set; } = "";
}

/// <summary>
/// The ensure operations' context. Its tables are unqualified, so they are created and found in the first schema of
/// the connection's <c>search_path</c>: a test scopes them by the connection string of its options.
/// </summary>
public class SchemaContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<Shelf> Shelves => Set<Shelf>();

    public DbSet<Loan> Loans => Set<Loan>();

    public DbSet<Note> Notes => Set<Note>();

    /// <summary>The schema every table is created in; null for the connection's <c>search_path</c>.</summary>
    protected virtual string? Schema => null;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Shelf>(shelf =>
        {
            shelf.ToTable("Shelf", Schema);
            shelf
                .Property(s => s.Ref)
                .ValueGeneratedOnAdd()
                .HasDefaultValueSql(Options.Provider?.ProductName == "MySQL" ? "uuid()" : "gen_random_uuid()");
            shelf.HasIndex(s => s.Name).IsUnique();
        });
        modelBuilder.Entity<Loan>(loan =>
        {
            loan.ToTable("Loan", Schema);
            loan.HasKey(nameof(Loan.ShelfId), nameof(Loan.Copy));
            loan.HasIndex(l => l.Due);
        });
        modelBuilder.Entity<Note>().ToTable("Note", Schema).HasNoKey();
    }
}

/// <summary><see cref="SchemaContext"/> with every table in the schema <c>shelves</c>.</summary>
public sealed class NamedSchemaContext(DbContextOptions options) : SchemaContext(options)
{
    /// <inheritdoc/>
    protected override string? Schema => "shelves";
}
