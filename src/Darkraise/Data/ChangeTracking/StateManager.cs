using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>An operation of <c>DbSet</c> that tracks an entity.</summary>
[Experimental("DRDATA001")]
internal enum TrackOperation
{
    Add,
    Attach,
    Update,
    Remove,

    /// <summary>
    /// Change detection found the entity through a navigation (spec §3.4, R13): Added, or Modified when its generated key
    /// already holds a value.
    /// </summary>
    Discover,
}

/// <summary>A context's tracked entities: their entries, the identity map and the state table of spec §3.3.</summary>
[Experimental("DRDATA001")]
internal sealed class StateManager
{
    private readonly Dictionary<object, InternalEntry> byEntity = new(ReferenceEqualityComparer.Instance);
    private object? disposedContext;
    private readonly Dictionary<RuntimeEntityType, IdentityMap> maps = [];
    private readonly Dictionary<RuntimeEntityType, EntityTracker> trackers = [];

    public StateManager()
    {
        Fixer = new NavigationFixer(this);
        Walker = new GraphWalker(this);
        Deletes = new DeleteBehaviors(this);
    }

    /// <summary>What deleting a principal and severing a relationship do to tracked dependents.</summary>
    public DeleteBehaviors Deletes { get; }

    /// <summary>The fix-up of navigations by foreign key, and the dependents waiting for a principal's key.</summary>
    public NavigationFixer Fixer { get; }

    /// <summary>The walk of the graph an untracked argument of Add, Attach, Update or Remove reaches.</summary>
    public GraphWalker Walker { get; }

    /// <summary>
    /// While a graph walk tracks entities, how to take back every change made outside the entries themselves: navigation
    /// changes of the fix-up and values the transitions set. Null outside a walk.
    /// </summary>
    public List<Action>? WalkLog { get; set; }

    /// <summary>The loader of navigations the context handed over; null for a manager no context owns.</summary>
    public INavigationLoader? Loader { get; set; }

    /// <summary>The reader of tracked entities' rows the context handed over; null for a manager no context owns.</summary>
    public IEntryReader? Reader { get; set; }

    /// <summary>The context's concurrency detector, which its sets and entries enter too.</summary>
    public ConcurrencyDetector Detector { get; } = new();

    /// <summary>Whether messages may carry key values (the options' sensitive data logging).</summary>
    public bool SensitiveDataLogging { get; set; }

    /// <summary>Marks <paramref name="context"/> disposed, for its sets and entries.</summary>
    public void MarkDisposed(object context) => Interlocked.Exchange(ref disposedContext, context);

    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public void ThrowIfDisposed()
    {
        object? context = Volatile.Read(ref disposedContext);
        ObjectDisposedException.ThrowIf(context is not null, context ?? this);
    }

    /// <summary>
    /// Runs after a synchronous member leaves the detector: the context's release of a transaction that a disposal
    /// overlapping the member left to it (spec §3.4).
    /// </summary>
    public Action? AfterSynchronousLeave { get; set; }

    /// <summary>Checks the context is not disposed, then enters the synchronous member <paramref name="operation"/>.</summary>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">Another operation is in progress.</exception>
    public ConcurrencyDetector.Scope Enter(string operation)
    {
        ThrowIfDisposed();
        ConcurrencyDetector.Scope scope = Detector.Enter(operation, AfterSynchronousLeave);
        LeaveIfDisposed(scope, release: false);
        return scope;
    }

    /// <summary>
    /// Checks the context is not disposed, then enters the asynchronous operation <paramref name="operation"/>, which
    /// awaits the context's release itself after leaving.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">Another operation is in progress.</exception>
    public ConcurrencyDetector.Scope EnterAsyncOperation(string operation)
    {
        ThrowIfDisposed();
        ConcurrencyDetector.Scope scope = Detector.Enter(operation);
        LeaveIfDisposed(scope, release: true);
        return scope;
    }

    // A disposal between the first check and the entry saw the detector free and started the release, or saw it held
    // and left the release to this holder: the operation is refused either way, and leaving starts that release.
    private void LeaveIfDisposed(ConcurrencyDetector.Scope scope, bool release)
    {
        if (Volatile.Read(ref disposedContext) is null)
            return;
        scope.Dispose();
        if (release)
            AfterSynchronousLeave?.Invoke();
        ThrowIfDisposed();
    }

    private long order;

    public EntityEntry<TEntity> Track<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, TEntity entity, TrackOperation operation)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(entity);
        type.ThrowIfKeyless();
        InternalEntry? tracked = Find(entity);
        if (tracked is null && (type.Navigations.Count > 0 || type.SkipNavigations.Count > 0))
        {
            Walk(type, entity, operation, named: null);
        }
        else
        {
            Transition(type, entity, Cell(operation, tracked?.State ?? EntityState.Detached));
            if (tracked is not null && operation is TrackOperation.Add or TrackOperation.Attach or TrackOperation.Update)
                Deletes.Restated(tracked, discard: false);
        }
        return new EntityEntry<TEntity>(this, type, entity);
    }

    /// <summary>
    /// Tracks one entity of a graph walk by the cell of <paramref name="operation"/>, connecting it to the principals in
    /// <paramref name="named"/> (the ones whose navigation the walk reached it through) besides those it finds itself.
    /// </summary>
    public void TrackReached<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(
        RuntimeEntityType<TEntity> type,
        TEntity entity,
        TrackOperation operation,
        IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? named
    )
        where TEntity : class =>
        Transition(type, entity, Cell(operation, Find(entity)?.State ?? EntityState.Detached), named: named);

    /// <summary>Tracks <paramref name="entity"/>, an instance of <paramref name="type"/>, through the type's typed code.</summary>
    public EntityEntry Track(RuntimeEntityType type, object entity, TrackOperation operation)
    {
        ArgumentNullException.ThrowIfNull(entity);
        type.ThrowIfKeyless();
        return TrackerOf(type).Track(entity, operation);
    }

    /// <summary>The entity's entry; an untracked entity's is Detached and is not tracked.</summary>
    public EntityEntry<TEntity> Entry<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, TEntity entity)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(entity);
        type.ThrowIfKeyless();
        return new EntityEntry<TEntity>(this, type, entity);
    }

    public void SetState<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, TEntity entity, EntityState state, ScalarValue[]? shadow = null)
        where TEntity : class
    {
        if (!Enum.IsDefined(state))
            throw new ArgumentOutOfRangeException(nameof(state), state, "Not an EntityState member.");
        type.ThrowIfKeyless();
        InternalEntry? entry = Find(entity);
        if (state == EntityState.Unchanged && entry is { State: EntityState.Unchanged or EntityState.Modified })
            RestoreOriginals(entry);
        Transition(type, entity, Cell(state, entry?.State ?? EntityState.Detached), shadow);
        if (entry is not null)
            Deletes.Restated(entry, discard: state == EntityState.Unchanged);
    }

    // Takes back the entity's own edits: its values, and with its foreign keys its reference navigations to its
    // principals, detected or not, and the other side of such an edit in the principal it left and the one it named. A
    // change of a navigation to its dependents is theirs and stays for the next detection.
    private void RestoreOriginals(InternalEntry entry)
    {
        RuntimeEntityType type = entry.EntityType;
        EntityTracker tracker = TrackerOf(type);
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
            Fixer.RestorePrincipals(entry, foreignKey);
        for (int slot = 0; slot < type.Navigations.Count; slot++)
        {
            RuntimeNavigation navigation = type.Navigations[slot];
            if (navigation.ForeignKey?.DependentToPrincipal != navigation || entry.Navigations is not { } navigations)
                continue;
            object? recorded = navigations.Reference(slot);
            if (!ReferenceEquals(navigation.Accessor.Get(entry.Entity), recorded))
                navigation.Accessor.Set(entry.Entity, recorded);
        }

        ulong[] changed = new ulong[entry.ToWrite.Length];
        tracker.Compare(entry, changed);
        bool any = false;
        for (int property = 0; property < type.Properties.Count; property++)
        {
            if ((changed[property >> 6] & (1UL << (property & 63))) == 0)
                continue;
            tracker.Set(entry, property, entry.Snapshot![property]);
            any = true;
        }
        // The entity now holds the snapshot's own arrays, and an edit inside one must still be seen.
        if (any)
            entry.Snapshot = tracker.Snapshot(entry);
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
            Fixer.ForeignKeyRestored(entry, foreignKey);
        Array.Clear(entry.ToWrite);
        entry.State = EntityState.Unchanged;
    }

    public InternalEntry? Find(object entity) => byEntity.GetValueOrDefault(entity);

    /// <summary>The entry of <paramref name="entity"/>, read for property <paramref name="property"/> of it.</summary>
    /// <exception cref="InvalidOperationException">The context does not track the entity.</exception>
    public InternalEntry Tracked(RuntimeEntityType type, object entity, int property) =>
        Find(entity)
        ?? throw new InvalidOperationException(
            $"{type.DisplayName}.{type.Properties[property].Name} has no tracked value: the context does not track the entity."
        );

    /// <summary>
    /// Sets property <paramref name="property"/>'s current value and detects the entity's changes, as
    /// <c>PropertyEntry.CurrentValue</c> does; a value the detection refuses is restored before the exception leaves.
    /// </summary>
    /// <exception cref="InvalidOperationException">The property is a key or generated on add or update and the value differs.</exception>
    public void SetCurrentValue(InternalEntry entry, int property, in ScalarValue value)
    {
        EntityTracker tracker = TrackerOf(entry.EntityType);
        ScalarValue old = tracker.Get(entry, property);
        tracker.Set(entry, property, value);
        try
        {
            DetectChanges(entry);
        }
        catch
        {
            // A refused value (a key, a generated property) must not stay in the entity, or every later save throws.
            tracker.Set(entry, property, old);
            throw;
        }
    }

    /// <summary>The scalar value an original-value write of <paramref name="value"/> stores, checked before anything changes.</summary>
    /// <exception cref="ArgumentException">The value is not of the property's type.</exception>
    /// <exception cref="InvalidOperationException">The property is a key offered another value, or the entity is Added.</exception>
    public ScalarValue CheckOriginalValue(InternalEntry entry, int property, object? value)
    {
        RuntimeEntityType type = entry.EntityType;
        ScalarValue scalar = ScalarBoxing.ToScalar(value, type.Properties[property], type);
        CheckKeyValue(entry, property, scalar);
        return entry.State == EntityState.Added || entry.Snapshot is null
            ? throw new InvalidOperationException($"{type.DisplayName} is Added and has no original values to set.")
            : scalar;
    }

    /// <summary>
    /// Replaces property <paramref name="property"/>'s original value; for a property generated on add or update the
    /// current value too, so the next save checks the value set. The state is left to the next change detection.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not of the property's type.</exception>
    /// <exception cref="InvalidOperationException">The property is a key offered another value, or the entity is Added.</exception>
    public void SetOriginalValue(InternalEntry entry, int property, object? value)
    {
        ScalarValue scalar = CheckOriginalValue(entry, property, value);
        entry.Snapshot![property] = scalar;
        if (entry.EntityType.Properties[property].Generated == ValueGeneration.OnAddOrUpdate)
            TrackerOf(entry.EntityType).Set(entry, property, scalar);
    }

    /// <summary>Refuses a value of a key property other than its present one.</summary>
    /// <exception cref="InvalidOperationException">The property is a key property and the value differs.</exception>
    public void CheckKeyValue(InternalEntry entry, int property, in ScalarValue value)
    {
        RuntimeEntityType type = entry.EntityType;
        if (property < type.RequiredKey.Properties.Count && value != TrackerOf(type).Get(entry, property))
            throw KeyChanged(type, type.Properties[property]);
    }

    /// <summary>Every tracked entry, in no particular order.</summary>
    public IReadOnlyCollection<InternalEntry> Entries => byEntity.Values;

    /// <summary>The entry of <paramref name="type"/> that holds <paramref name="key"/> in the key index.</summary>
    public bool TryGetIndexed(RuntimeEntityType type, in CompositeKey key, [NotNullWhen(true)] out InternalEntry? entry)
    {
        entry = null;
        if (!maps.TryGetValue(type, out IdentityMap? map))
            return false;
        return key.Count == 1 ? map.TryGet(key[0], out entry) : map.TryGet(key, out entry);
    }

    public bool TryGetTracked<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, in ScalarValue key, [NotNullWhen(true)] out TEntity? entity)
        where TEntity : class
    {
        entity =
            maps.TryGetValue(type, out IdentityMap? map) && map.TryGet(key, out InternalEntry? entry)
                ? (TEntity)entry.Entity
                : null;
        return entity is not null;
    }

    public bool TryGetTracked<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, in CompositeKey key, [NotNullWhen(true)] out TEntity? entity)
        where TEntity : class
    {
        entity =
            maps.TryGetValue(type, out IdentityMap? map) && map.TryGet(key, out InternalEntry? entry)
                ? (TEntity)entry.Entity
                : null;
        return entity is not null;
    }

    /// <summary>
    /// Detects the changes of every tracked entry: first the navigations and foreign keys of all of them (spec §3.4 Change
    /// detection), then each one's scalar values, as <see cref="DetectChanges(InternalEntry)"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">A key property or a property generated on add or update changed.</exception>
    public void DetectChanges()
    {
        List<InternalEntry>? related = null;
        foreach (InternalEntry entry in byEntity.Values)
        {
            if (entry.Navigations is not null || entry.EntityType.ForeignKeys.Count > 0)
                (related ??= []).Add(entry);
        }
        if (related is not null)
            DetectRelationshipChanges(related);
        Fixer.FollowKeys(byEntity.Values);
        foreach (InternalEntry entry in byEntity.Values)
            DetectScalarChanges(entry);
    }

    /// <summary>
    /// Detects the changes of one entry: its navigations and foreign keys, which can track an entity they reach, move or
    /// sever another entry and mark its foreign key; then, for an Unchanged or Modified entry, its scalar values: changed
    /// properties are marked to write and an Unchanged entry with any becomes Modified. A Modified entry whose comparison
    /// finds nothing keeps its marks.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A key property or a property generated on add or update changed; the entry's values and marks are left as they were.
    /// </exception>
    public void DetectChanges(InternalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!byEntity.ContainsKey(entry.Entity))
            return;
        if (entry.Navigations is not null || entry.EntityType.ForeignKeys.Count > 0)
            DetectRelationshipChanges([entry]);
        DetectScalarChanges(entry);
    }

    private void DetectScalarChanges(InternalEntry entry)
    {
        if (entry.State is not (EntityState.Unchanged or EntityState.Modified) || entry.Snapshot is null)
            return;

        int words = entry.ToWrite.Length;
        Span<ulong> changed = words <= 4 ? stackalloc ulong[4] : new ulong[words];
        changed = changed[..words];
        TrackerOf(entry.EntityType).Compare(entry, changed);

        RuntimeEntityType type = entry.EntityType;
        int keys = type.RequiredKey.Properties.Count;
        bool any = false;
        for (int word = 0; word < words; word++)
        {
            ulong bits = changed[word];
            any |= bits != 0;
            while (bits != 0)
            {
                int index = (word << 6) + BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                RuntimeProperty property = type.Properties[index];
                if (index < keys)
                    throw KeyChanged(type, property);
                if (property.Generated == ValueGeneration.OnAddOrUpdate)
                    throw GeneratedChanged(type, property);
            }
        }

        if (!any)
            return;
        for (int word = 0; word < words; word++)
            entry.ToWrite[word] |= changed[word];
        entry.State = EntityState.Modified;
    }

    // One navigation of an entry that no longer holds what its snapshot recorded.
    private readonly record struct NavigationChange(
        InternalEntry Entry,
        int Slot,
        object? Old,
        object? New,
        List<object>? Added,
        List<object>? Removed
    );

    // The entries' navigations and foreign keys against their snapshots and filed values, applied in an order that does
    // not depend on the entries' order: changed foreign keys a navigation does not also claim, then what navigations
    // gained (an untracked entity reached is tracked by Discover), then what they lost (severing). The navigation wins
    // over a foreign key that disagrees with it. The snapshots of the entries that changed are taken again at the end.
    private void DetectRelationshipChanges(IReadOnlyList<InternalEntry> entries)
    {
        List<NavigationChange> changes = [];
        List<(InternalEntry Entry, RuntimeForeignKey Key)>? keyChanges = null;
        HashSet<(object Entity, RuntimeForeignKey Key)>? claimed = null;
        foreach (InternalEntry entry in entries)
        {
            if (entry.State is EntityState.Detached or EntityState.Deleted || Find(entry.Entity) != entry)
                continue;
            RuntimeEntityType type = entry.EntityType;
            if (entry.Navigations is { } snapshot)
                Diff(entry, snapshot, changes, ref claimed);
            foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
            {
                if (!Fixer.WaitsFor(entry, foreignKey) && Fixer.Filed(entry, foreignKey) != ForeignKeyOf(entry, foreignKey))
                    (keyChanges ??= []).Add((entry, foreignKey));
            }
        }
        if (changes.Count == 0 && keyChanges is null)
            return;

        bool refused = true;
        Fixer.BeginDetection();
        try
        {
            foreach ((InternalEntry entry, RuntimeForeignKey foreignKey) in keyChanges ?? [])
            {
                if (Find(entry.Entity) == entry && claimed?.Contains((entry.Entity, foreignKey)) != true)
                    Fixer.ForeignKeyChanged(entry, foreignKey);
            }
            foreach (NavigationChange change in changes)
                Gained(change);
            foreach (NavigationChange change in changes)
                Lost(change);
            refused = false;
        }
        finally
        {
            Fixer.EndDetection(refused);
        }
        foreach (NavigationChange change in changes)
        {
            if (Find(change.Entry.Entity) == change.Entry && change.Entry.Navigations is { } snapshot)
            {
                snapshot.Retake(
                    change.Slot,
                    NavigationSnapshot.AccessorOf(change.Entry.EntityType, change.Slot),
                    change.Entry.Entity
                );
            }
        }
    }

    private static void Diff(
        InternalEntry entry,
        NavigationSnapshot snapshot,
        List<NavigationChange> changes,
        ref HashSet<(object Entity, RuntimeForeignKey Key)>? claimed
    )
    {
        RuntimeEntityType type = entry.EntityType;
        int count = type.Navigations.Count + type.SkipNavigations.Count;
        for (int slot = 0; slot < count; slot++)
        {
            RuntimeNavigation? navigation = slot < type.Navigations.Count ? type.Navigations[slot] : null;
            NavigationAccessor accessor = NavigationSnapshot.AccessorOf(type, slot);
            if (accessor is CollectionAccessor collection)
            {
                IReadOnlySet<object> before = snapshot.Members(slot);
                List<object>? added = null;
                int kept = 0;
                foreach (object member in collection.Members(entry.Entity))
                {
                    if (before.Contains(member))
                        kept++;
                    else
                        (added ??= []).Add(member);
                }
                List<object>? removed = null;
                if (kept < before.Count)
                {
                    HashSet<object> now = new(collection.Members(entry.Entity), ReferenceEqualityComparer.Instance);
                    foreach (object member in before)
                    {
                        if (!now.Contains(member))
                            (removed ??= []).Add(member);
                    }
                }
                if (added is null && removed is null)
                    continue;
                changes.Add(new NavigationChange(entry, slot, null, null, added, removed));
                if (navigation?.ForeignKey is { } foreignKey)
                {
                    foreach (object member in added ?? [])
                        (claimed ??= []).Add((member, foreignKey));
                }
            }
            else
            {
                object? old = snapshot.Reference(slot);
                object? current = accessor.Get(entry.Entity);
                if (ReferenceEquals(old, current))
                    continue;
                changes.Add(new NavigationChange(entry, slot, old, current, null, null));
                if (navigation?.ForeignKey is { } foreignKey)
                {
                    if (foreignKey.DependentToPrincipal == navigation)
                        (claimed ??= []).Add((entry.Entity, foreignKey));
                    else if (current is not null)
                        (claimed ??= []).Add((current, foreignKey));
                }
            }
        }
    }

    // What a navigation gained: an untracked entity reached is tracked first, then the fixer moves it.
    private void Gained(NavigationChange change)
    {
        InternalEntry entry = change.Entry;
        if (Find(entry.Entity) != entry)
            return;
        RuntimeEntityType type = entry.EntityType;
        if (change.Slot >= type.Navigations.Count)
        {
            RuntimeSkipNavigation skip = type.SkipNavigations[change.Slot - type.Navigations.Count];
            if (change.Added is not { } members)
                return;
            foreach (object member in members)
                Discover(skip.TargetType, member, null);
            Fixer.CollectionChanged(entry, skip, members, []);
            return;
        }

        RuntimeNavigation navigation = type.Navigations[change.Slot];
        RuntimeForeignKey? foreignKey = navigation.ForeignKey;
        // On the principal's side, the walk names the entry as the reached dependent's principal.
        IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? named =
            foreignKey is not null && foreignKey.DependentToPrincipal != navigation ? [(foreignKey, entry)] : null;
        if (change.Added is { } added)
        {
            foreach (object member in added)
                Discover(navigation.TargetType, member, named);
            Fixer.CollectionChanged(entry, navigation, added, []);
        }
        else if (!navigation.IsCollection && change.New is { } target)
        {
            Discover(navigation.TargetType, target, named);
            Fixer.NavigationChanged(entry, navigation, change.Old, target);
        }
    }

    // What a navigation lost: a removed member, or a reference set to null, is severed.
    private void Lost(NavigationChange change)
    {
        InternalEntry entry = change.Entry;
        if (Find(entry.Entity) != entry)
            return;
        RuntimeEntityType type = entry.EntityType;
        if (change.Slot >= type.Navigations.Count)
        {
            if (change.Removed is { } removed)
                Fixer.CollectionChanged(entry, type.SkipNavigations[change.Slot - type.Navigations.Count], [], removed);
            return;
        }
        RuntimeNavigation navigation = type.Navigations[change.Slot];
        if (change.Removed is { } members)
            Fixer.CollectionChanged(entry, navigation, [], members);
        else if (!navigation.IsCollection && change.New is null)
            Fixer.NavigationChanged(entry, navigation, change.Old, null);
    }

    private void Discover(
        RuntimeEntityType type,
        object entity,
        IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? named
    )
    {
        if (Find(entity) is null)
        {
            type.ThrowIfKeyless();
            Walk(type, entity, TrackOperation.Discover, named);
        }
    }

    // A graph walk, then the delete behaviours it deferred; a failed walk drops them with everything else it did.
    private void Walk(
        RuntimeEntityType type,
        object entity,
        TrackOperation operation,
        IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? named
    )
    {
        try
        {
            Walker.Walk(type, entity, operation, named);
        }
        catch
        {
            Deletes.DropDeferred();
            throw;
        }
        if (WalkLog is null)
            Deletes.RunDeferred();
    }

    private CompositeKey? ForeignKeyOf(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        EntityTracker tracker = TrackerOf(dependent.EntityType);
        var values = new ScalarValue[foreignKey.Properties.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = tracker.Get(dependent, foreignKey.Properties[i].Index);
            if (values[i].IsNull)
                return null;
        }
        return new CompositeKey(values);
    }

    /// <summary>
    /// Marks <paramref name="foreignKey"/>'s properties of a settled entry to write, after the fixer set them or made them
    /// wait for a principal's key; an Unchanged entry becomes Modified.
    /// </summary>
    public static void MarkForeignKey(InternalEntry entry, RuntimeForeignKey foreignKey)
    {
        if (entry.State is not (EntityState.Unchanged or EntityState.Modified))
            return;
        foreach (RuntimeProperty property in foreignKey.Properties)
            entry.ToWrite[property.Index >> 6] |= 1UL << (property.Index & 63);
        entry.State = EntityState.Modified;
    }

    // An accepted entry's navigations are in step with the tracker again.
    private static void RetakeNavigations(InternalEntry entry)
    {
        if (entry.Navigations is not { } snapshot)
            return;
        RuntimeEntityType type = entry.EntityType;
        int count = type.Navigations.Count + type.SkipNavigations.Count;
        for (int slot = 0; slot < count; slot++)
            snapshot.Retake(slot, NavigationSnapshot.AccessorOf(type, slot), entry.Entity);
    }

    /// <summary>
    /// Gives every entry the foreign keys it waits for whose principal's key is known by now, then reads every Added entry's
    /// key again and re-keys the identity map (spec §3.3): an entry outside the key index whose key was assigned enters it,
    /// and one whose generated key holds its CLR default again leaves it.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A key equals another tracked instance's, or a key property holds null; the map is left as it was.
    /// </exception>
    public void PrepareAddedKeys() => PrepareAddedKeys(leaving: null);

    /// <inheritdoc cref="PrepareAddedKeys()"/>
    /// <param name="leaving">
    /// Added entries the save detaches next: they take no part, and leave the key index, whose slot another entry may take.
    /// </param>
    public void PrepareAddedKeys(HashSet<InternalEntry>? leaving)
    {
        List<(InternalEntry Entry, bool Indexed, ScalarValue Key, CompositeKey Composite)> added = [];
        HashSet<(RuntimeEntityType, ScalarValue)> singles = [];
        HashSet<(RuntimeEntityType, CompositeKey)> composites = [];
        // A refused key must leave no dependent holding it.
        Fixer.InWalk(() =>
        {
            foreach (InternalEntry entry in byEntity.Values)
            {
                // A settled entry too can wait for a principal whose key the application assigned after the move.
                Fixer.ResolvePending(entry);
                if (entry.State != EntityState.Added)
                    continue;
                RuntimeEntityType type = entry.EntityType;
                EntityTracker tracker = TrackerOf(type);
                IdentityMap map = MapOf(type);
                InternalEntry? other;
                if (leaving?.Contains(entry) == true || Fixer.HasPendingKey(entry))
                {
                    added.Add((entry, false, default, default));
                }
                else if (type.RequiredKey.Properties.Count > 1)
                {
                    CompositeKey key = tracker.GetCompositeKey(entry);
                    for (int i = 0; i < key.Count; i++)
                    {
                        if (key[i].IsNull)
                            throw NullKey(type);
                    }
                    // Another Added entry's slot is free: that entry is re-keyed too, and the set catches two equal new keys.
                    if (!composites.Add((type, key)) || (map.TryGet(key, out other) && other.State != EntityState.Added))
                        throw Conflict(type, key.ToInvariantText());
                    added.Add((entry, true, default, key));
                }
                else if (tracker.IsUnassigned(entry))
                {
                    added.Add((entry, false, default, default));
                }
                else
                {
                    ScalarValue key = tracker.GetKey(entry);
                    if (key.IsNull)
                        throw NullKey(type);
                    if (!singles.Add((type, key)) || (map.TryGet(key, out other) && other.State != EntityState.Added))
                        throw Conflict(type, key.ToInvariantText());
                    added.Add((entry, true, key, default));
                }
            }
        });

        List<InternalEntry>? entered = null;
        foreach ((InternalEntry entry, bool indexed, ScalarValue key, CompositeKey composite) in added)
        {
            bool many = entry.EntityType.RequiredKey.Properties.Count > 1;
            if (indexed && (!entry.InKeyIndex || (many ? entry.IndexedCompositeKey != composite : entry.IndexedKey != key)))
                (entered ??= []).Add(entry);
            MapOf(entry.EntityType).Remove(entry);
        }
        foreach ((InternalEntry entry, bool indexed, ScalarValue key, CompositeKey composite) in added)
        {
            if (!indexed)
                continue;
            IdentityMap map = MapOf(entry.EntityType);
            if (entry.EntityType.RequiredKey.Properties.Count > 1)
                map.Add(entry, composite);
            else
                map.Add(entry, key);
        }
        foreach (InternalEntry entry in entered ?? [])
            Fixer.KeysApplied(entry);
    }

    /// <summary>Stops tracking the entry and frees its identity-map slot; the entity is not changed.</summary>
    public void Detach(InternalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (maps.TryGetValue(entry.EntityType, out IdentityMap? map))
            map.Remove(entry);
        byEntity.Remove(entry.Entity);
        Fixer.Untracked(entry);
        Deletes.Untracked(entry);
        entry.State = EntityState.Detached;
    }

    /// <summary>
    /// Stops tracking an entry whose row is gone or will never be written, after the navigations of the entities that stay
    /// let its entity go.
    /// </summary>
    public void Forget(InternalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.IsLeaving = true;
        Fixer.Disconnect(entry);
        Detach(entry);
        entry.IsLeaving = false;
    }

    // An Added entry is removed or detached: its dependents take the delete behaviours first, after a graph walk when one
    // is running, so a walk that fails leaves them as they were.
    private void Withdraw(InternalEntry entry)
    {
        if (Deletes.Defer(() => Withdraw(entry)) || Find(entry.Entity) != entry)
            return;
        entry.IsLeaving = true;
        try
        {
            Deletes.PrincipalRemoved(entry);
        }
        finally
        {
            entry.IsLeaving = false;
        }
        if (Find(entry.Entity) == entry)
            Forget(entry);
    }

    // A cell of the table: the state reached, whether every property written on update is marked, and whether a key
    // generated on add that still holds its CLR default gives Added instead (Attach and Update from Detached).
    // Discovery's cell also gives Added to a key that is not generated (AddedUnlessGenerated). Removing or detaching an
    // Added entry is a deletion (Deleting): its dependents take the delete behaviours first.
    private readonly record struct Target(
        EntityState State,
        bool All = false,
        bool AddedWhenUnassigned = false,
        bool AddedUnlessGenerated = false,
        bool Deleting = false
    );

    private static Target Cell(TrackOperation operation, EntityState start) =>
        (operation, start) switch
        {
            (TrackOperation.Add, EntityState.Deleted) => new(EntityState.Modified, All: true),
            (TrackOperation.Add, _) => new(EntityState.Added),
            (TrackOperation.Attach, EntityState.Detached) => new(EntityState.Unchanged, AddedWhenUnassigned: true),
            (TrackOperation.Attach, _) => new(EntityState.Unchanged),
            (TrackOperation.Update, EntityState.Detached) => new(EntityState.Modified, All: true, AddedWhenUnassigned: true),
            (TrackOperation.Update, EntityState.Added) => new(EntityState.Added),
            (TrackOperation.Update, _) => new(EntityState.Modified, All: true),
            (TrackOperation.Remove, EntityState.Added) => new(EntityState.Detached, Deleting: true),
            (TrackOperation.Remove, _) => new(EntityState.Deleted),
            (TrackOperation.Discover, EntityState.Detached) => new(
                EntityState.Modified,
                All: true,
                AddedWhenUnassigned: true,
                AddedUnlessGenerated: true
            ),
            (TrackOperation.Discover, _) => new(start),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

    private static Target Cell(EntityState state, EntityState start) =>
        state switch
        {
            EntityState.Modified => new(EntityState.Modified, All: true),
            EntityState.Deleted or EntityState.Detached when start == EntityState.Added => new(
                EntityState.Detached,
                Deleting: true
            ),
            _ => new(state),
        };

    // Every check runs before anything changes, so a refused transition leaves the entry and the map as they were: the
    // foreign-key values copied from navigation-named principals before the checks are restored when one fails. Only an entry
    // that is new, or that enters the key index under a new key, is connected: a navigation or foreign key a tracked entity's
    // owner changed stays as it is for the next change detection, which applies it.
    private void Transition<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(
        RuntimeEntityType<TEntity> type,
        TEntity entity,
        Target target,
        ScalarValue[]? shadow = null,
        IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? named = null
    )
        where TEntity : class
    {
        var entry = (InternalEntry<TEntity>?)Find(entity);
        EntityState start = entry?.State ?? EntityState.Detached;
        EntityState state = target.State;
        bool all = target.All;
        if (state == EntityState.Detached)
        {
            if (entry is not null && target.Deleting)
                Withdraw(entry);
            else if (entry is not null)
                Detach(entry);
            return;
        }

        // A tracked entry keeps its own shadow values; a new one takes those the caller read, else the defaults.
        ScalarValue[] values = entry?.Shadow ?? shadow ?? type.CreateShadow();
        List<(RuntimeForeignKey Key, InternalEntry Principal)>? found = null;
        List<(int Property, ScalarValue Value)>? restore = null;
        RuntimeForeignKey? pending = null;
        if (entry is null && state != EntityState.Deleted)
        {
            // A row a query or a find read is a new object: no collection can hold it yet.
            found = Fixer.FindPrincipals(type, entity, scanCollections: shadow is null, named);
        }

        IdentityMap map = MapOf(type);
        bool indexed;
        ScalarValue key = default;
        CompositeKey compositeKey = default;
        ScalarValue[]? snapshot = entry?.Snapshot;
        try
        {
            if (entry is null)
            {
                pending = CopyForeignKeys(type, entity, values, found, ref restore);
            }
            else
            {
                // A principal it waits for may have been given its key since.
                Fixer.ResolvePending(entry);
                pending = Fixer.PendingKey(entry);
            }
            bool unassigned = IsUnassigned(type, entity);
            if (
                ((unassigned || pending is not null) && target.AddedWhenUnassigned)
                || (target.AddedUnlessGenerated && !KeyGenerated(type))
            )
            {
                state = EntityState.Added;
                all = false;
            }

            if (unassigned && state is EntityState.Unchanged or EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    $"{type.DisplayName}.{type.RequiredKey.Properties[0].Name}: the key is generated on add and has not been assigned, "
                        + "so the entity can only be Added or Detached. Add it, or assign its key first."
                );
            }
            if (pending is not null && state is EntityState.Unchanged or EntityState.Modified or EntityState.Deleted)
                throw PendingKey(type, pending);

            if (state == EntityState.Added && AssignGuidKey(type, entity))
            {
                unassigned = false;
                (restore ??= []).Add((type.RequiredKey.Properties[0].Index, ScalarValue.From(Guid.Empty)));
            }

            indexed = !(state == EntityState.Added && (unassigned || pending is not null));
            if (indexed)
            {
                InternalEntry? other;
                if (type.HasCompositeKey)
                {
                    compositeKey = type.GetCompositeKey(entity);
                    for (int i = 0; i < compositeKey.Count; i++)
                    {
                        if (compositeKey[i].IsNull)
                            throw NullKey(type);
                    }
                    map.TryGet(compositeKey, out other);
                }
                else
                {
                    key = type.GetKey(entity);
                    if (key.IsNull)
                        throw NullKey(type);
                    map.TryGet(key, out other);
                }

                if (other is not null && !ReferenceEquals(other, entry) && Vacates(other))
                {
                    // Entries exchanging keys may have put another one there.
                    _ = type.HasCompositeKey ? map.TryGet(compositeKey, out other) : map.TryGet(key, out other);
                }
                if (other is not null && !ReferenceEquals(other, entry))
                    throw Conflict(type, type.HasCompositeKey ? compositeKey.ToInvariantText() : key.ToInvariantText());
            }

            if (state == EntityState.Added)
                snapshot = null;
            else if (state == EntityState.Unchanged ? start != EntityState.Unchanged : snapshot is null)
                snapshot = SnapshotOf(type, entity, values);
        }
        catch
        {
            PutBack(type, entity, values, restore);
            throw;
        }

        bool entersIndex =
            indexed
            && (
                entry is not { InKeyIndex: true }
                || (type.HasCompositeKey ? entry.IndexedCompositeKey != compositeKey : entry.IndexedKey != key)
            );
        Prior? prior = entry is null
            ? null
            : new(entry.State, entry.Snapshot, [.. entry.ToWrite], entry.InKeyIndex, entry.IndexedKey, entry.IndexedCompositeKey);
        if (entry is null)
        {
            entry = new InternalEntry<TEntity>(this, type, entity, ++order, values);
            byEntity.Add(entity, entry);
        }

        map.Remove(entry);
        if (indexed)
        {
            if (type.HasCompositeKey)
                map.Add(entry, compositeKey);
            else
                map.Add(entry, key);
        }

        entry.State = state;
        entry.Snapshot = snapshot;
        if (all)
            MarkAll(type, entry.ToWrite);
        else if (state != EntityState.Modified)
            Array.Clear(entry.ToWrite);
        try
        {
            if (prior is null)
                Fixer.Tracked(entry, found);
            else if (entersIndex)
                Fixer.KeyEntered(entry);
        }
        catch
        {
            // A navigation setter or a read-only collection refused the fix-up, which took its own changes back: the
            // transition is taken back too, so the entity is tracked as it was before, or not at all.
            PutBack(type, entity, values, restore);
            if (prior is null)
            {
                Detach(entry);
            }
            else
            {
                entry.State = prior.State;
                entry.Snapshot = prior.Snapshot;
                Array.Copy(prior.ToWrite, entry.ToWrite, prior.ToWrite.Length);
                map.Remove(entry);
                if (prior.InKeyIndex && type.HasCompositeKey)
                    map.Add(entry, prior.CompositeKey);
                else if (prior.InKeyIndex)
                    map.Add(entry, prior.Key);
            }
            throw;
        }

        if (prior is null)
            entry.Navigations = NavigationSnapshot.Take(type, entity);
        else if (prior is { InKeyIndex: true, State: not EntityState.Added } && (entersIndex || state == EntityState.Added))
            Fixer.Unsettled(entry, type.HasCompositeKey ? prior.CompositeKey : new CompositeKey([prior.Key]));
        if (state == EntityState.Deleted && start != EntityState.Deleted)
            Deletes.PrincipalRemoved(entry);

        if (WalkLog is not null && restore is not null)
            WalkLog.Add(() => PutBack(type, entity, values, restore));
    }

    // Whether an Added entry gives up the key it is indexed under, because a principal whose key is part of it has another
    // one by now: it takes the slot of its new key, which its holder may have to give up in turn.
    private bool Vacates(InternalEntry entry)
    {
        if (entry.State != EntityState.Added || !Fixer.TakeKeys(entry))
            return false;
        RuntimeEntityType type = entry.EntityType;
        IdentityMap map = MapOf(type);
        (ScalarValue single, CompositeKey composite) = (entry.IndexedKey, entry.IndexedCompositeKey);
        bool many = type.RequiredKey.Properties.Count > 1;
        // Out of the map first, so that entries exchanging their keys find each other's slot free.
        map.Remove(entry);
        if (Fixer.KeyPending(entry))
            return true;
        EntityTracker tracker = TrackerOf(type);
        ScalarValue newSingle = many ? default : tracker.GetKey(entry);
        CompositeKey newComposite = many ? tracker.GetCompositeKey(entry) : default;
        if (many ? newComposite == composite : newSingle == single)
        {
            Index(many, newSingle, newComposite);
            return false;
        }
        bool held = many ? map.TryGet(newComposite, out InternalEntry? other) : map.TryGet(newSingle, out other);
        if (held && Vacates(other!))
            held = many ? map.TryGet(newComposite, out _) : map.TryGet(newSingle, out _);
        if (held)
        {
            Index(many, single, composite);
            return false;
        }
        Index(many, newSingle, newComposite);
        return true;

        void Index(bool composed, in ScalarValue one, in CompositeKey several)
        {
            if (composed)
                map.Add(entry, several);
            else
                map.Add(entry, one);
        }
    }

    // Two foreign keys that share a property may both have set it, so the last value taken goes back first.
    private static void PutBack<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, TEntity entity, ScalarValue[] shadow, List<(int Property, ScalarValue Value)>? restore)
        where TEntity : class
    {
        for (int i = (restore?.Count ?? 0) - 1; i >= 0; i--)
            SetValue(type, entity, shadow, restore![i].Property, restore[i].Value);
    }

    private ScalarValue[] SnapshotOf<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, TEntity entity, ScalarValue[] shadow)
        where TEntity : class
    {
        try
        {
            return type.Snapshot(entity, shadow);
        }
        catch (InvalidOperationException error) when (SensitiveDataLogging && RefusedValues.TryGet(error, out string? refused))
        {
            throw new InvalidOperationException($"{error.Message} ({refused})", error);
        }
    }

    // A tracked entry's state before a transition, restored when its fix-up throws.
    private sealed record Prior(
        EntityState State,
        ScalarValue[]? Snapshot,
        ulong[] ToWrite,
        bool InKeyIndex,
        ScalarValue Key,
        CompositeKey CompositeKey
    );

    // Before an entity is indexed, its foreign-key properties take the key of each principal its navigations name whose
    // key is assigned (spec §3.4, R3). Returns a foreign key whose principal's key is pending and that is part of the
    // entity's key, which keeps it out of the key index.
    private RuntimeForeignKey? CopyForeignKeys<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(
        RuntimeEntityType<TEntity> type,
        TEntity entity,
        ScalarValue[] shadow,
        List<(RuntimeForeignKey Key, InternalEntry Principal)>? found,
        ref List<(int Property, ScalarValue Value)>? restore
    )
        where TEntity : class
    {
        RuntimeForeignKey? pending = null;
        foreach ((RuntimeForeignKey foreignKey, InternalEntry principal) in found ?? [])
        {
            if (Fixer.KeyPending(principal))
            {
                if (NavigationFixer.TouchesKey(type, foreignKey))
                    pending ??= foreignKey;
                continue;
            }
            CompositeKey principalKey = Fixer.KeyOf(principal);
            for (int i = 0; i < principalKey.Count; i++)
            {
                RuntimeProperty property = foreignKey.Properties[i];
                ScalarValue current = GetValue(type, entity, shadow, property.Index);
                if (current == principalKey[i])
                    continue;
                (restore ??= []).Add((property.Index, current));
                SetValue(type, entity, shadow, property.Index, principalKey[i]);
            }
        }
        return pending;
    }

    private static ScalarValue GetValue<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, TEntity entity, ScalarValue[] shadow, int property)
        where TEntity : class =>
        type.Binders[property] is ShadowBinder<TEntity> binder
            ? binder.Snapshot(shadow)
            : type.Binders[property].Snapshot(entity);

    private static void SetValue<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, TEntity entity, ScalarValue[] shadow, int property, in ScalarValue value)
        where TEntity : class
    {
        if (type.Binders[property] is ShadowBinder<TEntity> binder)
            binder.Set(shadow, value);
        else
            type.Binders[property].Set(entity, value);
    }

    /// <summary>The entries a save writes: Added, Modified and Deleted, in tracking order.</summary>
    public IReadOnlyList<InternalEntry> Pending()
    {
        List<InternalEntry> pending = [];
        foreach (InternalEntry entry in byEntity.Values)
        {
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                pending.Add(entry);
        }
        pending.Sort(static (left, right) => left.Order.CompareTo(right.Order));
        return pending;
    }

    /// <summary>
    /// Accepts a saved entry: an Added or Modified one becomes Unchanged with a snapshot of its current values and enters
    /// the key index if it was outside it; a Deleted one is forgotten.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entry's key equals another tracked instance's; the entry is unchanged.</exception>
    public void AcceptSaved(InternalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.State == EntityState.Deleted)
        {
            Forget(entry);
            return;
        }
        Accept(entry);
    }

    /// <summary>
    /// Takes the row <paramref name="values"/> holds (its values in property order, boxed as <c>PropertyEntry</c> boxes
    /// them) as both the current and the original values of <paramref name="entry"/>, and makes the entry Unchanged
    /// whatever its state; navigations follow a foreign key the row changed, as change detection moves them.
    /// </summary>
    public void Reload(InternalEntry entry, object?[] values)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(values);
        RuntimeEntityType type = entry.EntityType;
        EntityTracker tracker = TrackerOf(type);
        var row = new ScalarValue[values.Length];
        for (int i = 0; i < row.Length; i++)
            row[i] = ScalarBoxing.ToScalar(values[i], type.Properties[i], type);
        // The row was selected by this key, so the key properties already hold it.
        for (int i = type.RequiredKey.Properties.Count; i < row.Length; i++)
            tracker.Set(entry, i, row[i]);
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
        {
            if (!Fixer.WaitsFor(entry, foreignKey) && Fixer.Filed(entry, foreignKey) != ForeignKeyOf(entry, foreignKey))
                Fixer.ForeignKeyChanged(entry, foreignKey);
        }
        Accept(entry);
        Deletes.Restated(entry, discard: true);
    }

    // An entry whose values are the database's: Unchanged, with a snapshot of them, in the key index.
    private void Accept(InternalEntry entry)
    {
        RuntimeEntityType type = entry.EntityType;
        EntityTracker tracker = TrackerOf(type);
        Fixer.ResolvePending(entry);
        ScalarValue[] snapshot = tracker.Snapshot(entry);
        bool entered = !entry.InKeyIndex;
        if (entered)
        {
            IdentityMap map = MapOf(type);
            if (type.RequiredKey.Properties.Count > 1)
            {
                CompositeKey key = tracker.GetCompositeKey(entry);
                if (map.TryGet(key, out _))
                    throw Conflict(type, key.ToInvariantText());
                map.Add(entry, key);
            }
            else
            {
                ScalarValue key = tracker.GetKey(entry);
                if (map.TryGet(key, out _))
                    throw Conflict(type, key.ToInvariantText());
                map.Add(entry, key);
            }
        }

        entry.Snapshot = snapshot;
        Array.Clear(entry.ToWrite);
        entry.State = EntityState.Unchanged;
        if (entered)
            Fixer.KeysApplied(entry);
        RetakeNavigations(entry);
    }

    /// <summary>Whether another entry than <paramref name="self"/> holds <paramref name="key"/> in the key index.</summary>
    public bool IsKeyTaken(RuntimeEntityType type, in ScalarValue key, InternalEntry self) =>
        maps.TryGetValue(type, out IdentityMap? map)
        && map.TryGet(key, out InternalEntry? other)
        && !ReferenceEquals(other, self);

    /// <summary>
    /// The entries' keys for a failure message (the first 20), or empty text with sensitive data logging off.
    /// </summary>
    public string KeysOf(IEnumerable<InternalEntry> entries)
    {
        if (!SensitiveDataLogging)
            return "";
        const int shown = 20;
        var keys = new List<string>();
        int count = 0;
        foreach (InternalEntry entry in entries)
        {
            if (count++ >= shown)
                continue;
            RuntimeEntityType type = entry.EntityType;
            EntityTracker tracker = TrackerOf(type);
            string key =
                type.RequiredKey.Properties.Count > 1
                    ? tracker.GetCompositeKey(entry).ToInvariantText()
                    : tracker.GetKey(entry).ToInvariantText();
            keys.Add($"{type.DisplayName}({key})");
        }
        return $" Keys: {string.Join(", ", keys)}{(count > shown ? $" and {count - shown} more" : "")}.";
    }

    /// <summary>The typed operations of <paramref name="type"/>, created on first use.</summary>
    public EntityTracker TrackerOf(RuntimeEntityType type)
    {
        if (!trackers.TryGetValue(type, out EntityTracker? tracker))
        {
            tracker = EntityTracker.Create(this, type);
            trackers.Add(type, tracker);
        }

        return tracker;
    }

    private IdentityMap MapOf(RuntimeEntityType type)
    {
        if (!maps.TryGetValue(type, out IdentityMap? map))
        {
            map = new IdentityMap();
            maps.Add(type, map);
        }

        return map;
    }

    // Every property written on update: neither a key property nor one generated on add or update.
    private static void MarkAll(RuntimeEntityType type, ulong[] toWrite)
    {
        Array.Clear(toWrite);
        int keys = type.RequiredKey.Properties.Count;
        for (int i = keys; i < type.Properties.Count; i++)
        {
            if (type.Properties[i].Generated != ValueGeneration.OnAddOrUpdate)
                toWrite[i >> 6] |= 1UL << (i & 63);
        }
    }

    // A single key generated on add.
    private static bool KeyGenerated(RuntimeEntityType type) =>
        type.RequiredKey.Properties.Count == 1 && type.RequiredKey.Properties[0].Generated == ValueGeneration.OnAdd;

    // A single key generated on add that still holds its CLR default: 0 for an integer key, Guid.Empty for a Guid.
    internal static bool IsUnassigned<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, TEntity entity)
        where TEntity : class
    {
        if (type.HasCompositeKey || type.RequiredKey.Properties[0].Generated != ValueGeneration.OnAdd)
            return false;
        ScalarValue key = type.GetKey(entity);
        return key.Kind switch
        {
            ScalarKind.Int16 => key == ScalarValue.From((short)0),
            ScalarKind.Int32 => key == ScalarValue.From(0),
            ScalarKind.Int64 => key == ScalarValue.From(0L),
            ScalarKind.Guid => key == ScalarValue.From(Guid.Empty),
            _ => false,
        };
    }

    private static bool AssignGuidKey<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type, TEntity entity)
        where TEntity : class
    {
        if (type.HasCompositeKey)
            return false;
        RuntimeProperty property = type.RequiredKey.Properties[0];
        if (
            property.Generated != ValueGeneration.OnAdd
            || property.Kind != ScalarKind.Guid
            || type.GetKey(entity) != ScalarValue.From(Guid.Empty)
        )
        {
            return false;
        }

        type.Binders[property.Index].Set(entity, ScalarValue.From(Guid.CreateVersion7()));
        return true;
    }

    // The key's value only with sensitive data logging on.
    private InvalidOperationException Conflict(RuntimeEntityType type, string keyText) =>
        new(
            $"Another instance of {type.DisplayName} with the same key ({KeyNames(type)}"
                + (SensitiveDataLogging ? $" = {keyText}" : "")
                + ") is already tracked. A context tracks one instance per key: use the tracked instance, or detach it "
                + "first."
        );

    internal static InvalidOperationException KeyChanged(RuntimeEntityType type, RuntimeProperty property) =>
        new(
            $"{type.DisplayName}.{property.Name}: a key property of a tracked entity changed, and a save cannot change a "
                + "key. Restore its value, or delete and add the entity to give it a new key."
        );

    private static InvalidOperationException PendingKey(RuntimeEntityType type, RuntimeForeignKey foreignKey) =>
        new(
            $"{type.DisplayName}.{foreignKey.Properties[0].Name}: the key holds the key of {foreignKey.Principal.DisplayName}, "
                + "which is generated on add and has not been assigned, so the entity can only be Added or Detached. Add it, "
                + $"or save the {foreignKey.Principal.DisplayName} first."
        );

    private static InvalidOperationException GeneratedChanged(RuntimeEntityType type, RuntimeProperty property) =>
        new(
            $"{type.DisplayName}.{property.Name}: the property is generated by the database on add and update, so a save "
                + "has nothing to set for it, and its value changed. Restore its value; the database writes it."
        );

    private static InvalidOperationException NullKey(RuntimeEntityType type) =>
        new($"{type.DisplayName}: a key property ({KeyNames(type)}) holds null, and an entity is tracked by its key.");

    private static string KeyNames(RuntimeEntityType type) => string.Join(", ", type.RequiredKey.Properties.Select(p => p.Name));
}
