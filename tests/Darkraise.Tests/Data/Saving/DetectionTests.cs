using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;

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
}
