using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class DetectionTests
{
    [Fact]
    public void Changed_property_makes_entry_modified()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        var pair = new Pair
        {
            A = 1,
            B = 2,
            Value = "a",
        };
        var still = new Pair
        {
            A = 3,
            B = 4,
            Value = "b",
        };
        var stamp = new Stamp { Id = 1, Label = "a" };
        context.Pair.Attach(pair);
        context.Pair.Attach(still);
        context.Stamp.Update(stamp);

        pair.Value = "x";

        Assert.Equal(EntityState.Modified, context.Entry(pair).State);
        Assert.Equal(1UL << 2, context.StateManager.Find(pair)!.ToWrite[0]);
        Assert.Equal(EntityState.Unchanged, context.Entry(still).State);
        Assert.Equal(0UL, context.StateManager.Find(still)!.ToWrite[0]);
        Assert.Equal(EntityState.Modified, context.Entry(stamp).State);
        Assert.Equal(1UL << 1, context.StateManager.Find(stamp)!.ToWrite[0]);
    }

    [Fact]
    public void Detecting_every_entry_marks_each_changed_one()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        var first = new Stamp { Id = 1, Label = "a" };
        var second = new Stamp { Id = 2, Label = "b" };
        context.Stamp.Attach(first);
        context.Stamp.Attach(second);

        second.Label = "changed";
        context.StateManager.DetectChanges();

        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(first)!.State);
        Assert.Equal(EntityState.Modified, context.StateManager.Find(second)!.State);
        Assert.Equal(1UL << 1, context.StateManager.Find(second)!.ToWrite[0]);
    }

    public static TheoryData<bool, string> KeyAndGeneratedChanges() =>
        new()
        {
            { false, "Id" },
            { false, "Version" },
            { true, "Id" },
            { true, "Version" },
        };

    [Theory]
    [MemberData(nameof(KeyAndGeneratedChanges))]
    public void Changing_a_key_or_generated_property_throws(bool modified, string property)
    {
        using var context = new SavingContext(SavingContext.Postgres());
        var stamp = new Stamp { Id = 1, Label = "a" };
        if (modified)
            context.Stamp.Update(stamp);
        else
            context.Stamp.Attach(stamp);
        ulong marked = context.StateManager.Find(stamp)!.ToWrite[0];

        if (property == "Id")
            stamp.Id = 4242;
        else
            stamp.Version = 5151;

        InvalidOperationException fromEntry = Assert.Throws<InvalidOperationException>(() => context.Entry(stamp).State);
        InvalidOperationException fromAll = Assert.Throws<InvalidOperationException>(() => context.StateManager.DetectChanges());

        foreach (InvalidOperationException error in new[] { fromEntry, fromAll })
        {
            Assert.Contains("Stamp", error.Message, StringComparison.Ordinal);
            Assert.Contains($".{property}", error.Message, StringComparison.Ordinal);
            Assert.Contains(property == "Id" ? "delete and add" : "nothing to set", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(property == "Id" ? "4242" : "5151", error.Message, StringComparison.Ordinal);
        }

        InternalEntry entry = context.StateManager.Find(stamp)!;
        Assert.Equal(modified ? EntityState.Modified : EntityState.Unchanged, entry.State);
        Assert.Equal(marked, entry.ToWrite[0]);
    }

    [Fact]
    public void Added_keys_are_rekeyed()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        RuntimeEntityType<Note> type = context.Note.GetEntityType();
        var note = new Note();
        context.Note.Add(note);

        note.Id = 9;
        context.StateManager.PrepareAddedKeys();

        Assert.True(context.StateManager.TryGetTracked(type, ScalarValue.From(9), out Note? found));
        Assert.Same(note, found);

        note.Id = 10;
        context.StateManager.PrepareAddedKeys();

        Assert.False(context.StateManager.TryGetTracked(type, ScalarValue.From(9), out Note? _));
        Assert.True(context.StateManager.TryGetTracked(type, ScalarValue.From(10), out found));
        Assert.Same(note, found);
    }

    [Fact]
    public void Added_key_equal_to_a_tracked_one_throws_and_changes_nothing()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        RuntimeEntityType<Note> type = context.Note.GetEntityType();
        var attached = new Note { Id = 5 };
        var added = new Note();
        context.Note.Attach(attached);
        context.Note.Add(added);

        added.Id = 5;
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(context.StateManager.PrepareAddedKeys);

        Assert.Contains("Another instance of Note", error.Message, StringComparison.Ordinal);
        Assert.Contains("(Id)", error.Message, StringComparison.Ordinal);
        Assert.True(context.StateManager.TryGetTracked(type, ScalarValue.From(5), out Note? found));
        Assert.Same(attached, found);
        Assert.False(context.StateManager.Find(added)!.InKeyIndex);
    }

    [Fact]
    public void Added_keys_may_swap()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        RuntimeEntityType<Stamp> type = context.Stamp.GetEntityType();
        var first = new Stamp { Id = 1 };
        var second = new Stamp { Id = 2 };
        context.Stamp.Add(first);
        context.Stamp.Add(second);

        (first.Id, second.Id) = (2, 1);
        context.StateManager.PrepareAddedKeys();

        Assert.True(context.StateManager.TryGetTracked(type, ScalarValue.From(1), out Stamp? one));
        Assert.True(context.StateManager.TryGetTracked(type, ScalarValue.From(2), out Stamp? two));
        Assert.Same(second, one);
        Assert.Same(first, two);
    }

    [Fact]
    public void Two_added_keys_made_equal_throw()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        RuntimeEntityType<Pair> type = context.Pair.GetEntityType();
        var first = new Pair { A = 1, B = 1 };
        var second = new Pair { A = 2, B = 2 };
        context.Pair.Add(first);
        context.Pair.Add(second);

        (second.A, second.B) = (1, 1);

        Assert.Throws<InvalidOperationException>(context.StateManager.PrepareAddedKeys);
        Assert.True(
            context.StateManager.TryGetTracked(type, new CompositeKey([ScalarValue.From(2), ScalarValue.From(2)]), out Pair? kept)
        );
        Assert.Same(second, kept);
    }

    [Fact]
    public void Object_ranges_track_each_runtime_type()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        var note = new Note();
        var tag = new Tag();
        var pair = new Pair { A = 1, B = 2 };

        context.AddRange(note, tag, pair);

        Assert.Equal(EntityState.Added, context.Entry(note).State);
        Assert.Equal(EntityState.Added, context.Entry(tag).State);
        Assert.Equal(EntityState.Added, context.Entry(pair).State);
        Assert.Same(context.Tag.GetEntityType(), context.StateManager.Find(tag)!.EntityType);

        var refused = new Note();
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            context.AddRange(refused, "not an entity")
        );
        Assert.Contains("System.String", error.Message, StringComparison.Ordinal);
        Assert.Equal(EntityState.Detached, context.Entry(refused).State);

        var first = new Stamp { Id = 1 };
        var second = new Stamp { Id = 2 };
        context.Attach(first);
        context.Attach(second);
        context.RemoveRange(new List<object> { first, second });
        Assert.Equal(EntityState.Deleted, context.Entry(first).State);
        Assert.Equal(EntityState.Deleted, context.Entry(second).State);

        var third = new Stamp { Id = 3 };
        context.AddRange(new List<object> { third });
        Assert.Equal(EntityState.Added, context.Entry(third).State);
        context.RemoveRange(third);
        Assert.Equal(EntityState.Detached, context.Entry(third).State);
    }

    [Fact]
    public void Generic_context_members()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        using var other = new SavingContext(SavingContext.Postgres());

        Compare(context.Add(new Stamp { Id = 1 }), s => other.Stamp.Add(s));
        Compare(context.Attach(new Stamp { Id = 2 }), s => other.Stamp.Attach(s));
        Compare(context.Update(new Stamp { Id = 3 }), s => other.Stamp.Update(s));

        var removed = new Stamp { Id = 4 };
        var removedThere = new Stamp { Id = 4 };
        context.Attach(removed);
        other.Stamp.Attach(removedThere);
        EntityEntry<Stamp> entry = context.Remove(removed);
        Assert.Same(removed, entry.Entity);
        Assert.Equal(other.Stamp.Remove(removedThere).State, entry.State);
        Assert.Equal(EntityState.Deleted, context.Entry(removed).State);

        void Compare(EntityEntry<Stamp> fromContext, Func<Stamp, EntityEntry<Stamp>> fromSet)
        {
            EntityEntry<Stamp> fromOther = fromSet(new Stamp { Id = fromContext.Entity.Id });
            Assert.Equal(fromOther.State, fromContext.State);
            Assert.Same(fromContext.Entity, context.Entry(fromContext.Entity).Entity);
            Assert.Equal(fromContext.State, context.Entry(fromContext.Entity).State);
        }
    }

    [Fact]
    public async Task Change_past_the_64th_property_is_saved()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new WideContext(Scripted.Options<WideContext>(source));
        var wide = new Wide { Id = 1 };
        context.Wide.Attach(wide);

        wide.P01 = 7;
        wide.P64 = 9;

        Assert.Equal(EntityState.Modified, context.Entry(wide).State);
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(["UPDATE \"Wide\" SET \"P01\" = $1, \"P64\" = $2 WHERE \"Id\" = $3"], source.Sent[0]);
        Assert.Equal(EntityState.Unchanged, context.Entry(wide).State);
    }

    public sealed class Wide
    {
        public int Id { get; set; }

        public int P00 { get; set; }

        public int P01 { get; set; }

        public int P02 { get; set; }

        public int P03 { get; set; }

        public int P04 { get; set; }

        public int P05 { get; set; }

        public int P06 { get; set; }

        public int P07 { get; set; }

        public int P08 { get; set; }

        public int P09 { get; set; }

        public int P10 { get; set; }

        public int P11 { get; set; }

        public int P12 { get; set; }

        public int P13 { get; set; }

        public int P14 { get; set; }

        public int P15 { get; set; }

        public int P16 { get; set; }

        public int P17 { get; set; }

        public int P18 { get; set; }

        public int P19 { get; set; }

        public int P20 { get; set; }

        public int P21 { get; set; }

        public int P22 { get; set; }

        public int P23 { get; set; }

        public int P24 { get; set; }

        public int P25 { get; set; }

        public int P26 { get; set; }

        public int P27 { get; set; }

        public int P28 { get; set; }

        public int P29 { get; set; }

        public int P30 { get; set; }

        public int P31 { get; set; }

        public int P32 { get; set; }

        public int P33 { get; set; }

        public int P34 { get; set; }

        public int P35 { get; set; }

        public int P36 { get; set; }

        public int P37 { get; set; }

        public int P38 { get; set; }

        public int P39 { get; set; }

        public int P40 { get; set; }

        public int P41 { get; set; }

        public int P42 { get; set; }

        public int P43 { get; set; }

        public int P44 { get; set; }

        public int P45 { get; set; }

        public int P46 { get; set; }

        public int P47 { get; set; }

        public int P48 { get; set; }

        public int P49 { get; set; }

        public int P50 { get; set; }

        public int P51 { get; set; }

        public int P52 { get; set; }

        public int P53 { get; set; }

        public int P54 { get; set; }

        public int P55 { get; set; }

        public int P56 { get; set; }

        public int P57 { get; set; }

        public int P58 { get; set; }

        public int P59 { get; set; }

        public int P60 { get; set; }

        public int P61 { get; set; }

        public int P62 { get; set; }

        public int P63 { get; set; }

        public int P64 { get; set; }

        public int P65 { get; set; }

        public int P66 { get; set; }

        public int P67 { get; set; }

        public int P68 { get; set; }

        public int P69 { get; set; }
    }

    private sealed class WideContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Wide> Wide => Set<Wide>();
    }
}
