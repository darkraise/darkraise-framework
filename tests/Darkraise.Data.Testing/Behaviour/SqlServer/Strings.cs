#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Metadata.Builders;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// A3: no text is lost or matched by mistake. Each row runs in a database that compares text by its code units and in one
// with the server's default collation, which ignores case.
public static class Strings
{
    // Projections by constructor: an anonymous type raises the trim warning IL2026 in the NativeAOT host.
    private sealed record Concatenated(string Columns, string Parameter, string Leading, int Length);

    private sealed record Matched(string Left, string Right, int Length, bool Starts, bool Ends, bool Holds, bool Empty);

    private sealed record Weekday(DateTime At, DayOfWeek DayOfWeek);

    internal static readonly string[] Samples =
    [
        "",
        " ",
        "  ",
        "a",
        "a ",
        " a",
        "a b",
        "ab",
        "[",
        "[a",
        "a[b]",
        "%",
        "a%",
        "_",
        "\\",
        "'",
    ];

    internal static async Task InBothCollationsAsync(
        DatabaseServer server,
        Func<ServerScope, Task> row,
        CancellationToken cancellation
    )
    {
        ServerScope binary = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using (binary.ConfigureAwait(false))
            await row(binary).ConfigureAwait(false);
        ServerScope byDefault = await SqlServerServerScope
            .OpenWithServerDefaultCollationAsync(server, cancellation)
            .ConfigureAwait(false);
        await using (byDefault.ConfigureAwait(false))
            await row(byDefault).ConfigureAwait(false);
    }

    // + of two nvarchar(4000) values is cut at 4,000 characters without an error.
    public static Task Sqlserver_strings_concatenate_whole(DatabaseServer server, CancellationToken cancellation) =>
        InBothCollationsAsync(
            server,
            async scope =>
            {
                string full = new string('x', 3999) + "y";
                await using var context = new TextContext(scope.Options<TextContext>());
                await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
                context.Add(
                    new Text
                    {
                        Id = 1,
                        Left = full,
                        Right = "z",
                    }
                );
                await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
                string tail = "z";
                var read = await context
                    .Set<Text>()
                    .Select(t => new Concatenated(t.Left + t.Right, t.Left + tail, tail + t.Left, (t.Left + t.Right).Length))
                    .SingleAsync(cancellation)
                    .ConfigureAwait(false);
                Check.Equal(full + "z", read.Columns, "two columns of 4,001 characters together");
                Check.Equal(full + "z", read.Parameter, "a column and a parameter");
                Check.Equal("z" + full, read.Leading, "a parameter and a column");
                Check.Equal(4001, read.Length, "the length of the concatenation");
                Check.Equal(
                    1,
                    await context
                        .Set<Text>()
                        .CountAsync(t => (t.Left + t.Right).EndsWith("yz"), cancellation)
                        .ConfigureAwait(false),
                    "rows whose concatenation ends with its last characters"
                );
            },
            cancellation
        );

    public static Task Sqlserver_strings_match_as_csharp_does(DatabaseServer server, CancellationToken cancellation) =>
        InBothCollationsAsync(
            server,
            async scope =>
            {
                await using var context = new TextContext(scope.Options<TextContext>());
                await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
                List<Text> texts =
                [
                    .. Samples
                        .SelectMany(left => Samples, (left, right) => (left, right))
                        .Select(
                            (pair, i) =>
                                new Text
                                {
                                    Id = i + 1,
                                    Left = pair.left,
                                    Right = pair.right,
                                }
                        ),
                ];
                context.AddRange(texts);
                await context.SaveChangesAsync(cancellation).ConfigureAwait(false);

                var rows = await context
                    .Set<Text>()
                    .OrderBy(t => t.Id)
                    .Select(t => new Matched(
                        t.Left,
                        t.Right,
                        t.Left.Length,
                        t.Left.StartsWith(t.Right),
                        t.Left.EndsWith(t.Right),
                        t.Left.Contains(t.Right),
                        string.IsNullOrEmpty(t.Left)
                    ))
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false);
                Check.Equal(texts.Count, rows.Count, "rows read");
                foreach (var row in rows)
                {
                    string what = $"'{row.Left}' with '{row.Right}'";
                    Check.Equal(row.Left.Length, row.Length, $"{what}: Length");
                    Check.Equal(row.Left.StartsWith(row.Right, StringComparison.Ordinal), row.Starts, $"{what}: StartsWith");
                    Check.Equal(row.Left.EndsWith(row.Right, StringComparison.Ordinal), row.Ends, $"{what}: EndsWith");
                    Check.Equal(row.Left.Contains(row.Right, StringComparison.Ordinal), row.Holds, $"{what}: Contains");
                    Check.Equal(row.Left.Length == 0, row.Empty, $"{what}: IsNullOrEmpty");
                }

                foreach (string sample in Samples)
                {
                    await SameAsync(
                            q => q.Where(t => t.Left.StartsWith(sample)),
                            t => t.Left.StartsWith(sample, StringComparison.Ordinal),
                            "StartsWith"
                        )
                        .ConfigureAwait(false);
                    await SameAsync(
                            q => q.Where(t => t.Left.EndsWith(sample)),
                            t => t.Left.EndsWith(sample, StringComparison.Ordinal),
                            "EndsWith"
                        )
                        .ConfigureAwait(false);
                    await SameAsync(
                            q => q.Where(t => t.Left.Contains(sample)),
                            t => t.Left.Contains(sample, StringComparison.Ordinal),
                            "Contains"
                        )
                        .ConfigureAwait(false);
                    // Equality is the server's, which ignores trailing spaces.
                    await SameAsync(
                            q => q.Where(t => t.Left == sample),
                            t => t.Left.TrimEnd(' ') == sample.TrimEnd(' '),
                            "equality"
                        )
                        .ConfigureAwait(false);

                    async Task SameAsync(Func<IQueryable<Text>, IQueryable<Text>> query, Func<Text, bool> holds, string what)
                    {
                        List<int> found = await query(context.Set<Text>())
                            .OrderBy(t => t.Id)
                            .Select(t => t.Id)
                            .ToListAsync(cancellation)
                            .ConfigureAwait(false);
                        Check.True(found.SequenceEqual(texts.Where(holds).Select(t => t.Id)), $"{what} with '{sample}'");
                    }
                }
            },
            cancellation
        );

    // An nvarchar parameter cast to a varchar key's code page turns ā into a, and a Cyrillic letter in a Latin-1 database
    // into a question mark.
    public static Task Sqlserver_strings_varchar_keys(DatabaseServer server, CancellationToken cancellation) =>
        InBothCollationsAsync(
            server,
            async scope =>
            {
                await scope
                    .ExecuteAsync(
                        "CREATE TABLE [Latin] ([Key] varchar(8) COLLATE Latin1_General_CI_AS PRIMARY KEY, [Title] nvarchar(20) NOT NULL);"
                            + "CREATE TABLE [Cyrillic] ([Key] varchar(8) COLLATE Cyrillic_General_CI_AS PRIMARY KEY, [Title] nvarchar(20) NOT NULL)",
                        cancellation
                    )
                    .ConfigureAwait(false);
                await KeysAsync(() => new PlainKeys(scope.Options<PlainKeys>()), "without a collation", cancellation)
                    .ConfigureAwait(false);
                await scope.ExecuteAsync("DELETE FROM [Latin]; DELETE FROM [Cyrillic]", cancellation).ConfigureAwait(false);
                await KeysAsync(
                        () => new CollatedKeys(scope.Options<CollatedKeys>()),
                        "with the column's collation",
                        cancellation
                    )
                    .ConfigureAwait(false);
            },
            cancellation
        );

    private static async Task KeysAsync(Func<KeyContext> open, string how, CancellationToken cancellation)
    {
        await using (KeyContext context = open())
        {
            context.Add(new Latin { Key = "a", Title = "latin" });
            context.Add(new Cyrillic { Key = "ключ", Title = "cyrillic" });
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }

        await using (KeyContext context = open())
        {
            string macron = "ā";
            Check.True(
                await context.Set<Latin>().FindAsync([macron], cancellation).ConfigureAwait(false) is null,
                $"{how}: the key ā finds no row a"
            );
            Check.Equal(
                0,
                await context.Set<Latin>().CountAsync(l => l.Key == macron, cancellation).ConfigureAwait(false),
                $"{how}: rows equal to ā"
            );
            string[] keys = [macron, "b"];
            Check.Equal(
                0,
                await context.Set<Latin>().CountAsync(l => keys.Contains(l.Key), cancellation).ConfigureAwait(false),
                $"{how}: rows in a list with ā"
            );
            string[] many = [macron, .. Enumerable.Range(0, 2500).Select(i => "n" + i)];
            Check.Equal(
                0,
                await context.Set<Latin>().CountAsync(l => many.Contains(l.Key), cancellation).ConfigureAwait(false),
                $"{how}: rows in a long list with ā"
            );
            context.Remove(new Latin { Key = macron, Title = "" });
            await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => context.SaveChangesAsync(cancellation),
                    $"{how}: a delete of the key ā"
                )
                .ConfigureAwait(false);
        }

        await using (KeyContext context = open())
        {
            string key = "ключ";
            string[] many = [key, .. Enumerable.Range(0, 2500).Select(i => "n" + i)];
            Check.Equal(
                1,
                await context.Set<Cyrillic>().CountAsync(c => many.Contains(c.Key), cancellation).ConfigureAwait(false),
                $"{how}: rows in a long list with the Cyrillic key"
            );
            Cyrillic found =
                await context.Set<Cyrillic>().FindAsync([key], cancellation).ConfigureAwait(false)
                ?? throw new BehaviourFailedException($"{how}: the Cyrillic key finds its row");
            found.Title = "changed";
            Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), $"{how}: the Cyrillic update");
            context.Remove(found);
            Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), $"{how}: the Cyrillic delete");
            Check.Equal(
                1,
                await context.Set<Latin>().CountAsync(cancellation).ConfigureAwait(false),
                $"{how}: the row a is still there"
            );

            context.Add(new Latin { Key = "ninechars", Title = "" });
            DbUpdateException refused = await Check
                .ThrowsAsync<DbUpdateException>(
                    () => context.SaveChangesAsync(cancellation),
                    $"{how}: a key longer than its varchar column"
                )
                .ConfigureAwait(false);
            Check.Equal(
                2628,
                (refused.InnerException as DatabaseServerException)?.ErrorNumber,
                $"{how}: the error of a value too long"
            );
        }
    }

    // DATEPART(weekday) and the parsing of a date's text depend on the session's language; neither may show.
    public static Task Sqlserver_values_language(DatabaseServer server, CancellationToken cancellation) =>
        InBothCollationsAsync(server, scope => LanguageAsync(scope, cancellation), cancellation);

    private static async Task LanguageAsync(ServerScope scope, CancellationToken cancellation)
    {
        var first = new DateTime(2026, 12, 1, 22, 30, 0, DateTimeKind.Utc);
        List<Moment> moments = [.. Enumerable.Range(0, 12).Select(i => new Moment { Id = i + 1, At = first.AddDays(i) })];
        await using (var creator = new MomentContext(scope.Options<MomentContext>()))
        {
            await creator.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            creator.AddRange(moments);
            await creator.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }

        foreach (string? language in new[] { null, "French", "us_english" })
        {
            var source = (SqlServerSource)scope.CreateSource(settings => settings.Language = language);
            await using var context = new MomentContext(
                new DbContextOptionsBuilder<MomentContext>().UseSqlServer(source).Options
            );
            string what = $"language {language ?? "of the login"}";
            if (language == "French")
            {
                int firstDay = await context
                    .Database.SqlQueryRaw<int>("SELECT CAST(@@DATEFIRST AS int) AS [Value]")
                    .SingleAsync(cancellation)
                    .ConfigureAwait(false);
                Check.Equal(1, firstDay, $"{what}: the week starts on Monday");
            }

            var read = await context
                .Set<Moment>()
                .OrderBy(m => m.Id)
                .Select(m => new Weekday(m.At, m.At.DayOfWeek))
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            foreach (var row in read)
                Check.Equal(row.At.DayOfWeek, row.DayOfWeek, $"{what}: the day of {row.At:yyyy-MM-dd}");
            Check.Equal(moments.Count, read.Count, $"{what}: rows read");
            Check.Equal(
                moments.Count(m => m.At.DayOfWeek == DayOfWeek.Sunday),
                await context
                    .Set<Moment>()
                    .CountAsync(m => m.At.DayOfWeek == DayOfWeek.Sunday, cancellation)
                    .ConfigureAwait(false),
                $"{what}: Sundays"
            );
            DateTime[] many = [first, first.AddDays(1), .. Enumerable.Range(0, 2500).Select(i => first.AddDays(1000 + i))];
            Check.Equal(
                2,
                await context.Set<Moment>().CountAsync(m => many.Contains(m.At), cancellation).ConfigureAwait(false),
                $"{what}: dates of a long list"
            );
        }
    }

    public sealed class Text
    {
        public int Id { get; set; }

        public string Left { get; set; } = "";

        public string Right { get; set; } = "";
    }

    public sealed class TextContext(DbContextOptions<TextContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Text>(text =>
            {
                text.Property(t => t.Id).ValueGeneratedNever();
                text.Property(t => t.Left).HasMaxLength(4000);
                text.Property(t => t.Right).HasMaxLength(4000);
            });
        }
    }

    public sealed class Latin
    {
        public string Key { get; set; } = "";

        public string Title { get; set; } = "";
    }

    public sealed class Cyrillic
    {
        public string Key { get; set; } = "";

        public string Title { get; set; } = "";
    }

    public abstract class KeyContext(DbContextOptions options) : DbContext(options)
    {
        private protected static void Configure(ModelBuilder modelBuilder, string? latin, string? cyrillic)
        {
            modelBuilder.Entity<Latin>(entity =>
            {
                entity.HasKey(l => l.Key);
                PropertyBuilder<string> key = entity.Property(l => l.Key).HasColumnType("varchar(8)");
                if (latin is not null)
                    key.UseCollation(latin);
            });
            modelBuilder.Entity<Cyrillic>(entity =>
            {
                entity.HasKey(c => c.Key);
                PropertyBuilder<string> key = entity.Property(c => c.Key).HasColumnType("varchar(8)");
                if (cyrillic is not null)
                    key.UseCollation(cyrillic);
            });
        }
    }

    public sealed class PlainKeys(DbContextOptions<PlainKeys> options) : KeyContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => Configure(modelBuilder, null, null);
    }

    public sealed class CollatedKeys(DbContextOptions<CollatedKeys> options) : KeyContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            Configure(modelBuilder, "Latin1_General_CI_AS", "Cyrillic_General_CI_AS");
    }

    public sealed class Moment
    {
        public int Id { get; set; }

        public DateTime At { get; set; }
    }

    public sealed class MomentContext(DbContextOptions<MomentContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Moment>().Property(m => m.Id).ValueGeneratedNever();
        }
    }
}
#endif
