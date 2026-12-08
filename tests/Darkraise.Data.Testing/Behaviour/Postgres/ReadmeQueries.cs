#if DATA_DRIVER_POSTGRES
using System.Globalization;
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

    // README:grouping
    public sealed class Sale
    {
        public int Id { get; set; }

        public string Region { get; set; } = "";

        public DateTime SoldOn { get; set; } // timestamp with time zone: a UTC instant

        public decimal Amount { get; set; }
    }

    public sealed class Sales(DbContextOptions<Sales> options) : DbContext(options)
    {
        public DbSet<Sale> Rows => Set<Sale>();
    }

    public sealed record Month(int Year, int Number);

    public sealed record MonthTotal(int Year, int Month, decimal Total);

    public sealed record RegionTop(string Region, List<Sale> Top);

    public static async Task<(List<MonthTotal> Months, List<RegionTop> Tops)> GroupingSampleAsync(
        DbContextOptions<Sales> options,
        CancellationToken cancellation
    )
    {
        await using var db = new Sales(options);
        db.Rows.AddRange(
            new Sale
            {
                Region = "North",
                SoldOn = new DateTime(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc),
                Amount = 40m,
            },
            new Sale
            {
                Region = "North",
                SoldOn = new DateTime(2026, 1, 20, 9, 0, 0, DateTimeKind.Utc),
                Amount = 70m,
            },
            new Sale
            {
                Region = "South",
                SoldOn = new DateTime(2026, 2, 3, 9, 0, 0, DateTimeKind.Utc),
                Amount = 30m,
            },
            new Sale
            {
                Region = "South",
                SoldOn = new DateTime(2026, 2, 9, 9, 0, 0, DateTimeKind.Utc),
                Amount = 90m,
            },
            new Sale
            {
                Region = "South",
                SoldOn = new DateTime(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc),
                Amount = 15m,
            }
        );
        await db.SaveChangesAsync(cancellation);

        decimal floor = 100m;
        List<MonthTotal> months = await db
            .Rows.GroupBy(s => new Month(s.SoldOn.Year, s.SoldOn.Month)) // the year and month in UTC
            .Where(g => g.Sum(s => s.Amount) >= floor) // HAVING SUM("Amount") >= $1
            .Select(g => new MonthTotal(g.Key.Year, g.Key.Number, g.Sum(s => s.Amount)))
            .OrderBy(m => m.Month)
            .ToListAsync(cancellation); // [MonthTotal(2026, 1, 110), MonthTotal(2026, 2, 120)]

        List<RegionTop> tops = await db
            .Rows.GroupBy(s => s.Region)
            .Select(g => new RegionTop(g.Key, g.OrderByDescending(s => s.Amount).Take(2).ToList())) // ROW_NUMBER() per region
            .ToListAsync(cancellation); // North: 70, 40; South: 90, 30
        return (months, tops);
    }

    // README:end

    // README:subqueries
    public sealed class Author
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public List<Novel> Novels { get; set; } = [];
    }

    public sealed class Novel
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public int Year { get; set; }

        public int AuthorId { get; set; }

        public Author Author { get; set; } = null!;
    }

    public sealed class Shelf(DbContextOptions<Shelf> options) : DbContext(options)
    {
        public DbSet<Author> Authors => Set<Author>();

        public DbSet<Novel> Novels => Set<Novel>();
    }

    public sealed record AuthorTitles(string Name, int Count, List<string> Titles);

    public static async Task<(List<string> Recent, List<AuthorTitles> Listed, List<string> Earlier)> SubqueriesSampleAsync(
        DbContextOptions<Shelf> options,
        CancellationToken cancellation
    )
    {
        await using var db = new Shelf(options);
        db.Authors.AddRange(
            new Author
            {
                Name = "Le Guin",
                Novels =
                [
                    new() { Title = "The Dispossessed", Year = 1974 },
                    new() { Title = "The Lathe of Heaven", Year = 1971 },
                ],
            },
            new Author { Name = "Gibson", Novels = [new() { Title = "Neuromancer", Year = 1984 }] },
            new Author { Name = "Banks" }
        );
        await db.SaveChangesAsync(cancellation);

        int after = 1980;
        List<string> recent = await db
            .Authors.Where(a => a.Novels.Any(n => n.Year > after)) // WHERE EXISTS (SELECT 1 FROM "Novel" ...)
            .Select(a => a.Name)
            .ToListAsync(cancellation); // [Gibson]

        List<AuthorTitles> listed = await db
            .Authors.OrderBy(a => a.Name)
            .Select(a => new AuthorTitles(
                a.Name,
                a.Novels.Count(), // a scalar subquery
                a.Novels.OrderBy(n => n.Year).Select(n => n.Title).ToList() // a LEFT JOIN in the same statement
            ))
            .ToListAsync(cancellation); // Banks 0 []; Gibson 1 [Neuromancer]; Le Guin 2 [The Lathe of Heaven, The Dispossessed]

        IQueryable<Novel> early = db.Novels.Where(n => n.Year < after); // captured: spliced into the statement below
        List<string> earlier = await db
            .Authors.Where(a => early.Any(n => n.AuthorId == a.Id))
            .Select(a => a.Name)
            .ToListAsync(cancellation); // [Le Guin]
        return (recent, listed, earlier);
    }

    // README:end

    public static async Task Grouping(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        DbContextOptions<Sales> options = scope.Options<Sales>();
        await using (var db = new Sales(options))
            await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        (List<MonthTotal> months, List<RegionTop> tops) = await GroupingSampleAsync(options, cancellation).ConfigureAwait(false);
        Check.True(
            months.SequenceEqual([new MonthTotal(2026, 1, 110m), new MonthTotal(2026, 2, 120m)]),
            "the months whose total reaches the floor, in month order"
        );
        Check.Equal(
            "North: 70, 40; South: 90, 30",
            string.Join(
                "; ",
                tops.OrderBy(t => t.Region, StringComparer.Ordinal)
                    .Select(t =>
                        $"{t.Region}: {string.Join(", ", t.Top.Select(s => s.Amount.ToString("0.##", CultureInfo.InvariantCulture)))}"
                    )
            ),
            "each region's two largest sales"
        );
    }

    public static async Task Subqueries(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        DbContextOptions<Shelf> options = scope.Options<Shelf>();
        await using (var db = new Shelf(options))
            await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        (List<string> recent, List<AuthorTitles> listed, List<string> earlier) = await SubqueriesSampleAsync(
                options,
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal("Gibson", string.Join(", ", recent), "the authors with a novel after 1980");
        Check.Equal(
            "Banks 0 []; Gibson 1 [Neuromancer]; Le Guin 2 [The Lathe of Heaven, The Dispossessed]",
            string.Join("; ", listed.Select(a => $"{a.Name} {a.Count} [{string.Join(", ", a.Titles)}]")),
            "each author's count and titles in year order"
        );
        Check.Equal("Le Guin", string.Join(", ", earlier), "the authors with a novel before 1980");
    }
}
#endif
