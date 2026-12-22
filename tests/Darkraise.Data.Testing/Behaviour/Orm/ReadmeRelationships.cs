#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.ChangeTracking;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The Relationships section's sample and the Queries section's Include and explicit loading samples of
// src/Darkraise/Data/README.md: RelationshipDocumentationTests holds each README code block equal to the lines between
// its two markers, and the three rows run the samples against the server.
public static class ReadmeRelationships
{
    // README:relationships
    public sealed class Author
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public List<Novel> Novels { get; set; } = []; // one-to-many: the inverse of Novel.Author
    }

    public sealed class Novel
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public int AuthorId { get; set; } // the foreign key, found by its name

        public Author Author { get; set; } = null!; // not nullable: the relationship is required, so deletes cascade

        public List<Genre> Genres { get; set; } = []; // many-to-many: a join table "GenreNovel"
    }

    public sealed class Genre
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public List<Novel> Novels { get; set; } = [];
    }

    public sealed class Shelf(DbContextOptions<Shelf> options) : DbContext(options)
    {
        public DbSet<Author> Authors => Set<Author>();

        public DbSet<Novel> Novels => Set<Novel>();

        public DbSet<Genre> Genres => Set<Genre>();
    }

    public static async Task<(int Saved, bool FixedUp, int Left)> RelationshipsAsync(
        DbContextOptions<Shelf> options,
        CancellationToken cancellation
    )
    {
        await using var db = new Shelf(options);
        await db.Database.EnsureCreatedAsync(cancellation); // the tables, then their foreign keys and indexes

        var scifi = new Genre { Name = "Science fiction" };
        var herbert = new Author
        {
            Name = "Frank Herbert",
            Novels = [new Novel { Title = "Dune", Genres = [scifi] }, new Novel { Title = "Dune Messiah", Genres = [scifi] }],
        };
        db.Authors.Add(herbert); // Add walks the graph: the novels, the genre and the two join rows are Added too
        int saved = await db.SaveChangesAsync(cancellation); // 6: each generated key reaches its dependents in this save

        var children = new Novel { Title = "Children of Dune", AuthorId = herbert.Id };
        db.Novels.Add(children); // fix-up: the foreign key finds the tracked author
        bool fixedUp = children.Author == herbert && herbert.Novels.Contains(children); // true
        await db.SaveChangesAsync(cancellation);

        db.Authors.Remove(herbert); // Cascade: the three novels and their join rows are Deleted too
        await db.SaveChangesAsync(cancellation);
        int left = await db.Novels.CountAsync(cancellation); // 0
        return (saved, fixedUp, left);
    }

    // README:end

    // README:include
    public sealed record Pairing(string Title, string Name);

    public static async Task<(
        List<string> First,
        List<Pairing> Genres,
        List<Pairing> Written,
        List<Novel> Split,
        int Fixed
    )> IncludeAsync(DbContextOptions<Shelf> options, CancellationToken cancellation)
    {
        await using var db = new Shelf(options);
        List<Author> authors = await db
            .Authors.Include(a => a.Novels.OrderBy(n => n.Title).Take(1)) // each author's first novel by title
                .ThenInclude(n => n.Genres)
            .OrderBy(a => a.Name)
            .ToListAsync(cancellation); // one statement: authors, novels and genres joined
        List<string> first = [.. authors.Select(a => a.Novels.Single().Title)]; // Dune, The Dispossessed

        List<Pairing> genres = await db
            .Novels.Where(n => n.Author.Name == "Frank Herbert") // a reference navigation becomes a join
            .SelectMany(n => n.Genres, (n, g) => new Pairing(n.Title, g.Name)) // through the join table
            .ToListAsync(cancellation);

        List<Pairing> written = await db
            .Novels.Join(db.Authors, n => n.AuthorId, a => a.Id, (n, a) => new Pairing(n.Title, a.Name))
            .ToListAsync(cancellation); // INNER JOIN

        List<Novel> split = await db.Novels.Include(n => n.Genres).AsSplitQuery().ToListAsync(cancellation); // two statements
        int fixedUp = authors.Sum(a => a.Novels.Count); // 4: fix-up adds every novel the context now tracks
        return (first, genres, written, split, fixedUp);
    }

    // README:end

    // README:explicit-loading
    public static async Task<(bool Before, int Loaded, int Matching, List<string> Genres)> ExplicitLoadingAsync(
        DbContextOptions<Shelf> options,
        CancellationToken cancellation
    )
    {
        await using var db = new Shelf(options);
        Author herbert = await db.Authors.SingleAsync(a => a.Name == "Frank Herbert", cancellation); // no novels yet

        CollectionEntry<Author, Novel> novels = db.Entry(herbert).Collection(a => a.Novels);
        bool before = novels.IsLoaded; // false
        await novels.LoadAsync(cancellation); // herbert.Novels now holds both novels, and IsLoaded is true

        int matching = await novels.Query().CountAsync(n => n.Title.StartsWith("Dune M"), cancellation); // 1, loads nothing

        Novel dune = herbert.Novels.Single(n => n.Title == "Dune");
        await db.Entry(dune).Collection(n => n.Genres).LoadAsync(cancellation); // through the join table
        return (before, herbert.Novels.Count, matching, [.. dune.Genres.Select(g => g.Name)]);
    }

    // README:end

    public static async Task Relationships_sample(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);

        (int saved, bool fixedUp, int left) = await RelationshipsAsync(scope.Options<Shelf>(), cancellation)
            .ConfigureAwait(false);

        Check.Equal(6, saved, "the entries the graph's save wrote");
        Check.True(fixedUp, "the added novel's navigations after fix-up");
        Check.Equal(0, left, "the novels left after the author's delete cascaded");
    }

    public static async Task Include_sample(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await SeedAsync(scope.Options<Shelf>(), cancellation).ConfigureAwait(false);

        (List<string> first, List<Pairing> genres, List<Pairing> written, List<Novel> split, int fixedUp) = await IncludeAsync(
                scope.Options<Shelf>(),
                cancellation
            )
            .ConfigureAwait(false);

        Check.Equal("Dune, The Dispossessed", string.Join(", ", first), "each author's first novel by title");
        Check.Equal(
            "Dune Messiah: Science fiction, Dune: Science fiction",
            string.Join(", ", genres.Select(p => $"{p.Title}: {p.Name}").Order(StringComparer.Ordinal)),
            "the genres of Frank Herbert's novels"
        );
        Check.Equal(
            "Dune Messiah: Frank Herbert, Dune: Frank Herbert, The Dispossessed: Ursula K. Le Guin,"
                + " The Left Hand of Darkness: Ursula K. Le Guin",
            string.Join(", ", written.Select(p => $"{p.Title}: {p.Name}").Order(StringComparer.Ordinal)),
            "the novels joined to their authors"
        );
        Check.Equal(
            "Dune 1, Dune Messiah 1, The Dispossessed 2, The Left Hand of Darkness 1",
            string.Join(", ", split.Select(n => $"{n.Title} {n.Genres.Count}").Order(StringComparer.Ordinal)),
            "the novels of the split query with their genres"
        );
        Check.Equal(4, fixedUp, "the novels in the authors' collections after fix-up");
    }

    public static async Task Explicit_loading_sample(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await SeedAsync(scope.Options<Shelf>(), cancellation).ConfigureAwait(false);

        (bool before, int loaded, int matching, List<string> genres) = await ExplicitLoadingAsync(
                scope.Options<Shelf>(),
                cancellation
            )
            .ConfigureAwait(false);

        Check.True(!before, "IsLoaded false before the load");
        Check.Equal(2, loaded, "the novels the load brought");
        Check.Equal(1, matching, "the novels the collection's query counted");
        Check.Equal("Science fiction", string.Join(", ", genres), "the genres of Dune");
    }

    private static async Task SeedAsync(DbContextOptions<Shelf> options, CancellationToken cancellation)
    {
        await using var db = new Shelf(options);
        await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        var scifi = new Genre { Name = "Science fiction" };
        var politics = new Genre { Name = "Politics" };
        db.Authors.AddRange(
            new Author
            {
                Name = "Frank Herbert",
                Novels = [new Novel { Title = "Dune", Genres = [scifi] }, new Novel { Title = "Dune Messiah", Genres = [scifi] }],
            },
            new Author
            {
                Name = "Ursula K. Le Guin",
                Novels =
                [
                    new Novel { Title = "The Dispossessed", Genres = [scifi, politics] },
                    new Novel { Title = "The Left Hand of Darkness", Genres = [scifi] },
                ],
            }
        );
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
    }
}
#endif
