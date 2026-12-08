using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed class ShadowTrackingTests
{
    private static readonly DateTimeOffset First = new(2026, 12, 6, 1, 2, 3, TimeSpan.Zero);
    private static readonly DateTimeOffset Second = First.AddHours(1);

    public sealed class Shopper
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class ShopperContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Shopper>().Property<string>("Origin");
            modelBuilder.Entity<Shopper>().Property<DateTimeOffset>("Touched").ValueGeneratedOnAddOrUpdate();
        }
    }

    [Fact]
    public async Task Shadow_value_lives_in_the_entry()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [9],
                    ]
                )
            )
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var note = new Rel.Note();
        context.Set<Rel.Note>().Add(note);
        InternalEntry entry = context.StateManager.Find(note)!;
        RuntimeProperty customerId = entry.EntityType.Properties[1];
        Assert.Equal([ScalarValue.Null(ScalarKind.Int32)], entry.Shadow);
        entry.Shadow[customerId.ShadowIndex] = ScalarValue.From(5);

        await context.SaveChangesAsync();

        Assert.Equal(["INSERT INTO \"Note\" (\"CustomerId\") VALUES ($1) RETURNING \"Id\""], source.Sent[0]);
        Assert.Equal([(ScalarKind.Int32, (object?)5)], source.Parameters[0]);
        Assert.Equal(9, note.Id);
        Assert.Equal(ScalarValue.From(5), entry.Snapshot![customerId.Index]);

        entry.Shadow[customerId.ShadowIndex] = ScalarValue.From(6);
        context.StateManager.DetectChanges();

        Assert.Equal(EntityState.Modified, entry.State);
        Assert.Equal(1UL << customerId.Index, entry.ToWrite[0]);
        Assert.Equal(ScalarValue.From(5), entry.Snapshot![customerId.Index]);
    }

    [Fact]
    public async Task Tracking_query_and_find_fill_the_entry()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [3, 7],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [4, null],
                    ]
                )
            )
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));

        Rel.Note queried = Assert.Single(await context.Set<Rel.Note>().ToListAsync());
        Rel.Note? found = await context.Set<Rel.Note>().FindAsync(4);

        InternalEntry first = context.StateManager.Find(queried)!;
        Assert.Equal(3, queried.Id);
        Assert.Equal([ScalarValue.From(7)], first.Shadow);
        Assert.Equal([ScalarValue.From(3), ScalarValue.From(7)], first.Snapshot!);
        Assert.Equal(EntityState.Unchanged, first.State);
        Assert.NotNull(found);
        InternalEntry second = context.StateManager.Find(found)!;
        Assert.Equal([ScalarValue.Null(ScalarKind.Int32)], second.Shadow);
        Assert.Equal(EntityState.Unchanged, second.State);
        context.StateManager.DetectChanges();
        Assert.Equal(EntityState.Unchanged, first.State);
    }

    [Fact]
    public async Task Non_key_shadow_property_round_trips()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [12, First],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [Second],
                    ]
                )
            )
        );
        await using var context = new ShopperContext(Scripted.Options<ShopperContext>(source));
        var shopper = new Shopper { Name = "Ada" };
        context.Set<Shopper>().Add(shopper);
        InternalEntry entry = context.StateManager.Find(shopper)!;
        Assert.Equal(["Id", "Name", "Origin", "Touched"], entry.EntityType.Properties.Select(property => property.Name));
        entry.Shadow[0] = ScalarValue.From("web");

        await context.SaveChangesAsync();

        Assert.Equal(
            ["INSERT INTO \"Shopper\" (\"Name\", \"Origin\") VALUES ($1, $2) RETURNING \"Id\", \"Touched\""],
            source.Sent[0]
        );
        Assert.Equal([(ScalarKind.String, (object?)"Ada"), (ScalarKind.String, "web")], source.Parameters[0]);
        Assert.Equal(12, shopper.Id);
        Assert.Equal([ScalarValue.From("web"), ScalarValue.From(First)], entry.Shadow);

        entry.Shadow[0] = ScalarValue.From("app");
        await context.SaveChangesAsync();

        Assert.Equal(["UPDATE \"Shopper\" SET \"Origin\" = $1 WHERE \"Id\" = $2 RETURNING \"Touched\""], source.Sent[1]);
        Assert.Equal([(ScalarKind.String, (object?)"app"), (ScalarKind.Int32, 12)], source.Parameters[1]);
        Assert.Equal([ScalarValue.From("app"), ScalarValue.From(Second)], entry.Shadow);
        Assert.Equal(EntityState.Unchanged, entry.State);
    }
}
