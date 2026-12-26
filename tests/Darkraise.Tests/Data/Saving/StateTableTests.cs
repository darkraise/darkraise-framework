using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;

namespace Darkraise.Tests.Data.Saving;

public sealed class StateTableTests
{
    private const string Ops = "Add,Attach,Update,Remove,=Added,=Unchanged,=Modified,=Deleted,=Detached";

    // Spec §3.3, one row per start state, one column per operation of Ops; * marks "Modified, all".
    private static readonly Dictionary<EntityState, string> Table = new()
    {
        [EntityState.Detached] = "Added,Unchanged,Modified*,Deleted,Added,Unchanged,Modified*,Deleted,Detached",
        [EntityState.Added] = "Added,Unchanged,Added,Detached,Added,Unchanged,Modified*,Detached,Detached",
        [EntityState.Unchanged] = "Added,Unchanged,Modified*,Deleted,Added,Unchanged,Modified*,Deleted,Detached",
        [EntityState.Modified] = "Added,Unchanged,Modified*,Deleted,Added,Unchanged,Modified*,Deleted,Detached",
        [EntityState.Deleted] = "Modified*,Unchanged,Modified*,Deleted,Added,Unchanged,Modified*,Deleted,Detached",
    };

    public static TheoryData<string, EntityState> Cells()
    {
        TheoryData<string, EntityState> cells = [];
        foreach (EntityState start in Table.Keys)
        {
            foreach (string op in Ops.Split(','))
                cells.Add(op, start);
        }
        return cells;
    }

    [Theory]
    [MemberData(nameof(Cells))]
    public void Every_cell_of_the_state_table(string op, EntityState start)
    {
        using var context = new SavingContext(SavingContext.Postgres());
        var stamp = new Stamp { Id = 1, Label = "a" };
        Reach(context, stamp, start);
        string cell = Table[start].Split(',')[Array.IndexOf(Ops.Split(','), op)];
        if (start is EntityState.Modified or EntityState.Deleted)
            stamp.Label = "changed";

        Apply(context, stamp, op);

        bool all = cell.EndsWith('*');
        var expected = Enum.Parse<EntityState>(cell.TrimEnd('*'));
        Assert.Equal(expected, context.Entry(stamp).State);
        InternalEntry? entry = context.StateManager.Find(stamp);
        if (expected == EntityState.Detached)
        {
            Assert.Null(entry);
            return;
        }

        Assert.NotNull(entry);
        Assert.Equal(all ? 1UL << 1 : 0UL, entry.ToWrite[0]);
        if (expected == EntityState.Unchanged && start is EntityState.Modified or EntityState.Deleted)
        {
            Span<ulong> changed = stackalloc ulong[1];
            context.Stamp.GetEntityType().Compare(stamp, entry.Snapshot!, changed);
            Assert.Equal(0UL, changed[0]);
        }
    }

    public static TheoryData<string, string, EntityState> DaggerCells() =>
        new()
        {
            { "note", "Attach", EntityState.Added },
            { "note", "Remove", EntityState.Detached },
            { "note", "=Unchanged", EntityState.Detached },
            { "note", "=Unchanged", EntityState.Added },
            { "note", "=Modified", EntityState.Detached },
            { "note", "=Modified", EntityState.Added },
            { "note", "=Deleted", EntityState.Detached },
            { "tag", "Remove", EntityState.Detached },
            { "tag", "=Unchanged", EntityState.Detached },
            { "tag", "=Modified", EntityState.Detached },
            { "tag", "=Deleted", EntityState.Detached },
        };

    [Theory]
    [MemberData(nameof(DaggerCells))]
    public void Generated_key_cells_throw(string entity, string op, EntityState start)
    {
        using var context = new SavingContext(SavingContext.Postgres());
        object target = entity == "note" ? new Note() : new Tag();
        if (start == EntityState.Added)
            Apply(context, target, "Add");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Apply(context, target, op));

        Assert.Contains(".Id:", error.Message, StringComparison.Ordinal);
        Assert.Contains("has not been assigned", error.Message, StringComparison.Ordinal);
        InternalEntry? entry = context.StateManager.Find(target);
        Assert.Equal(start, entry?.State ?? EntityState.Detached);
        if (entry is not null)
            Assert.Equal(0UL, entry.ToWrite[0]);
    }

    [Fact]
    public void Guid_key_gets_a_version_7_value()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        var added = new Tag();
        var kept = new Tag { Id = Guid.NewGuid() };
        Guid keptId = kept.Id;
        var assigned = new Tag();

        context.Tag.Add(added);
        context.Tag.Add(kept);
        context.Entry(assigned).State = EntityState.Added;

        Assert.Equal(7, added.Id.Version);
        Assert.Equal(keptId, kept.Id);
        Assert.Equal(7, assigned.Id.Version);
        Assert.NotEqual(added.Id, assigned.Id);
    }

    [Fact]
    public void Identity_conflicts_throw()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        var first = new Stamp { Id = 4711 };
        var second = new Stamp { Id = 4711 };
        context.Stamp.Attach(first);

        InvalidOperationException stamp = Assert.Throws<InvalidOperationException>(() => context.Stamp.Add(second));
        context.Pair.Attach(new Pair { A = 1, B = 2 });
        InvalidOperationException pair = Assert.Throws<InvalidOperationException>(() =>
            context.Pair.Attach(new Pair { A = 1, B = 2 })
        );
        var coded = new Coded();
        InvalidOperationException nullKey = Assert.Throws<InvalidOperationException>(() => context.Coded.Attach(coded));

        Assert.Contains("Stamp", stamp.Message, StringComparison.Ordinal);
        Assert.Contains("(Id)", stamp.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("4711", stamp.Message, StringComparison.Ordinal);
        Assert.Equal(EntityState.Unchanged, context.Entry(first).State);
        Assert.Equal(EntityState.Detached, context.Entry(second).State);
        Assert.Contains("(A, B)", pair.Message, StringComparison.Ordinal);
        Assert.Contains("Coded", nullKey.Message, StringComparison.Ordinal);
        Assert.Contains("(Code)", nullKey.Message, StringComparison.Ordinal);
        Assert.Equal(EntityState.Detached, context.Entry(coded).State);
    }

    [Fact]
    public void Added_generated_keys_share_no_slot()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        Note[] notes = [new(), new(), new()];

        context.Note.AddRange(notes);

        Assert.All(notes, note => Assert.Equal(EntityState.Added, context.Entry(note).State));
        RuntimeEntityType<Note> type = context.Note.GetEntityType();
        Assert.False(context.StateManager.TryGetTracked(type, ScalarValue.From(0), out Note? _));
    }

    [Fact]
    public void Entry_of_untracked_is_detached()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        var stamp = new Stamp { Id = 3 };

        Assert.Equal(EntityState.Detached, context.Entry(stamp).State);
        Assert.Null(context.StateManager.Find(stamp));

        context.Stamp.Add(stamp);
        Assert.Equal(EntityState.Added, context.Entry(stamp).State);
    }

    [Fact]
    public void Snapshot_failure_changes_nothing()
    {
        using var context = new SavingContext(SavingContext.Postgres());
        var mooded = new Mooded { Id = 1, Mood = (Mood)7 };

        Assert.Throws<InvalidOperationException>(() => context.Mooded.Attach(mooded));
        Assert.Equal(EntityState.Detached, context.Entry(mooded).State);

        context.Mooded.Add(mooded);
        Assert.Equal(EntityState.Added, context.Entry(mooded).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refused_value_is_named_with_sensitive_data_only(bool sensitive)
    {
        using var context = new SavingContext(
            new DbContextOptionsBuilder<SavingContext>()
                .UsePostgres(SavingContext.ConnectionString)
                .EnableSensitiveDataLogging(sensitive)
                .Options
        );
        var mooded = new Mooded { Id = 1, Mood = (Mood)7 };

        foreach (string op in new[] { "Attach", "Update" })
        {
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Track(context.Mooded, mooded, op));

            Assert.StartsWith("Mooded.Mood: the value has no member name in Mood", error.Message, StringComparison.Ordinal);
            Assert.Equal(sensitive, error.Message.EndsWith(" (7)", StringComparison.Ordinal));
            Assert.Equal(sensitive, error.InnerException is InvalidOperationException);
        }
    }

    private static void Reach(SavingContext context, Stamp stamp, EntityState start)
    {
        switch (start)
        {
            case EntityState.Added:
                context.Stamp.Add(stamp);
                break;
            case EntityState.Unchanged:
                context.Stamp.Attach(stamp);
                break;
            case EntityState.Modified:
                context.Stamp.Update(stamp);
                break;
            case EntityState.Deleted:
                context.Stamp.Attach(stamp);
                context.Stamp.Remove(stamp);
                break;
        }
        Assert.Equal(start, context.Entry(stamp).State);
    }

    private static void Apply(SavingContext context, object entity, string op)
    {
        if (op.StartsWith('='))
        {
            var state = Enum.Parse<EntityState>(op[1..]);
            if (entity is Note note)
                context.Entry(note).State = state;
            else if (entity is Tag tag)
                context.Entry(tag).State = state;
            else
                context.Entry((Stamp)entity).State = state;
            return;
        }

        switch (entity, op)
        {
            case (Note note, _):
                Track(context.Note, note, op);
                break;
            case (Tag tag, _):
                Track(context.Tag, tag, op);
                break;
            default:
                Track(context.Stamp, (Stamp)entity, op);
                break;
        }
    }

    private static void Track<TEntity>(global::Darkraise.Data.DbSet<TEntity> set, TEntity entity, string op)
        where TEntity : class
    {
        _ = op switch
        {
            "Add" => set.Add(entity),
            "Attach" => set.Attach(entity),
            "Update" => set.Update(entity),
            "Remove" => set.Remove(entity),
            _ => throw new ArgumentOutOfRangeException(nameof(op)),
        };
    }
}
