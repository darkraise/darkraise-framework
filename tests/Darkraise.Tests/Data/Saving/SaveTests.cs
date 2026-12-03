using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class SaveTests
{
    private static readonly DateTime Created = new(2026, 12, 3, 1, 2, 3, DateTimeKind.Utc);

    [Fact]
    public async Task One_insert_is_one_command()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [41, Created],
                    ]
                )
            )
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var note = new Note { Body = "first" };
        context.Note.Add(note);

        int written = await context.SaveChangesAsync();

        Assert.Equal(1, written);
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(["INSERT INTO \"Note\" (\"Body\") VALUES ($1) RETURNING \"Id\", \"Created\""], source.Sent[0]);
        Assert.Equal([(ScalarKind.String, (object?)"first")], source.Parameters[0]);
        Assert.Equal(41, note.Id);
        Assert.Equal(Created, note.Created);
        Assert.Equal(EntityState.Unchanged, context.Entry(note).State);
        Assert.Same(note, await context.Note.FindAsync(41));
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Generated_and_defaulted_columns()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [5],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [3L],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [4L],
                    ]
                )
            ),
            ScriptStep.Rows(new StatementResult(1))
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));

        var note = new Note { Body = "b", Created = Created };
        context.Note.Add(note);
        await context.SaveChangesAsync();
        var stamp = new Stamp { Id = 1, Label = "a" };
        context.Stamp.Add(stamp);
        await context.SaveChangesAsync();
        Assert.Equal(3L, stamp.Version);
        stamp.Label = "b";
        await context.SaveChangesAsync();
        var tag = new Tag { Name = "t" };
        context.Tag.Add(tag);
        await context.SaveChangesAsync();

        Assert.Equal(
            [
                "INSERT INTO \"Note\" (\"Body\", \"Created\") VALUES ($1, $2) RETURNING \"Id\"",
                "INSERT INTO \"Stamp\" (\"Id\", \"Label\") VALUES ($1, $2) RETURNING \"Version\"",
                "UPDATE \"Stamp\" SET \"Label\" = $1 WHERE \"Id\" = $2 RETURNING \"Version\"",
                "INSERT INTO \"Tag\" (\"Id\", \"Name\") VALUES ($1, $2)",
            ],
            source.Sent.Select(trip => Assert.Single(trip))
        );
        Assert.Equal((5, Created), (note.Id, note.Created));
        Assert.Equal(4L, stamp.Version);
        Assert.Equal([(ScalarKind.String, (object?)"b"), (ScalarKind.Int32, 1)], source.Parameters[2]);
        Assert.Equal(7, tag.Id.Version);
        Assert.Equal([(ScalarKind.Guid, (object?)tag.Id), (ScalarKind.String, "t")], source.Parameters[3]);
    }

    [Fact]
    public async Task Update_sets_only_changed_columns()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var pair = new Pair
        {
            A = 1,
            B = 2,
            Value = "a",
        };
        context.Pair.Attach(pair);
        pair.Value = "x";

        Assert.Equal(1, await context.SaveChangesAsync());

        Assert.Equal(["UPDATE \"Pair\" SET \"Value\" = $1 WHERE \"A\" = $2 AND \"B\" = $3"], source.Sent[0]);
        Assert.Equal([(ScalarKind.String, (object?)"x"), (ScalarKind.Int32, 1), (ScalarKind.Int32, 2)], source.Parameters[0]);
        Assert.Equal(EntityState.Unchanged, context.Entry(pair).State);
    }

    [Fact]
    public async Task Nothing_to_write_rents_nothing()
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        context.Stamp.Attach(new Stamp { Id = 1, Label = "a" });
        var link = new Link { A = 1, B = 2 };
        context.Link.Update(link);
        Assert.Equal(EntityState.Modified, context.Entry(link).State);

        Assert.Equal(0, await context.SaveChangesAsync());

        Assert.Equal(0, source.Rented);
        Assert.Equal(EntityState.Unchanged, context.Entry(link).State);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(0, source.Rented);
    }

    [Fact]
    public async Task Insert_with_no_written_column()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [8, Created],
                    ]
                )
            )
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var defaults = new DefaultsOnly();
        context.DefaultsOnly.Add(defaults);

        await context.SaveChangesAsync();

        Assert.Equal(["INSERT INTO \"DefaultsOnly\" DEFAULT VALUES RETURNING \"Id\", \"Created\""], source.Sent[0]);
        Assert.Empty(source.Parameters[0]);
        Assert.Equal((8, Created), (defaults.Id, defaults.Created));
    }

    [Fact]
    public async Task Order_is_deletes_updates_inserts()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(1),
                new StatementResult(1),
                new StatementResult(
                    1,
                    [
                        [0L],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [0L],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [0L],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        Stamp a = new() { Id = 1 },
            b = new() { Id = 2 },
            c = new() { Id = 3 },
            d = new() { Id = 4 },
            e = new() { Id = 5 };
        context.Stamp.Add(a);
        context.Stamp.Attach(b);
        context.Stamp.Remove(b);
        context.Stamp.Attach(c);
        c.Label = "x";
        context.Stamp.Add(d);
        context.Stamp.Attach(e);
        context.Stamp.Remove(e);

        Assert.Equal(5, await context.SaveChangesAsync());

        Assert.Equal(
            [
                "BEGIN",
                "DELETE FROM \"Stamp\" WHERE \"Id\" = $1",
                "DELETE FROM \"Stamp\" WHERE \"Id\" = $1",
                "UPDATE \"Stamp\" SET \"Label\" = $1 WHERE \"Id\" = $2 RETURNING \"Version\"",
                "INSERT INTO \"Stamp\" (\"Id\", \"Label\") VALUES ($1, $2) RETURNING \"Version\"",
                "INSERT INTO \"Stamp\" (\"Id\", \"Label\") VALUES ($1, $2) RETURNING \"Version\"",
            ],
            source.Sent[0]
        );
        var p = source.Parameters;
        Assert.Equal([2, 5, 3, 1, 4], new[] { p[0][0], p[1][0], p[2][1], p[3][0], p[4][0] }.Select(v => (int)v.Value!));
        Assert.Equal(EntityState.Detached, context.Entry(b).State);
        Assert.Equal(EntityState.Detached, context.Entry(e).State);
        Assert.All(new[] { a, c, d }, s => Assert.Equal(EntityState.Unchanged, context.Entry(s).State));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1000)]
    public async Task Two_statements_take_two_round_trips(int count)
    {
        var source = new ScriptedSource(ScriptStep.Rows(Results(count)), ScriptStep.Ok());
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        for (int i = 1; i <= count; i++)
            context.Stamp.Add(new Stamp { Id = i });

        int written = await context.SaveChangesAsync();

        Assert.Equal(count, written);
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal("BEGIN", source.Sent[0][0]);
        Assert.Equal(count + 1, source.Sent[0].Count);
        Assert.Equal(["COMMIT"], source.Sent[1]);
    }

    [Fact]
    public async Task Large_saves_split_into_batches()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Results(1000)), ScriptStep.Rows(Results(1)), ScriptStep.Ok());
        await using (var context = new SavingContext(Scripted.Options<SavingContext>(source)))
        {
            for (int i = 1; i <= 1001; i++)
                context.Stamp.Add(new Stamp { Id = i });
            Assert.Equal(1001, await context.SaveChangesAsync());
        }
        Assert.Equal(3, source.RoundTrips);
        Assert.Equal(1001, source.Sent[0].Count);
        Assert.Equal(["INSERT INTO \"Stamp\" (\"Id\", \"Label\") VALUES ($1, $2) RETURNING \"Version\""], source.Sent[1]);

        const int MiB = 1024 * 1024;
        var blobs = new ScriptedSource(
            ScriptStep.Rows(BlobResults(1, 7)),
            ScriptStep.Rows(BlobResults(8, 7)),
            ScriptStep.Rows(BlobResults(15, 6)),
            ScriptStep.Ok()
        );
        await using (var context = new SavingContext(Scripted.Options<SavingContext>(blobs)))
        {
            for (int i = 0; i < 20; i++)
                context.Blob.Add(new Blob { Data = new byte[MiB] });
            Assert.Equal(20, await context.SaveChangesAsync());
        }
        Assert.Equal(4, blobs.RoundTrips);
        Assert.Equal("BEGIN", blobs.Sent[0][0]);
        Assert.Equal(["COMMIT"], blobs.Sent[3]);

        var large = new ScriptedSource(
            ScriptStep.Rows(BlobResults(1, 1)),
            ScriptStep.Rows(BlobResults(2, 1)),
            ScriptStep.Rows(BlobResults(3, 1)),
            ScriptStep.Ok()
        );
        await using (var context = new SavingContext(Scripted.Options<SavingContext>(large)))
        {
            context.Blob.Add(new Blob { Data = [1] });
            context.Blob.Add(new Blob { Data = new byte[9 * MiB] });
            context.Blob.Add(new Blob { Data = [2] });
            Assert.Equal(3, await context.SaveChangesAsync());
        }
        Assert.Equal(4, large.RoundTrips);
        Assert.Equal(["BEGIN", "INSERT INTO \"Blob\" (\"Data\") VALUES ($1) RETURNING \"Id\""], large.Sent[0]);
        Assert.Equal(["INSERT INTO \"Blob\" (\"Data\") VALUES ($1) RETURNING \"Id\""], large.Sent[1]);
        Assert.Equal(9 * MiB, ((byte[])large.Parameters[1][0].Value!).Length);
        Assert.Equal(["COMMIT"], large.Sent[3]);
    }

    [Fact]
    public async Task Key_set_after_add_is_found()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [Created],
                    ]
                )
            )
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var note = new Note { Body = "b" };
        context.Note.Add(note);
        note.Id = 9;

        await context.SaveChangesAsync();

        Assert.Equal(["INSERT INTO \"Note\" (\"Id\", \"Body\") VALUES ($1, $2) RETURNING \"Created\""], source.Sent[0]);
        Assert.Same(note, await context.Note.FindAsync(9));
        Assert.Equal(1, source.RoundTrips);
    }

    [Fact]
    public async Task Read_back_applied_only_after_commit()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [41, Created],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [42, Created],
                    ]
                )
            ),
            ScriptStep.Fail(Errors.Server("40001", null))
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var first = new Note { Body = "a" };
        var second = new Note { Body = "b" };
        context.Note.AddRange(first, second);

        await Assert.ThrowsAnyAsync<DatabaseException>(() => context.SaveChangesAsync());

        Assert.Equal((0, default(DateTime)), (first.Id, first.Created));
        Assert.Equal(0, second.Id);
        Assert.Equal(EntityState.Added, context.Entry(first).State);
        Assert.Equal(["COMMIT"], source.Sent[1]);
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(0, source.InUse);
    }

    private static StatementResult[] Results(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(_ => new StatementResult(
                    1,
                    [
                        [0L],
                    ]
                )),
        ];

    private static StatementResult[] BlobResults(int firstId, int count) =>
        [
            .. Enumerable
                .Range(firstId, count)
                .Select(id => new StatementResult(
                    1,
                    [
                        [id],
                    ]
                )),
        ];
}
