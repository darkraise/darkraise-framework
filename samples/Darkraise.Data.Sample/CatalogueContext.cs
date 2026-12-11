namespace Darkraise.Data.Sample;

public sealed class CatalogueContext(DbContextOptions<CatalogueContext> options) : DbContext(options)
{
    public DbSet<Book> Books => Set<Book>();

    public DbSet<Member> Members => Set<Member>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Book>(book =>
        {
            book.ToTable("books");
            book.Property(b => b.Isbn).HasMaxLength(13);
            // Lengths are set here: [MaxLength] raises the trim warning IL2026 in a NativeAOT app.
            book.Property(b => b.Title).HasMaxLength(200);
            book.Property(b => b.Author).HasMaxLength(120);
            book.HasIndex(b => b.Isbn).IsUnique();
            book.Property(b => b.Price).HasColumnType("numeric(10,2)");
            book.Property(b => b.Genre).HasConversion<string>().HasMaxLength(16);
        });
        modelBuilder.Entity<Member>(member =>
        {
            member.ToTable("members");
            // The client assigns the key, so the column is no identity and inserts send the value.
            member.Property(m => m.Id).ValueGeneratedNever();
            member.Property(m => m.Name).HasMaxLength(100);
            member.Property(m => m.Email).HasMaxLength(200);
            member.HasIndex(m => m.Email).IsUnique();
        });
    }
}
