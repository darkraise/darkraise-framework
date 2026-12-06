using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// Tracks the graph an untracked argument of Add, Attach, Update or Remove reaches through its reference, collection and
/// skip navigations (spec §3.4 Graph tracking, §3.3 join rows, R12, R14), all or nothing.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class GraphWalker(StateManager manager)
{
    /// <summary>
    /// Tracks <paramref name="root"/> and every untracked entity it reaches by <paramref name="operation"/>'s cell; under
    /// Remove, the whole graph is attached by Attach's cell first, with its fix-up, and then the root alone takes Remove's
    /// (Deleted, or Detached when the attach gave Added: R12). An entity already tracked keeps its state and the walk does
    /// not go through it; one a walked principal's navigation holds as a dependent moves to that principal. A skip
    /// navigation's pair without a tracked join row gets one: Added under Add and Discover, Unchanged (or Added, when an
    /// end's key is pending) otherwise. Principals are tracked before their dependents where no cycle prevents it. When any
    /// step throws, every change of the walk is taken back and nothing it reached stays tracked.
    /// <paramref name="rootPrincipals"/> names tracked principals of the root, per foreign key, that the caller reached it
    /// from (change detection's collection).
    /// </summary>
    /// <returns>The entries the walk tracked, in tracking order.</returns>
    public IReadOnlyList<InternalEntry> Walk(
        RuntimeEntityType type,
        object root,
        TrackOperation operation,
        IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? rootPrincipals = null
    )
    {
        List<Node> nodes = Collect(
            type,
            root,
            out List<(RuntimeSkipNavigation Skip, Node From, object To)> pairs,
            out List<(Node Principal, RuntimeNavigation Navigation, object Dependent)> trackedDependents
        );
        TrackOperation reached = operation == TrackOperation.Remove ? TrackOperation.Attach : operation;
        TrackOperation joined = operation is TrackOperation.Add or TrackOperation.Discover
            ? TrackOperation.Add
            : TrackOperation.Attach;

        List<InternalEntry> tracked = [];
        List<Action>? outer = manager.WalkLog;
        List<Action> log = [];
        manager.WalkLog = log;
        var step = new Step(manager);
        try
        {
            List<(Node Dependent, RuntimeForeignKey Key, Node Principal)>? late = null;
            foreach (Node node in PrincipalsFirst(nodes))
            {
                List<(RuntimeForeignKey Key, InternalEntry Principal)>? named =
                    node == nodes[0] && rootPrincipals is { Count: > 0 } ? [.. rootPrincipals] : null;
                foreach ((RuntimeForeignKey foreignKey, Node principal) in node.Principals ?? [])
                {
                    if (principal.Entry is { } entry)
                        (named ??= []).Add((foreignKey, entry));
                    else
                        (late ??= []).Add((node, foreignKey, principal));
                }
                node.Entry = step.Track(node.Type, node.Entity, reached, named);
                if (node.Entry is not null)
                    tracked.Add(node.Entry);
            }

            // On a cycle a dependent is tracked before its principal: it moves to that principal once both are tracked,
            // so it takes the principal's key, or waits for it when the save generates it.
            foreach ((Node dependent, RuntimeForeignKey foreignKey, Node principal) in late ?? [])
            {
                if (dependent.Entry is not { } entry || principal.Entry is not { } held)
                    continue;
                manager.Fixer.InWalk(() =>
                {
                    if (foreignKey.DependentToPrincipal is { } toPrincipal)
                        manager.Fixer.NavigationChanged(entry, toPrincipal, null, held.Entity);
                    else if (foreignKey.PrincipalToDependent is { Accessor: CollectionAccessor } toDependents)
                        manager.Fixer.CollectionChanged(held, toDependents, [entry.Entity], []);
                    else if (foreignKey.PrincipalToDependent is { } toDependent)
                        manager.Fixer.NavigationChanged(held, toDependent, null, entry.Entity);
                });
            }

            // A dependent tracked before the walk that a walked principal's navigation holds moves to that principal, as a
            // navigation change would move it.
            foreach ((Node principal, RuntimeNavigation navigation, object dependent) in trackedDependents)
            {
                if (principal.Entry is not { } entry)
                    continue;
                manager.Fixer.InWalk(() =>
                {
                    if (navigation.Accessor is CollectionAccessor)
                        manager.Fixer.CollectionChanged(entry, navigation, [dependent], []);
                    else
                        manager.Fixer.NavigationChanged(entry, navigation, null, dependent);
                });
            }

            foreach ((RuntimeSkipNavigation skip, Node from, object to) in pairs)
            {
                if (from.Entry is not { } left || manager.Find(to) is not { } right || right.EntityType != skip.TargetType)
                    continue;
                if (manager.Fixer.HasJoinRow(skip, left, right))
                    continue;
                if (Join(skip, left, right, joined, step) is { } entry)
                    tracked.Add(entry);
            }

            if (operation == TrackOperation.Remove)
                step.Track(type, root, operation, null);
        }
        catch
        {
            for (int i = log.Count - 1; i >= 0; i--)
                log[i]();
            for (int i = tracked.Count - 1; i >= 0; i--)
            {
                if (manager.Find(tracked[i].Entity) == tracked[i])
                    manager.Detach(tracked[i]);
            }
            throw;
        }
        finally
        {
            manager.WalkLog = outer;
        }
        outer?.AddRange(log);
        tracked.RemoveAll(entry => manager.Find(entry.Entity) != entry);
        return tracked;
    }

    /// <summary>
    /// Tracks a new row of <paramref name="skip"/>'s join type joining <paramref name="left"/> (the skip's declaring side)
    /// to <paramref name="right"/>, by <paramref name="operation"/>'s cell, with both ends as its principals.
    /// </summary>
    public InternalEntry? Join(RuntimeSkipNavigation skip, InternalEntry left, InternalEntry right, TrackOperation operation) =>
        Join(skip, left, right, operation, new Step(manager));

    private static InternalEntry? Join(
        RuntimeSkipNavigation skip,
        InternalEntry left,
        InternalEntry right,
        TrackOperation operation,
        Step step
    ) =>
        step.Track(
            skip.JoinType,
            step.Create(skip.JoinType),
            operation,
            [(skip.ForeignKey, left), (skip.InverseForeignKey, right)]
        );

    // Every untracked entity the root reaches, the root first, each with the walked principals whose navigation reached
    // it or that its own reference navigation names; each skip navigation's (declaring entity, member) pair; and each
    // entity tracked before the walk that a walked node's navigation to its dependents holds.
    private List<Node> Collect(
        RuntimeEntityType type,
        object root,
        out List<(RuntimeSkipNavigation Skip, Node From, object To)> pairs,
        out List<(Node Principal, RuntimeNavigation Navigation, object Dependent)> trackedDependents
    )
    {
        pairs = [];
        trackedDependents = [];
        Dictionary<object, Node> seen = new(ReferenceEqualityComparer.Instance);
        List<Node> nodes = [new(type, root)];
        seen.Add(root, nodes[0]);
        Stack<Node> pending = new([nodes[0]]);
        while (pending.TryPop(out Node? node))
        {
            foreach (RuntimeNavigation navigation in node.Type.Navigations)
            {
                if (navigation.ForeignKey is not { } foreignKey)
                    continue;
                bool toPrincipal = foreignKey.DependentToPrincipal == navigation;
                foreach (object target in Targets(navigation.Accessor, node.Entity))
                {
                    Node? next = Reach(navigation.TargetType, target, seen, nodes, pending);
                    if (next is null)
                    {
                        if (!toPrincipal)
                            trackedDependents.Add((node, navigation, target));
                        continue;
                    }
                    if (toPrincipal)
                        node.AddPrincipal(foreignKey, next);
                    else
                        next.AddPrincipal(foreignKey, node);
                }
            }
            foreach (RuntimeSkipNavigation skip in node.Type.SkipNavigations)
            {
                foreach (object member in skip.Accessor.Members(node.Entity))
                {
                    Reach(skip.TargetType, member, seen, nodes, pending);
                    pairs.Add((skip, node, member));
                }
            }
        }
        return nodes;
    }

    private static IEnumerable<object> Targets(NavigationAccessor accessor, object entity) =>
        accessor is CollectionAccessor collection ? collection.Members(entity)
        : accessor.Get(entity) is { } target ? [target]
        : [];

    // The walk's node for an entity reached; null for one tracked before the walk, which the walk does not go through.
    private Node? Reach(
        RuntimeEntityType type,
        object entity,
        Dictionary<object, Node> seen,
        List<Node> nodes,
        Stack<Node> pending
    )
    {
        if (seen.TryGetValue(entity, out Node? node))
            return node;
        if (manager.Find(entity) is not null)
            return null;
        node = new Node(type, entity);
        seen.Add(entity, node);
        nodes.Add(node);
        pending.Push(node);
        return node;
    }

    // The nodes in an order that puts each node's walked principals before it, the root's first; a cycle of principals
    // is entered where the walk first met it.
    private static List<Node> PrincipalsFirst(List<Node> nodes)
    {
        List<Node> order = new(nodes.Count);
        HashSet<Node> placed = new(ReferenceEqualityComparer.Instance);
        HashSet<Node> open = new(ReferenceEqualityComparer.Instance);
        Stack<(Node Node, int Next)> stack = new();
        foreach (Node start in nodes)
        {
            if (placed.Contains(start))
                continue;
            stack.Push((start, 0));
            open.Add(start);
            while (stack.TryPop(out (Node Node, int Next) top))
            {
                List<(RuntimeForeignKey Key, Node Principal)> principals = top.Node.Principals ?? [];
                int next = top.Next;
                while (
                    next < principals.Count
                    && (placed.Contains(principals[next].Principal) || open.Contains(principals[next].Principal))
                )
                    next++;
                if (next < principals.Count)
                {
                    stack.Push((top.Node, next + 1));
                    stack.Push((principals[next].Principal, 0));
                    open.Add(principals[next].Principal);
                    continue;
                }
                open.Remove(top.Node);
                placed.Add(top.Node);
                order.Add(top.Node);
            }
        }
        return order;
    }

    private sealed class Node(RuntimeEntityType type, object entity)
    {
        public RuntimeEntityType Type { get; } = type;

        public object Entity { get; } = entity;

        public List<(RuntimeForeignKey Key, Node Principal)>? Principals { get; private set; }

        public InternalEntry? Entry { get; set; }

        public void AddPrincipal(RuntimeForeignKey foreignKey, Node principal)
        {
            Principals ??= [];
            foreach ((RuntimeForeignKey key, Node existing) in Principals)
            {
                if (key == foreignKey && existing == principal)
                    return;
            }
            Principals.Add((foreignKey, principal));
        }
    }

    // The typed calls of one walk step, reached through the entity type's own visitor (G1: no generic code is made
    // over a runtime Type).
    private sealed class Step(StateManager manager) : IEntityTypeVisitor
    {
        private object? entity;
        private TrackOperation operation;
        private IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? named;
        private bool create;

        public object? Created { get; private set; }

        public InternalEntry? Track(
            RuntimeEntityType type,
            object target,
            TrackOperation trackOperation,
            IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? principals
        )
        {
            (entity, operation, named, create) = (target, trackOperation, principals, false);
            try
            {
                type.Accept(this);
            }
            finally
            {
                (entity, named) = (null, null);
            }
            return manager.Find(target);
        }

        public object Create(RuntimeEntityType type)
        {
            create = true;
            type.Accept(this);
            create = false;
            object row = Created!;
            Created = null;
            return row;
        }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TEntity
        >(RuntimeEntityType<TEntity> type)
            where TEntity : class
        {
            if (create)
                Created = type.Create();
            else
                manager.TrackReached(type, (TEntity)entity!, operation, named);
        }
    }
}
