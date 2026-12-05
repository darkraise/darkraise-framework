#if DATA_DRIVER_POSTGRES
using Darkraise.Data.ChangeTracking;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The Queries section's sample of src/Darkraise/Data/README.md: QueryDocumentationTests holds the README's code block
// equal to the lines between the two markers, and Query_sample runs the sample against the server.
public static class ReadmeQueries
{
    // README:queries
    public sealed class Book
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public int Year { get; set; }

        public decimal? Price { get; set; }
    }

    public sealed class Library(DbContextOptions<Library> options) : DbContext(options)
    {
        public DbSet<Book> Books => Set<Book>();
    }

    public sealed record Listing(string Title, int Year);

    public static async Task<(
        List<Listing> Recent,
        int Priced,
        bool SameInstance,
        EntityState Untracked,
        List<string> Streamed
    )> SampleAsync(DbContextOptions<Library> options, CancellationToken cancellation)
    {
        await using var db = new Library(options);
        var dune = new Book
        {
            Title = "Dune",
            Year = 1965,
            Price = 9.5m,
        };
        db.Books.AddRange(
            dune,
            new Book { Title = "Neuromancer", Year = 1984 },
            new Book
            {
                Title = "Hyperion",
                Year = 1989,
                Price = 12m,
            }
        );
        await db.SaveChangesAsync(cancellation);

        int since = 1980;
        List<Listing> recent = await db
            .Books.Where(b => b.Year >= since) // since is sent as $1, never written into the SQL
            .OrderBy(b => b.Year)
            .Select(b => new Listing(b.Title, b.Year))
            .ToListAsync(cancellation); // [Listing(Neuromancer, 1984), Listing(Hyperion, 1989)]

        int priced = await db.Books.CountAsync(b => b.Price != null, cancellation); // 2

        Book first = await db.Books.SingleAsync(b => b.Title == "Dune", cancellation); // the tracked instance: first == dune
        Book copy = await db.Books.AsNoTracking().OrderBy(b => b.Year).FirstAsync(cancellation); // a new Dune, not tracked
        EntityState untracked = db.Entry(copy).State; // Detached

        List<string> streamed = [];
        await foreach (Book book in db.Books.OrderBy(b => b.Id).AsAsyncEnumerable().WithCancellation(cancellation))
            streamed.Add(book.Title); // the stream holds the context's connection until the loop ends
        return (recent, priced, ReferenceEquals(first, dune), untracked, streamed); // streamed: Dune, Neuromancer, Hyperion
    }

    // README:end

    public static async Task Query_sample(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" serial PRIMARY KEY, \"Title\" text NOT NULL, "
                    + "\"Year\" integer NOT NULL, \"Price\" numeric(12,2))",
                cancellation
            )
            .ConfigureAwait(false);

        (List<Listing> recent, int priced, bool sameInstance, EntityState untracked, List<string> streamed) = await SampleAsync(
                scope.Options<Library>(),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(
            "Listing(Neuromancer, 1984), Listing(Hyperion, 1989)",
            string.Join(", ", recent.Select(Text)),
            "the recent books"
        );
        Check.Equal(2, priced, "the books with a price");
        Check.True(sameInstance, "a tracking query returns the instance the context tracks");
        Check.Equal(EntityState.Detached, untracked, "the state of an AsNoTracking result");
        Check.Equal("Dune, Neuromancer, Hyperion", string.Join(", ", streamed), "the streamed titles");
    }

    private static string Text(Listing listing) => $"Listing({listing.Title}, {listing.Year})";
}
#endif
