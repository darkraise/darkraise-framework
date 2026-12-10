using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

/// <summary>The statements of a split query after its first, each text with its parameters, and their shaper.</summary>
/// <param name="Statements">One per collection include, in tree order.</param>
/// <param name="Shaper">The shaper of every statement's rows.</param>
[Experimental("DRDATA001")]
internal sealed record SplitText(
    IReadOnlyList<(string Sql, IReadOnlyList<ParameterPlan> Parameters)> Statements,
    SplitShaper Shaper
)
{
    /// <summary>
    /// Each statement's list placeholders when any statement is a template (<see cref="QueryText.Lists"/>); empty
    /// otherwise.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<SqlListHole>> Lists { get; init; } = [];
}

/// <summary>
/// The shapers of a split query (spec §3.8): the first statement's entities with their reference includes, then each
/// collection statement's rows, attached to an owner an earlier statement loaded. Built once per text; each execution
/// assembles its graph in a <see cref="SplitAssembly"/>.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class SplitShaper
{
    /// <summary>The shapers of <paramref name="rootPlan"/>'s entities and of each statement of <paramref name="plans"/>.</summary>
    /// <param name="root">The include tree of the entities the first statement returns.</param>
    /// <param name="rootPlan">The first statement's projection: the entity with its reference includes.</param>
    /// <param name="plans">The plan of each later statement, in statement order.</param>
    public SplitShaper(IncludeNode root, EntityProjection rootPlan, IReadOnlyList<SplitPlan> plans)
    {
        Root = root;
        RootShaper = ShaperFactory.RowShaper(rootPlan);
        RootReferences = ShaperFactory.Children(rootPlan.Includes);
        Levels =
        [
            .. plans.Select(plan => new Level(
                plan.Owner,
                ShaperFactory.RowShaper(plan.OwnerKey),
                ShaperFactory.Children([plan.Include])[0]
            )),
        ];
    }

    internal IncludeNode Root { get; }

    internal IEntityRowShaper RootShaper { get; }

    internal IncludeChild[] RootReferences { get; }

    internal Level[] Levels { get; }

    /// <summary>Starts one execution's graph.</summary>
    public SplitAssembly Begin(ShapingContext context) => new(this, context);

    // A collection statement: the node owning the collection, the reader of the owner's key in its leading columns, and
    // the collection's shapers with its reference includes.
    internal sealed record Level(IncludeNode Owner, IEntityRowShaper OwnerKey, IncludeChild Child);
}

/// <summary>
/// One execution of a split query: the entities each include node loaded, by key, so that a collection row joins an owner
/// this query loaded, never one found only in the identity map. A row whose owner is not among them was added between
/// the statements: it is discarded before it is shaped, so it is never tracked, and counted.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class SplitAssembly(SplitShaper shaper, ShapingContext context)
{
    private readonly Dictionary<IncludeNode, Dictionary<object, List<object>>> loaded = [];

    // Without tracking, an owner's collection holds each key once, though the owner's root rows may repeat.
    private readonly HashSet<Seen> seen = [];

    /// <summary>The first statement's entities, in row order.</summary>
    public List<object> Roots { get; } = [];

    /// <summary>The collection rows discarded because their owner was not loaded.</summary>
    public int Orphans { get; private set; }

    /// <summary>Shapes a row of the first statement.</summary>
    public void Root(RowReader reader)
    {
        object entity = shaper.RootShaper.ShapeEntity(reader, context)!;
        Roots.Add(entity);
        Register(shaper.Root, shaper.RootShaper.KeyOf(reader), entity);
        References(reader, entity, shaper.RootReferences);
    }

    /// <summary>
    /// Ends collection statement <paramref name="statement"/>, whose rows were all read: every loaded owner's navigation
    /// is loaded, rows or none. A statement that fails leaves the flags unset, so a later explicit load still queries.
    /// </summary>
    public void End(int statement)
    {
        SplitShaper.Level level = shaper.Levels[statement];
        if (!context.Tracking || !loaded.TryGetValue(level.Owner, out Dictionary<object, List<object>>? owners))
            return;
        foreach (List<object> instances in owners.Values)
        {
            foreach (object owner in instances)
            {
                if (context.Manager.Find(owner) is { } entry)
                    entry.Loaded[level.Child.Plan.Slot] = true;
            }
        }
    }

    /// <summary>Shapes a row of collection statement <paramref name="statement"/>.</summary>
    public void Row(int statement, RowReader reader)
    {
        SplitShaper.Level level = shaper.Levels[statement];
        IncludeChild child = level.Child;
        if (
            !loaded.TryGetValue(level.Owner, out Dictionary<object, List<object>>? owners)
            || !owners.TryGetValue(level.OwnerKey.KeyOf(reader), out List<object>? instances)
        )
        {
            Orphans++;
            return;
        }

        object key = child.Target.KeyOf(reader);
        if (context.Tracking)
        {
            // The target is tracked before the join row that connects it to its owner; fix-up connects them.
            object tracked = child.Target.ShapeEntity(reader, context)!;
            child.Row?.ShapeEntity(reader, context);
            Register(child.Plan.Node, key, tracked);
            References(reader, tracked, child.Children);
            return;
        }
        foreach (object owner in instances)
        {
            if (!seen.Add(new Seen(owner, child, key)))
                continue;
            object target = child.Target.ShapeEntity(reader, context)!;
            child.Attach(owner, target);
            Register(child.Plan.Node, key, target);
            References(reader, target, child.Children);
        }
    }

    // A row's reference includes, as the single query shapes them.
    private void References(RowReader reader, object owner, IncludeChild[] children)
    {
        foreach (IncludeChild child in children)
        {
            if (context.Tracking && context.Manager.Find(owner) is { } entry)
                entry.Loaded[child.Plan.Slot] = true;
            if (child.Target.IsAbsent(reader))
                continue;
            object target = child.Target.ShapeEntity(reader, context)!;
            if (!context.Tracking)
                child.Attach(owner, target);
            Register(child.Plan.Node, child.Target.KeyOf(reader), target);
            References(reader, target, child.Children);
        }
    }

    // Tracking resolves one instance per key; without tracking every shaped instance owns its own collections.
    private void Register(IncludeNode node, object key, object entity)
    {
        if (!loaded.TryGetValue(node, out Dictionary<object, List<object>>? byKey))
            loaded[node] = byKey = [];
        if (!byKey.TryGetValue(key, out List<object>? instances))
            byKey[key] = instances = [];
        if (!context.Tracking || instances.Count == 0)
            instances.Add(entity);
    }

    // A collection member by its owner instance (never the owner's own Equals), the navigation and the member's key.
    private readonly struct Seen(object owner, IncludeChild child, object key) : IEquatable<Seen>
    {
        private readonly object owner = owner;
        private readonly IncludeChild child = child;
        private readonly object key = key;

        public bool Equals(Seen other) =>
            ReferenceEquals(owner, other.owner) && ReferenceEquals(child, other.child) && key.Equals(other.key);

        public override bool Equals(object? obj) => obj is Seen other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(owner), child, key);
    }
}
