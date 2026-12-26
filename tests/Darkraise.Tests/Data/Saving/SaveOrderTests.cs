using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed class SaveOrderTests
{
    [Fact]
    public async Task Principals_before_dependents()
    {
        // Inserts tracked dependents first: the order follows the foreign keys.
        await using (var context = Shop())
        {
            var line = new Rel.Line { OrderId = 10, LineNo = 1 };
            var order = new Rel.Order { Id = 10, CustomerId = 1 };
            var customer = new Rel.Customer { Id = 1 };
            context.Add(line);
            context.Add(order);
            context.Add(customer);

            Assert.Equal(
                [(SaveKind.Insert, customer), (SaveKind.Insert, order), (SaveKind.Insert, (object)line)],
                Steps(Commands(context))
            );
        }

        // Deletes tracked principals first: a dependent's delete precedes its principal's.
        await using (var context = Shop())
        {
            var customer = new Rel.Customer { Id = 1 };
            var order = new Rel.Order { Id = 10, CustomerId = 1 };
            var line = new Rel.Line { OrderId = 10, LineNo = 1 };
            context.Attach(customer);
            context.Attach(order);
            context.Attach(line);
            context.Remove(customer);

            Assert.Equal(
                [(SaveKind.Delete, line), (SaveKind.Delete, order), (SaveKind.Delete, (object)customer)],
                Steps(Commands(context))
            );
        }

        // A join row follows both inserts and precedes either delete.
        await using (var context = new Rel.TaggedContext(Scripted.Options<Rel.TaggedContext>(new ScriptedSource())))
        {
            var join = new Rel.ArticleLabel { ArticleId = 1, LabelId = 2 };
            var article = new Rel.Article { Id = 1 };
            var label = new Rel.Label { Id = 2 };
            context.Add(join);
            context.Add(article);
            context.Add(label);

            Assert.Equal(
                [(SaveKind.Insert, article), (SaveKind.Insert, label), (SaveKind.Insert, (object)join)],
                Steps(Commands(context))
            );
        }
        await using (var context = new Rel.TaggedContext(Scripted.Options<Rel.TaggedContext>(new ScriptedSource())))
        {
            var article = new Rel.Article { Id = 1 };
            var label = new Rel.Label { Id = 2 };
            var join = new Rel.ArticleLabel { ArticleId = 1, LabelId = 2 };
            context.Attach(article);
            context.Attach(label);
            context.Attach(join);
            context.Remove(article);
            context.Remove(label);

            Assert.Equal(
                [(SaveKind.Delete, join), (SaveKind.Delete, article), (SaveKind.Delete, (object)label)],
                Steps(Commands(context))
            );
        }
    }

    [Fact]
    public async Task Unrelated_rows_keep_todays_order()
    {
        await using var context = Shop();
        var first = new Rel.Customer { Id = 1 };
        var second = new Rel.Customer { Id = 2 };
        var third = new Rel.Customer { Id = 3 };
        context.Attach(first);
        context.Attach(second);
        context.Attach(third);
        var fourth = new Rel.Customer { Id = 4 };
        context.Add(fourth);
        second.Name = "renamed";
        context.Remove(third);
        context.Remove(first);

        List<SaveCommand> commands = Commands(context);

        Assert.Equal(
            [(SaveKind.Delete, first), (SaveKind.Delete, third), (SaveKind.Update, second), (SaveKind.Insert, (object)fourth)],
            Steps(commands)
        );
        Assert.All(commands, command => Assert.Empty(command.PrecedingCommands));
        Assert.All(commands, command => Assert.Empty(command.References));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unique_index_release_before_take(bool takerTrackedFirst)
    {
        // Two tracked passports: the first moves to a new customer, the second takes its old customer, so its update takes
        // the unique foreign-key value the first one's update releases.
        await using var context = Shop();
        var owner = new Rel.Customer { Id = 1 };
        var other = new Rel.Customer { Id = 3 };
        var moved = new Rel.Passport { Id = 1, CustomerId = 1 };
        var taker = new Rel.Passport { Id = 2, CustomerId = 3 };
        context.Attach(owner);
        context.Attach(other);
        if (takerTrackedFirst)
            context.Attach(taker);
        context.Attach(moved);
        if (!takerTrackedFirst)
            context.Attach(taker);

        var fresh = new Rel.Customer { Name = "new" };
        moved.Customer = fresh;
        context.StateManager.DetectChanges();
        taker.Customer = owner;

        Assert.Equal(
            [(SaveKind.Insert, fresh), (SaveKind.Update, moved), (SaveKind.Update, (object)taker)],
            Steps(Commands(context))
        );
    }

    [Fact]
    public async Task Unique_index_release_before_new_take()
    {
        await using var context = Shop();
        var owner = new Rel.Customer { Id = 1 };
        var moved = new Rel.Passport { Id = 1, CustomerId = 1 };
        context.Attach(owner);
        context.Attach(moved);
        var fresh = new Rel.Customer { Name = "new" };
        moved.Customer = fresh;
        context.StateManager.DetectChanges();
        var taker = new Rel.Passport { Id = 2, Customer = owner };
        context.Add(taker);

        List<SaveCommand> commands = Commands(context);

        Assert.Equal([(SaveKind.Insert, fresh), (SaveKind.Update, moved), (SaveKind.Insert, (object)taker)], Steps(commands));
        Assert.Contains(1, commands[2].PrecedingCommands);
    }

    [Fact]
    public async Task Cycles()
    {
        // Two new entities that require each other: the save fails before any I/O.
        var source = new ScriptedSource();
        await using (var context = new RequiredCycleContext(Scripted.Options<RequiredCycleContext>(source)))
        {
            var hen = new Hen();
            var egg = new Egg { Hen = hen };
            hen.Egg = egg;
            context.Add(hen);

            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                context.SaveChangesAsync()
            );
            Assert.Equal(
                "The save holds a cycle of required foreign keys: Egg.Hen -> Hen.Egg; make one of them optional.",
                error.Message
            );
            Assert.Empty(source.Sent);
            Assert.Equal(EntityState.Added, context.Entry(hen).State);
            Assert.Equal(EntityState.Added, context.Entry(egg).State);
        }

        // The same cycle through an optional key: the egg is inserted with the key NULL, and one update sets it after the
        // hen's insert.
        await using (var context = new OptionalCycleContext(Scripted.Options<OptionalCycleContext>(new ScriptedSource())))
        {
            var hen = new Hen();
            var egg = new Egg { Hen = hen };
            hen.Egg = egg;
            context.Add(hen);

            List<SaveCommand> commands = Commands(context);

            Assert.Equal([(SaveKind.Insert, egg), (SaveKind.Insert, hen), (SaveKind.Update, (object)egg)], Steps(commands));
            int henId = Parameter(commands[0], "HenId");
            Assert.True(commands[0].IsNulled(henId));
            Assert.DoesNotContain(commands[0].References, reference => reference.Parameter == henId);
            Assert.Contains((Parameter(commands[1], "EggId"), new ReadBackReference(0, 0)), commands[1].References);
            Assert.Contains((Parameter(commands[2], "HenId"), new ReadBackReference(1, 0)), commands[2].References);
            Assert.Contains((Parameter(commands[2], "Id"), new ReadBackReference(0, 0)), commands[2].References);
            Assert.StartsWith("UPDATE \"Egg\" SET \"HenId\" = $1 WHERE \"Id\" = $2", commands[2].Sql, StringComparison.Ordinal);
        }

        // Two tracked rows deleting each other through an optional key: one update sets that key NULL before the
        // principal's delete, and the dependent's own delete follows it.
        await using (var context = new OptionalCycleContext(Scripted.Options<OptionalCycleContext>(new ScriptedSource())))
        {
            var (hen, egg) = AttachedCycle(context);
            context.Remove(egg);
            context.Remove(hen);

            List<SaveCommand> commands = Commands(context);

            Assert.Equal([(SaveKind.Update, egg), (SaveKind.Delete, hen), (SaveKind.Delete, (object)egg)], Steps(commands));
            Assert.True(commands[0].IsNulled(Parameter(commands[0], "HenId")));
            Assert.StartsWith("UPDATE \"Egg\" SET \"HenId\" = $1 WHERE \"Id\" = $2", commands[0].Sql, StringComparison.Ordinal);
            Assert.Contains(0, commands[1].PrecedingCommands);
            Assert.Contains(0, commands[2].PrecedingCommands);
        }

        // The same rows through required keys only: the save fails, its steps read dependent to principal as on inserts.
        await using (var context = new RequiredCycleContext(Scripted.Options<RequiredCycleContext>(new ScriptedSource())))
        {
            var (hen, egg) = AttachedCycle(context);
            context.Remove(egg);
            context.Remove(hen);

            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Commands(context));
            Assert.Equal(
                "The save holds a cycle of required foreign keys: Egg.Hen -> Hen.Egg; make one of them optional.",
                error.Message
            );
        }

        // An attached cycle whose keys already agree changes nothing.
        await using (var context = new OptionalCycleContext(Scripted.Options<OptionalCycleContext>(new ScriptedSource())))
        {
            var (hen, egg) = AttachedCycle(context);

            Assert.Equal(EntityState.Unchanged, context.Entry(hen).State);
            Assert.Equal(EntityState.Unchanged, context.Entry(egg).State);
            Assert.Same(egg, hen.Egg);
            Assert.Same(hen, egg.Hen);
            Assert.Equal((2, 1), (hen.EggId, egg.HenId));
            Assert.Empty(Commands(context));
        }

        // A new three-level tree: parent before child, each child's parent key a reference.
        await using (var context = new Rel.TreeContext(Scripted.Options<Rel.TreeContext>(new ScriptedSource())))
        {
            var grandchild = new Rel.Folder();
            var child = new Rel.Folder { Children = [grandchild] };
            var root = new Rel.Folder { Children = [child] };
            context.Add(root);

            List<SaveCommand> commands = Commands(context);

            Assert.Equal(
                [(SaveKind.Insert, root), (SaveKind.Insert, child), (SaveKind.Insert, (object)grandchild)],
                Steps(commands)
            );
            Assert.Contains((Parameter(commands[1], "ParentId"), new ReadBackReference(0, 0)), commands[1].References);
            Assert.Contains((Parameter(commands[2], "ParentId"), new ReadBackReference(1, 0)), commands[2].References);
        }
    }

    [Fact]
    public async Task Unique_index_cycles_keep_the_foreign_key_order()
    {
        // Two tracked rows swapping a unique value: no order satisfies both, so the updates keep today's order and the
        // server decides.
        await using (var context = new NodeContext(Scripted.Options<NodeContext>(new ScriptedSource())))
        {
            var first = new Node { Id = 1, Code = "a" };
            var second = new Node { Id = 2, Code = "b" };
            context.Attach(first);
            context.Attach(second);
            first.Code = "b";
            second.Code = "a";

            Assert.Equal([(SaveKind.Update, first), (SaveKind.Update, (object)second)], Steps(Commands(context)));
        }

        // A tracked row releases a code a new row takes, and points at that new row: the unique edge is dropped, and the
        // foreign key orders the insert first.
        await using (var context = new NodeContext(Scripted.Options<NodeContext>(new ScriptedSource())))
        {
            var moved = new Node { Id = 1, Code = "k" };
            context.Attach(moved);
            var taker = new Node { Id = 2, Code = "k" };
            context.Add(taker);
            moved.Code = "m";
            moved.Parent = taker;

            Assert.Equal([(SaveKind.Insert, taker), (SaveKind.Update, (object)moved)], Steps(Commands(context)));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cycle_of_three_types_names_its_path(bool deleted)
    {
        var source = new ScriptedSource();
        await using var context = new TriangleContext(Scripted.Options<TriangleContext>(source));
        var a = new CornerA { Id = 1 };
        var b = new CornerB { Id = 2 };
        var c = new CornerC { Id = 3, A = a };
        (a.B, b.C) = (b, c);
        if (deleted)
        {
            (a.BId, b.CId, c.AId) = (2, 3, 1);
            context.Attach(a);
            context.Remove(a);
            context.Remove(b);
            context.Remove(c);
        }
        else
        {
            context.Add(a);
        }

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());

        Assert.Equal(
            "The save holds a cycle of required foreign keys: CornerA.B -> CornerB.C -> CornerC.A; make one of them optional.",
            error.Message
        );
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task A_replaced_unique_row_hands_its_child_over()
    {
        // The old row's delete waits for its child to let go, the new row's insert for the code the delete frees, and the
        // child's move for that insert: the child is set NULL first and moved last.
        await using var context = new NodeContext(Scripted.Options<NodeContext>(new ScriptedSource()));
        var old = new Node { Id = 1, Code = "k" };
        var child = new Node
        {
            Id = 2,
            Code = "c",
            ParentId = 1,
        };
        context.Attach(old);
        context.Attach(child);
        context.Remove(old);
        var fresh = new Node { Id = 3, Code = "k" };
        context.Add(fresh);
        child.Parent = fresh;

        List<SaveCommand> commands = Commands(context);

        Assert.Equal(
            [(SaveKind.Update, child), (SaveKind.Delete, old), (SaveKind.Insert, fresh), (SaveKind.Update, (object)child)],
            Steps(commands)
        );
        Assert.True(commands[0].IsNulled(Parameter(commands[0], "ParentId")));
        Assert.False(commands[3].IsNulled(Parameter(commands[3], "ParentId")));
        Assert.Equal(3, child.ParentId);
    }

    [Fact]
    public async Task Walk_fix_up_is_taken_back_with_the_walk()
    {
        // A walk's late fix-up (a cycle's dependent moving to its principal) is recorded in the walk's log, so a walk
        // that fails after it leaves the dependent's key and navigation as they were.
        await using var context = new OptionalCycleContext(Scripted.Options<OptionalCycleContext>(new ScriptedSource()));
        var egg = new Egg { Id = 2, HenId = 7 };
        var hen = new Hen { Id = 1, EggId = 2 };
        context.Attach(egg);
        context.Attach(hen);
        StateManager manager = context.StateManager;
        InternalEntry entry = manager.Find(egg)!;
        RuntimeNavigation toHen = entry.EntityType.FindNavigation(nameof(Egg.Hen))!;
        List<Action> log = [];
        manager.WalkLog = log;
        try
        {
            manager.Fixer.InWalk(() => manager.Fixer.NavigationChanged(entry, toHen, null, hen));
        }
        finally
        {
            manager.WalkLog = null;
        }
        Assert.Equal(1, egg.HenId);
        Assert.Same(hen, egg.Hen);

        for (int i = log.Count - 1; i >= 0; i--)
            log[i]();

        Assert.Equal(7, egg.HenId);
        Assert.Null(egg.Hen);
    }

    [Fact]
    public async Task Generated_keys_are_references()
    {
        await using var context = Shop();
        var line = new Rel.Line { LineNo = 1, Item = "pen" };
        var order = new Rel.Order { Lines = [line] };
        var customer = new Rel.Customer { Name = "Ada", Orders = [order] };
        context.Add(customer);

        List<SaveCommand> commands = Commands(context);

        Assert.Equal([(SaveKind.Insert, customer), (SaveKind.Insert, order), (SaveKind.Insert, (object)line)], Steps(commands));
        Assert.Equal(0, Array.IndexOf(commands[0].Returning, Property(commands[0], "Id")));
        Assert.Equal([(Parameter(commands[1], "CustomerId"), new ReadBackReference(0, 0))], commands[1].References);
        Assert.Equal([(Parameter(commands[2], "OrderId"), new ReadBackReference(1, 0))], commands[2].References);
        Assert.Equal([0], commands[1].PrecedingCommands);
        Assert.Equal([1], commands[2].PrecedingCommands);
    }

    private static Rel.ShopContext Shop() => new(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));

    // A hen and its egg, each the other's principal, attached with keys that agree.
    private static (Hen Hen, Egg Egg) AttachedCycle(DbContext context)
    {
        var hen = new Hen { Id = 1, EggId = 2 };
        var egg = new Egg
        {
            Id = 2,
            HenId = 1,
            Hen = hen,
        };
        hen.Egg = egg;
        context.Attach(hen);
        return (hen, egg);
    }

    private static List<SaveCommand> Commands(DbContext context)
    {
        StateManager manager = context.StateManager;
        manager.DetectChanges();
        IReadOnlyList<InternalEntry> pending = manager.Pending();
        manager.PrepareAddedKeys();
        return SaveCommandBuilder.Build(context, pending);
    }

    private static List<(SaveKind, object)> Steps(List<SaveCommand> commands) =>
        [.. commands.Select(command => (command.Kind, command.Entry.Entity))];

    private static int Property(SaveCommand command, string name) =>
        command.Entry.EntityType.Properties.First(property => property.Name == name).Index;

    private static int Parameter(SaveCommand command, string name)
    {
        int position = -1;
        for (int i = 0; i < command.Parameters.Count; i++)
        {
            if (command.Parameters[i] == Property(command, name))
                position = i;
        }
        return position;
    }

    public sealed class Hen
    {
        public int Id { get; set; }

        public int EggId { get; set; }

        public Egg Egg { get; set; } = null!;
    }

    public sealed class Egg
    {
        public int Id { get; set; }

        public int? HenId { get; set; }

        public Hen? Hen { get; set; }
    }

    public sealed class Node
    {
        public int Id { get; set; }

        public string Code { get; set; } = "";

        public int? ParentId { get; set; }

        public Node? Parent { get; set; }
    }

    public sealed class NodeContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Node>().HasIndex(node => node.Code).IsUnique();
            modelBuilder.Entity<Node>().HasOne(node => node.Parent).WithMany().HasForeignKey(node => node.ParentId);
        }
    }

    public sealed class CornerA
    {
        public int Id { get; set; }

        public int BId { get; set; }

        public CornerB B { get; set; } = null!;
    }

    public sealed class CornerB
    {
        public int Id { get; set; }

        public int CId { get; set; }

        public CornerC C { get; set; } = null!;
    }

    public sealed class CornerC
    {
        public int Id { get; set; }

        public int AId { get; set; }

        public CornerA A { get; set; } = null!;
    }

    /// <summary>Three types, each requiring the next.</summary>
    public sealed class TriangleContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<CornerA>().HasOne(a => a.B).WithMany().HasForeignKey(a => a.BId);
            modelBuilder.Entity<CornerB>().HasOne(b => b.C).WithMany().HasForeignKey(b => b.CId);
            modelBuilder.Entity<CornerC>().HasOne(c => c.A).WithMany().HasForeignKey(c => c.AId);
        }
    }

    public sealed class RequiredCycleContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Hen>().HasOne(hen => hen.Egg).WithMany().HasForeignKey(hen => hen.EggId);
            modelBuilder.Entity<Egg>().HasOne(egg => egg.Hen).WithMany().HasForeignKey(egg => egg.HenId).IsRequired();
        }
    }

    public sealed class OptionalCycleContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Hen>().HasOne(hen => hen.Egg).WithMany().HasForeignKey(hen => hen.EggId);
            modelBuilder.Entity<Egg>().HasOne(egg => egg.Hen).WithMany().HasForeignKey(egg => egg.HenId);
        }
    }
}
