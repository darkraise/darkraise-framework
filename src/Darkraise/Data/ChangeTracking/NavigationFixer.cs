using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// Connects tracked entities through their navigations by foreign key (spec §3.4 Fix-up), and holds the dependents whose
/// foreign key waits for a principal's generated key (spec §3.4 "Keys that hold a pending value").
/// </summary>
[Experimental("DRDATA001")]
internal sealed class NavigationFixer(StateManager manager)
{
    private readonly RelationshipIndex index = new();

    // A dependent connected by navigation to an Added principal whose key is unassigned, both ways.
    private readonly Dictionary<InternalEntry, List<(InternalEntry Dependent, RuntimeForeignKey Key)>> waitingFor = [];
    private readonly Dictionary<InternalEntry, List<(RuntimeForeignKey Key, InternalEntry Principal)>> waitingOn = [];

    // The Added principal each filed dependent belongs to, both ways. Its key can change, and while two principals ask for
    // one key the value a dependent is filed under does not tell whose it is. A dependent without a link belongs to the
    // settled principal with its value, or to none.
    private readonly Dictionary<(InternalEntry Dependent, RuntimeForeignKey Key), InternalEntry> principalOf = [];
    private readonly Dictionary<InternalEntry, HashSet<(InternalEntry Dependent, RuntimeForeignKey Key)>> dependentsOf = [];

    // Tracked principals whose navigations can hold a dependent, per type: what a new dependent's collection scan reads.
    private readonly Dictionary<RuntimeEntityType, HashSet<InternalEntry>> holders = [];
    private readonly Dictionary<RuntimeEntityType, RuntimeSkipNavigation[]> joins = [];

    // While a connection or a step of a graph walk runs, how to take back each change made so far: of navigations, values,
    // filings and waiting lists.
    private List<Action>? undo;

    // What the running change detection applied where the navigation already held it, for a refusal to record.
    private List<AppliedNote>? applied;

    /// <summary>The dependents of every foreign key by value.</summary>
    public RelationshipIndex Index => index;

    /// <summary>
    /// The tracked principals the navigations of <paramref name="entity"/> name, per foreign key: its reference
    /// navigation's target, else the principal <paramref name="named"/> gives (a graph walk's), else, with
    /// <paramref name="scanCollections"/>, the tracked principal whose navigation holds it. A reference navigation to an
    /// untracked entity names none, and nothing replaces it.
    /// </summary>
    public List<(RuntimeForeignKey Key, InternalEntry Principal)>? FindPrincipals(
        RuntimeEntityType type,
        object entity,
        bool scanCollections,
        IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? named = null
    )
    {
        List<(RuntimeForeignKey, InternalEntry)>? found = null;
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
        {
            if (foreignKey.DependentToPrincipal?.Accessor.Get(entity) is { } target)
            {
                if (manager.Find(target) is { } byNavigation && byNavigation.EntityType == foreignKey.Principal)
                    (found ??= []).Add((foreignKey, byNavigation));
                continue;
            }
            if (NamedFor(named, foreignKey) is { } given)
            {
                (found ??= []).Add((foreignKey, given));
                continue;
            }
            if (
                !scanCollections
                || foreignKey.PrincipalToDependent is not { } back
                || !holders.TryGetValue(foreignKey.Principal, out HashSet<InternalEntry>? principals)
            )
            {
                continue;
            }
            foreach (InternalEntry principal in principals)
            {
                bool holds = back.Accessor is CollectionAccessor collection
                    ? collection.Contains(principal.Entity, entity)
                    : ReferenceEquals(back.Accessor.Get(principal.Entity), entity);
                if (holds && principal.State != EntityState.Deleted)
                {
                    (found ??= []).Add((foreignKey, principal));
                    break;
                }
            }
        }
        return found;
    }

    private static InternalEntry? NamedFor(
        IReadOnlyList<(RuntimeForeignKey Key, InternalEntry Principal)>? named,
        RuntimeForeignKey foreignKey
    )
    {
        foreach ((RuntimeForeignKey key, InternalEntry principal) in named ?? [])
        {
            if (key == foreignKey)
                return principal;
        }
        return null;
    }

    /// <summary>
    /// Connects <paramref name="entry"/>, which starts being tracked, both ways: as a dependent, to the principal its
    /// navigation names in <paramref name="found"/> or its foreign key holds; as a principal, to the tracked dependents
    /// filed under its key; as a join row, its two ends to each other. When a navigation setter or a read-only collection
    /// throws, every navigation change made so far is taken back before the exception leaves; the filing stays, for the
    /// caller to undo.
    /// </summary>
    public void Tracked(InternalEntry entry, List<(RuntimeForeignKey Key, InternalEntry Principal)>? found) =>
        Connect(entry, File(entry, found));

    /// <summary>
    /// Connects a tracked entry that entered the key index under a new key: as a principal, to the tracked dependents filed
    /// under it; as a join row, its two ends to each other. Its own foreign keys are left to the next change detection. A
    /// failure is taken back as in <see cref="Tracked"/>.
    /// </summary>
    public void KeyEntered(InternalEntry entry) => Connect(entry, []);

    private void Connect(InternalEntry entry, List<(RuntimeForeignKey Key, InternalEntry Principal)> principals)
    {
        undo = [];
        try
        {
            foreach ((RuntimeForeignKey foreignKey, InternalEntry principal) in principals)
                Connect(entry, foreignKey, principal);
            if (entry.InKeyIndex)
                ConnectDependents(entry);
            if (JoinsOf(entry.EntityType).Length > 0 && entry.State != EntityState.Deleted)
                ConnectJoinRow(entry);
            manager.WalkLog?.AddRange(undo);
        }
        catch
        {
            for (int i = undo.Count - 1; i >= 0; i--)
                undo[i]();
            throw;
        }
        finally
        {
            undo = null;
        }
    }

    // Files the entry as a dependent (the relationship index, or the waiting lists for a pending principal) and as a holder
    // for the collection scan, changing no navigation; returns the principals to connect it to. Throws nothing a navigation
    // could throw.
    private List<(RuntimeForeignKey Key, InternalEntry Principal)> File(
        InternalEntry entry,
        List<(RuntimeForeignKey Key, InternalEntry Principal)>? found
    )
    {
        RuntimeEntityType type = entry.EntityType;
        List<(RuntimeForeignKey Key, InternalEntry Principal)> principals = [];
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
        {
            InternalEntry? principal = null;
            foreach ((RuntimeForeignKey key, InternalEntry named) in found ?? [])
            {
                if (key == foreignKey)
                    principal = named;
            }
            if (principal is not null && KeyPending(principal))
            {
                Wait(entry, foreignKey, principal);
                principals.Add((foreignKey, principal));
                continue;
            }
            CompositeKey? value = ForeignKeyOf(entry, foreignKey);
            if (
                principal is null
                && value is { } held
                && foreignKey.DependentToPrincipal?.Accessor.Get(entry.Entity) is null
                && PrincipalAt(foreignKey, held) is { } byKey
            )
            {
                principal = byKey;
            }
            SetFiled(entry, foreignKey, value, principal);
            if (principal is not null)
                principals.Add((foreignKey, principal));
        }

        if (HoldsDependents(type))
        {
            if (!holders.TryGetValue(type, out HashSet<InternalEntry>? set))
            {
                set = [];
                holders.Add(type, set);
            }
            set.Add(entry);
        }
        return principals;
    }

    /// <summary>
    /// A principal's key was assigned and it entered the key index: the dependents waiting for it take its key, and its
    /// tracked dependents are connected.
    /// </summary>
    public void KeysApplied(InternalEntry principal)
    {
        if (waitingFor.Remove(principal, out List<(InternalEntry Dependent, RuntimeForeignKey Key)>? waiting))
        {
            foreach ((InternalEntry dependent, RuntimeForeignKey foreignKey) in waiting)
            {
                List<(RuntimeForeignKey Key, InternalEntry Principal)> on = waitingOn[dependent];
                on.Remove((foreignKey, principal));
                if (on.Count == 0)
                    waitingOn.Remove(dependent);
                CopyKey(dependent, foreignKey, principal);
            }
        }
        if (principal.InKeyIndex)
            ConnectDependents(principal);
    }

    /// <summary>The value <paramref name="dependent"/> is filed under for <paramref name="foreignKey"/>.</summary>
    public CompositeKey? Filed(InternalEntry dependent, RuntimeForeignKey foreignKey) => index.Filed(dependent, foreignKey);

    /// <summary>Whether <paramref name="dependent"/>'s <paramref name="foreignKey"/> waits for a principal's pending key.</summary>
    public bool WaitsFor(InternalEntry dependent, RuntimeForeignKey foreignKey) =>
        WaitingPrincipal(dependent, foreignKey) is not null;

    /// <summary>The principal whose pending key <paramref name="dependent"/>'s <paramref name="foreignKey"/> waits for.</summary>
    public InternalEntry? WaitingPrincipal(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        foreach ((RuntimeForeignKey key, InternalEntry principal) in waitingOn.GetValueOrDefault(dependent) ?? [])
        {
            if (key == foreignKey)
                return principal;
        }
        return null;
    }

    /// <summary>
    /// The application changed <paramref name="dependent"/>'s foreign-key value: the dependent moves to the tracked
    /// principal with the new key, or its reference navigation is cleared when none is tracked. A required foreign key set to
    /// null severs the dependent.
    /// </summary>
    /// <exception cref="InvalidOperationException">The foreign key is part of a settled entry's key.</exception>
    public void ForeignKeyChanged(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        if (dependent.State != EntityState.Added && TouchesKey(dependent.EntityType, foreignKey))
            throw StateManager.KeyChanged(dependent.EntityType, FirstKeyProperty(dependent.EntityType, foreignKey));
        if (foreignKey.IsRequired && ForeignKeyOf(dependent, foreignKey) is null)
        {
            Sever(dependent, foreignKey);
            SetFiled(dependent, foreignKey, null, null);
            return;
        }
        FollowKey(dependent, foreignKey);
    }

    /// <summary>
    /// The values of <paramref name="dependent"/> were set back to the originals: when its <paramref name="foreignKey"/>
    /// was moved, waits for a principal's key or was severed, its navigations follow the value it holds again.
    /// </summary>
    public void ForeignKeyRestored(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        if (
            WaitsFor(dependent, foreignKey)
            || manager.Deletes.IsSevered(dependent, foreignKey)
            || index.Filed(dependent, foreignKey) != ForeignKeyOf(dependent, foreignKey)
        )
        {
            FollowKey(dependent, foreignKey);
        }
    }

    /// <summary>
    /// Takes back what the application changed about <paramref name="dependent"/>, and no detection saw yet, in the
    /// navigations of the principals its reference navigation names and its <paramref name="foreignKey"/> holds, filed and
    /// current. One that only another principal's collection names is that principal's change, as in EF Core.
    /// </summary>
    public void RestorePrincipals(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        if (foreignKey.PrincipalToDependent is not { } toDependent)
            return;
        List<InternalEntry> principals = PrincipalsOf(dependent, foreignKey);
        if (ForeignKeyOf(dependent, foreignKey) is { } value && PrincipalAt(foreignKey, value) is { } held)
            principals.Add(held);
        foreach (InternalEntry principal in principals)
        {
            if (principal.EntityType != foreignKey.Principal || principal.Navigations is not { } recorded)
                continue;
            int slot = NavigationSnapshot.SlotOf(principal.EntityType, toDependent.Name);
            if (toDependent.Accessor is CollectionAccessor collection)
            {
                bool member = recorded.Members(slot).Contains(dependent.Entity);
                if (member == collection.Contains(principal.Entity, dependent.Entity))
                    continue;
                if (member)
                    collection.Add(principal.Entity, dependent.Entity);
                else
                    collection.Remove(principal.Entity, dependent.Entity);
                continue;
            }
            object? now = toDependent.Accessor.Get(principal.Entity);
            object? before = recorded.Reference(slot);
            if (
                !ReferenceEquals(now, before)
                && (ReferenceEquals(now, dependent.Entity) || (now is null && ReferenceEquals(before, dependent.Entity)))
            )
            {
                toDependent.Accessor.Set(principal.Entity, before);
            }
        }
    }

    /// <summary>
    /// <paramref name="dependent"/>, severed through <paramref name="foreignKey"/>, was given an explicit state that keeps
    /// it: it takes the principal its foreign key names, or, when <paramref name="discard"/> is false and its reference
    /// navigation names a principal again, only stops being severed, the next detection applying that edit. A null key leaves
    /// it severed. A navigation that refuses the change takes every change of the call back.
    /// </summary>
    public void Restate(InternalEntry dependent, RuntimeForeignKey foreignKey, bool discard)
    {
        if (ForeignKeyOf(dependent, foreignKey) is null)
            return;
        if (!discard && foreignKey.DependentToPrincipal?.Accessor.Get(dependent.Entity) is not null)
            manager.Deletes.Rejoined(dependent, foreignKey);
        else
            InWalk(() => FollowKey(dependent, foreignKey));
    }

    private void FollowKey(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        CompositeKey? value = ForeignKeyOf(dependent, foreignKey);
        InternalEntry? principal = null;
        if (value is { } held)
        {
            // The application may have given its principal the same new key.
            if (
                principalOf.TryGetValue((dependent, foreignKey), out InternalEntry? own)
                && !KeyPending(own)
                && KeyOf(own) == held
            )
                principal = own;
            else
                principal = PrincipalAt(foreignKey, held);
        }
        Release(dependent, foreignKey, principal);
        StopWaiting(dependent, foreignKey);
        SetFiled(dependent, foreignKey, value, principal);
        manager.Deletes.Rejoined(dependent, foreignKey);
        if (principal is not null)
        {
            Displace(dependent, foreignKey, principal);
            Connect(dependent, foreignKey, principal);
        }
        else if (foreignKey.DependentToPrincipal is { } toPrincipal)
        {
            SetReference(toPrincipal.Accessor, dependent.Entity, null);
        }
    }

    /// <summary>
    /// Runs <paramref name="change"/>, a fix-up call, with each navigation and foreign-key value it changes recorded: in the
    /// log of the graph walk it is part of, if any, so a walk that fails later takes them back; a change that throws is
    /// taken back before the exception leaves.
    /// </summary>
    public void InWalk(Action change)
    {
        List<Action>? outer = undo;
        List<Action> changes = [];
        undo = changes;
        try
        {
            change();
            (outer ?? manager.WalkLog)?.AddRange(changes);
        }
        catch
        {
            for (int i = changes.Count - 1; i >= 0; i--)
                changes[i]();
            throw;
        }
        finally
        {
            undo = outer;
        }
    }

    /// <summary>
    /// The application changed a reference navigation of <paramref name="entry"/> from <paramref name="oldValue"/> to
    /// <paramref name="newValue"/>, which is tracked when not null. On the dependent's side the dependent moves to the new
    /// principal, or is severed; on a principal's one-to-one side the old dependent is severed and the new one moves.
    /// </summary>
    /// <exception cref="InvalidOperationException">The move would change a settled entry's key.</exception>
    public void NavigationChanged(InternalEntry entry, RuntimeNavigation navigation, object? oldValue, object? newValue)
    {
        if (navigation.ForeignKey is not { } foreignKey)
            return;
        if (foreignKey.DependentToPrincipal == navigation)
        {
            if (newValue is null)
                Sever(entry, foreignKey);
            else if (manager.Find(newValue) is { } principal && principal.EntityType == foreignKey.Principal)
                MoveTo(entry, foreignKey, principal);
            return;
        }
        if (newValue is not null && manager.Find(newValue) is { } taken)
            RefuseKeyChange(taken, foreignKey, entry);
        if (oldValue is not null && manager.Find(oldValue) is { } previous && Names(previous, foreignKey, entry))
            Sever(previous, foreignKey);
        if (newValue is not null && manager.Find(newValue) is { } dependent)
            MoveTo(dependent, foreignKey, entry);
        Note(entry.Entity, navigation.Accessor, null);
    }

    /// <summary>
    /// The application added <paramref name="added"/> to, and removed <paramref name="removed"/> from, a collection
    /// navigation of the principal <paramref name="entry"/>: an added tracked member moves to it, and a removed member it
    /// still holds is severed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The move would change a settled entry's key.</exception>
    public void CollectionChanged(
        InternalEntry entry,
        RuntimeNavigation navigation,
        IReadOnlyList<object> added,
        IReadOnlyList<object> removed
    )
    {
        if (navigation.ForeignKey is not { } foreignKey)
            return;
        foreach (object member in added)
        {
            if (manager.Find(member) is { } dependent && dependent.EntityType == foreignKey.Dependent)
                MoveTo(dependent, foreignKey, entry);
        }
        foreach (object member in removed)
        {
            if (manager.Find(member) is { } dependent && Names(dependent, foreignKey, entry))
                Sever(dependent, foreignKey);
        }
    }

    /// <summary>
    /// The application added <paramref name="added"/> to, and removed <paramref name="removed"/> from, a skip collection
    /// of <paramref name="entry"/> (spec §3.3, R14): an added tracked member gets the pair's join row Added (a Deleted row
    /// of the pair is attached again) and holds the entry in its inverse; a removed one's join row is deleted and its
    /// inverse lets the entry go.
    /// </summary>
    public void CollectionChanged(
        InternalEntry entry,
        RuntimeSkipNavigation skip,
        IReadOnlyList<object> added,
        IReadOnlyList<object> removed
    )
    {
        foreach (object member in added)
        {
            if (manager.Find(member) is not { } other || other.EntityType != skip.TargetType)
                continue;
            InternalEntry? row = FindJoinRow(skip, entry, other);
            if (row is null)
                manager.Walker.Join(skip, entry, other, TrackOperation.Add);
            else if (row.State == EntityState.Deleted)
                manager.Track(row.EntityType, row.Entity, TrackOperation.Attach);
            Note(entry.Entity, skip.Accessor, member);
            if (skip.Inverse is { } inverse)
                AddMember(inverse.Accessor, member, entry.Entity);
        }
        foreach (object member in removed)
        {
            if (manager.Find(member) is not { } other || other.EntityType != skip.TargetType)
                continue;
            if (FindJoinRow(skip, entry, other) is { State: not EntityState.Deleted } row)
                manager.Track(row.EntityType, row.Entity, TrackOperation.Remove);
            Note(entry.Entity, skip.Accessor, member);
            if (skip.Inverse is { } inverse)
                RemoveMember(inverse.Accessor, member, entry.Entity);
        }
    }

    // A settled dependent whose key holds the foreign key cannot take another principal. A one-to-one principal asks
    // before it severs the dependent it displaces, so a refusal leaves both as they were.
    private void RefuseKeyChange(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        if (
            dependent.State != EntityState.Added
            && TouchesKey(dependent.EntityType, foreignKey)
            && (KeyPending(principal) || ForeignKeyOf(dependent, foreignKey) != KeyOf(principal))
        )
            throw StateManager.KeyChanged(dependent.EntityType, FirstKeyProperty(dependent.EntityType, foreignKey));
    }

    /// <summary>Starts noting what a change detection applies where the application had already made the change.</summary>
    public void BeginDetection() => applied = [];

    /// <summary>
    /// Ends the change detection. A refused one records each noted navigation in its snapshot as it holds now, so that the
    /// application setting the old value back is seen as a change; one that succeeded records nothing more.
    /// </summary>
    public void EndDetection(bool refused)
    {
        List<AppliedNote> notes = applied!;
        applied = null;
        if (!refused)
            return;
        foreach ((object entity, NavigationAccessor accessor, object? member) in notes)
        {
            (NavigationSnapshot? snapshot, int slot) = SnapshotOf(entity, accessor);
            if (snapshot is null)
                continue;
            if (accessor is not CollectionAccessor collection)
                snapshot.SetReference(slot, accessor.Get(entity));
            else if (collection.Members(entity).Contains(member!, ReferenceEqualityComparer.Instance))
                snapshot.Add(slot, member!);
            else
                snapshot.Remove(slot, member!);
        }
    }

    private void Note(object entity, NavigationAccessor accessor, object? member)
    {
        if (applied is not { } notes)
            return;
        var note = new AppliedNote(entity, accessor, member);
        notes.Add(note);
        // By reference: a severing that failed inside the walk may have dropped the note already.
        undo?.Add(() =>
        {
            int at = notes.FindLastIndex(each => ReferenceEquals(each, note));
            if (at >= 0)
                notes.RemoveAt(at);
        });
    }

    private void DropNotesSince(int count)
    {
        if (applied is { } notes && notes.Count > count)
            notes.RemoveRange(count, notes.Count - count);
    }

    private sealed record AppliedNote(object Entity, NavigationAccessor Accessor, object? Member);

    // The dependent takes the principal: its foreign key holds the principal's key (or waits for it), its navigations
    // reach the principal, and the principals it left let it go.
    private void MoveTo(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        bool settled = dependent.State != EntityState.Added;
        bool pending = KeyPending(principal);
        CompositeKey? before = ForeignKeyOf(dependent, foreignKey);
        RefuseKeyChange(dependent, foreignKey, principal);

        Release(dependent, foreignKey, principal);
        Displace(dependent, foreignKey, principal);
        StopWaiting(dependent, foreignKey);
        if (manager.Deletes.IsSevered(dependent, foreignKey))
            undo?.Add(() => manager.Deletes.MarkSevered(dependent, foreignKey));
        manager.Deletes.Rejoined(dependent, foreignKey);
        if (settled && undo is not null)
        {
            (EntityState state, ulong[] toWrite) = (dependent.State, [.. dependent.ToWrite]);
            undo.Add(() =>
            {
                dependent.State = state;
                Array.Copy(toWrite, dependent.ToWrite, toWrite.Length);
            });
        }
        if (pending)
        {
            SetFiled(dependent, foreignKey, null, null);
            Wait(dependent, foreignKey, principal);
            if (settled)
                StateManager.MarkForeignKey(dependent, foreignKey);
        }
        else
        {
            CopyKey(dependent, foreignKey, principal);
            if (settled && before != KeyOf(principal))
                StateManager.MarkForeignKey(dependent, foreignKey);
        }
        Connect(dependent, foreignKey, principal);
    }

    /// <summary>
    /// <paramref name="dependent"/> lost its principal through <paramref name="foreignKey"/> (spec §3.4 severing): its
    /// navigations let go, and the delete behaviours decide what happens to its foreign key or to the dependent.
    /// </summary>
    public void Sever(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        int noted = applied?.Count ?? 0;
        try
        {
            Release(dependent, foreignKey, keep: null);
            if (foreignKey.DependentToPrincipal is { } toPrincipal)
                SetReference(toPrincipal.Accessor, dependent.Entity, null);
        }
        catch (Exception)
        {
            // Until the dependent lets its principal go its key and reference are untouched, so the next detection must see
            // the removal the application made again. A later throw leaves the severing applied, and its notes with it.
            DropNotesSince(noted);
            throw;
        }
        if (WaitsFor(dependent, foreignKey))
        {
            // Unfiled, the key it holds would look changed to the next detection, which would take the severing back.
            StopWaiting(dependent, foreignKey);
            SetFiled(dependent, foreignKey, ForeignKeyOf(dependent, foreignKey), null);
        }
        manager.Deletes.Severed(dependent, foreignKey);
    }

    /// <summary>
    /// Sets <paramref name="foreignKey"/>'s properties of <paramref name="dependent"/> to null and unfiles it; a settled
    /// entry whose value changed has them marked to write.
    /// </summary>
    public void ClearForeignKey(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        EntityTracker tracker = manager.TrackerOf(dependent.EntityType);
        bool changed = false;
        foreach (RuntimeProperty property in foreignKey.Properties)
        {
            if (tracker.Get(dependent, property.Index).IsNull)
                continue;
            tracker.Set(dependent, property.Index, ScalarValue.Null(property.Kind));
            changed = true;
        }
        SetFiled(dependent, foreignKey, null, null);
        if (changed && dependent.State != EntityState.Added)
            StateManager.MarkForeignKey(dependent, foreignKey);
    }

    /// <summary>
    /// <paramref name="entry"/> leaves the tracker because its row is gone, or will never be written: its principals'
    /// navigations, both ends of a join it is or was joined by, and its dependents' references let it go. Its own
    /// navigations stay, and so do those of an entity that is Deleted or leaves with it. A navigation that refuses the
    /// change keeps the entity: the entry leaves all the same, after a commit that cannot be taken back.
    /// </summary>
    public void Disconnect(InternalEntry entry)
    {
        RuntimeEntityType type = entry.EntityType;
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
        {
            if (foreignKey.PrincipalToDependent is not { } toDependent)
                continue;
            foreach (InternalEntry principal in PrincipalsOf(entry, foreignKey))
            {
                if (principal.EntityType == foreignKey.Principal && Stays(principal))
                    LetGo(toDependent.Accessor, principal.Entity, entry.Entity);
            }
        }
        foreach (RuntimeSkipNavigation skip in JoinsOf(type))
            DisconnectEnds(entry, skip);
        foreach (RuntimeForeignKey foreignKey in type.ReferencingForeignKeys)
        {
            foreach (InternalEntry dependent in DependentsOf(entry, foreignKey))
            {
                foreach (RuntimeSkipNavigation skip in JoinsOf(dependent.EntityType))
                {
                    if (skip.ForeignKey == foreignKey || skip.InverseForeignKey == foreignKey)
                        DisconnectEnds(dependent, skip);
                }
                if (foreignKey.DependentToPrincipal is { } toPrincipal && Stays(dependent))
                    LetGo(toPrincipal.Accessor, dependent.Entity, entry.Entity);
            }
        }
    }

    private void DisconnectEnds(InternalEntry row, RuntimeSkipNavigation skip)
    {
        if (EndOf(row, skip.ForeignKey) is { } from && Stays(from) && EndOf(row, skip.InverseForeignKey) is { } to)
            LetGo(skip.Accessor, from.Entity, to.Entity);
    }

    private InternalEntry? EndOf(InternalEntry row, RuntimeForeignKey foreignKey) =>
        WaitingPrincipal(row, foreignKey) ?? PrincipalByValue(row, foreignKey, ForeignKeyOf(row, foreignKey));

    // The tracked principal the dependent belongs to by the foreign-key value it holds: the one it is linked to while it is
    // filed under that value, else the one the identity map holds there.
    private InternalEntry? PrincipalByValue(InternalEntry dependent, RuntimeForeignKey foreignKey, CompositeKey? value)
    {
        if (value is not { } held)
            return null;
        if (
            principalOf.TryGetValue((dependent, foreignKey), out InternalEntry? linked)
            && index.Filed(dependent, foreignKey) == held
        )
            return linked;
        return PrincipalAt(foreignKey, held);
    }

    // The entry the identity map holds under the key, unless the application has given it another one since.
    private InternalEntry? PrincipalAt(RuntimeForeignKey foreignKey, CompositeKey key) =>
        manager.TryGetIndexed(foreignKey.Principal, key, out InternalEntry? found)
        && (found.State != EntityState.Added || KnownKey(found) == key)
            ? found
            : null;

    private static bool Stays(InternalEntry entry) => entry is { State: not EntityState.Deleted, IsLeaving: false };

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "An entity's setter or collection may throw anything, and the save that deleted the row has committed."
    )]
    private void LetGo(NavigationAccessor accessor, object entity, object target)
    {
        try
        {
            if (accessor is CollectionAccessor collection)
                RemoveMember(collection, entity, target);
            else if (ReferenceEquals(accessor.Get(entity), target))
                SetReference(accessor, entity, null);
        }
        catch (Exception)
        {
            // The navigation keeps the entity it refuses to let go.
        }
    }

    // Every principal other than keep that the dependent's navigation, filed key or waiting list names lets it go from its
    // navigation to the dependent.
    private void Release(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry? keep)
    {
        if (foreignKey.PrincipalToDependent is not { } toDependent)
            return;
        foreach (InternalEntry principal in PrincipalsOf(dependent, foreignKey))
        {
            if (principal == keep || principal.EntityType != foreignKey.Principal)
                continue;
            if (toDependent.Accessor is CollectionAccessor collection)
                RemoveMember(collection, principal.Entity, dependent.Entity);
            else if (ReferenceEquals(toDependent.Accessor.Get(principal.Entity), dependent.Entity))
                SetReference(toDependent.Accessor, principal.Entity, null);
        }
    }

    // The tracked entries the dependent's navigation, filed key and waiting list name; one may appear twice.
    private List<InternalEntry> PrincipalsOf(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        List<InternalEntry> previous = [];
        if (
            foreignKey.DependentToPrincipal?.Accessor.Get(dependent.Entity) is { } named
            && manager.Find(named) is { } byNavigation
        )
            previous.Add(byNavigation);
        if (PrincipalByValue(dependent, foreignKey, index.Filed(dependent, foreignKey)) is { } byValue)
            previous.Add(byValue);
        foreach ((RuntimeForeignKey key, InternalEntry waited) in waitingOn.GetValueOrDefault(dependent) ?? [])
        {
            if (key == foreignKey)
                previous.Add(waited);
        }
        return previous;
    }

    // A one-to-one principal taking a new dependent severs the dependent it held.
    private void Displace(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        if (
            foreignKey.PrincipalToDependent is { Accessor: not CollectionAccessor } toDependent
            && toDependent.Accessor.Get(principal.Entity) is { } held
            && !ReferenceEquals(held, dependent.Entity)
            && manager.Find(held) is { } other
            && Names(other, foreignKey, principal)
        )
        {
            Sever(other, foreignKey);
        }
    }

    // Whether the dependent's relationship still names the principal: by navigation, or without one by its waiting list
    // or filed key.
    private bool Names(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        if (foreignKey.DependentToPrincipal?.Accessor.Get(dependent.Entity) is { } named)
            return ReferenceEquals(named, principal.Entity);
        return Reaches(dependent, foreignKey, index.Filed(dependent, foreignKey), principal);
    }

    // Whether the dependent, holding value in its foreign key, waits for the principal or belongs to it.
    private bool Reaches(InternalEntry dependent, RuntimeForeignKey foreignKey, CompositeKey? value, InternalEntry principal) =>
        (WaitingPrincipal(dependent, foreignKey) ?? PrincipalByValue(dependent, foreignKey, value)) is { } reached
            ? reached == principal
            : value is { } held && !KeyPending(principal) && held == KeyOf(principal);

    private void StopWaiting(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        if (!waitingOn.TryGetValue(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on))
            return;
        foreach ((RuntimeForeignKey key, InternalEntry principal) in on.ToArray())
        {
            if (key == foreignKey)
                RemoveWaiting(dependent, key, principal);
        }
    }

    private static RuntimeProperty FirstKeyProperty(RuntimeEntityType type, RuntimeForeignKey foreignKey) =>
        foreignKey.Properties.First(property => property.Index < type.RequiredKey.Properties.Count);

    /// <summary>The dependent takes the key of each principal it waits for whose key is no longer pending.</summary>
    public void ResolvePending(InternalEntry dependent)
    {
        if (!waitingOn.TryGetValue(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on))
            return;
        foreach ((RuntimeForeignKey foreignKey, InternalEntry principal) in on.ToArray())
        {
            if (KeyPending(principal))
                continue;
            RemoveWaiting(dependent, foreignKey, principal);
            CopyKey(dependent, foreignKey, principal);
        }
    }

    /// <summary>
    /// The key of <paramref name="entry"/>, settled until now under <paramref name="key"/>, can change or has changed: its
    /// dependents, filed under that key, are linked to it and follow it at the next <see cref="FollowKeys"/>.
    /// </summary>
    public void Unsettled(InternalEntry entry, CompositeKey key)
    {
        foreach (RuntimeForeignKey foreignKey in entry.EntityType.ReferencingForeignKeys)
        {
            foreach (InternalEntry dependent in index.Dependents(foreignKey, key))
            {
                if (!principalOf.ContainsKey((dependent, foreignKey)))
                    Link(dependent, foreignKey, entry);
            }
        }
    }

    /// <summary>
    /// The dependents of every entry of <paramref name="entries"/> whose assigned key the application changed take the new
    /// key, or wait when the entry has none any more, as EF Core's key propagation does. They do not follow to a key that
    /// another entry holds or asks for too, because the save refuses it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The foreign key is part of a settled dependent's key.</exception>
    public void FollowKeys(IReadOnlyCollection<InternalEntry> entries)
    {
        List<(InternalEntry Principal, RuntimeForeignKey Key, InternalEntry Dependent)> moves = [];
        // A dependent whose own key holds the foreign key passes the change on, one level a round.
        do
        {
            moves.Clear();
            Dictionary<(RuntimeEntityType, CompositeKey), int>? asked = null;
            foreach (InternalEntry entry in entries)
            {
                if (
                    entry.EntityType.ReferencingForeignKeys.Count == 0
                    || (entry.State != EntityState.Added && !dependentsOf.ContainsKey(entry))
                )
                    continue;
                CompositeKey? now = KnownKey(entry);
                List<(InternalEntry Dependent, RuntimeForeignKey Key)> behind = Behind(entry, now);
                if (behind.Count == 0 || (now is { } key && IsTaken(entry, key, asked ??= AskedKeys(entries))))
                    continue;
                foreach ((InternalEntry dependent, RuntimeForeignKey foreignKey) in behind)
                {
                    if (dependent.State != EntityState.Added && TouchesKey(dependent.EntityType, foreignKey))
                        throw StateManager.KeyChanged(dependent.EntityType, FirstKeyProperty(dependent.EntityType, foreignKey));
                    moves.Add((entry, foreignKey, dependent));
                }
            }
            foreach ((InternalEntry principal, RuntimeForeignKey foreignKey, InternalEntry dependent) in moves)
                Follow(dependent, foreignKey, principal);
        } while (moves.Count > 0);
    }

    /// <summary>
    /// The Added <paramref name="dependent"/> takes the keys its principals have by now, as <see cref="FollowKeys"/> would
    /// give it; false when it took none.
    /// </summary>
    public bool TakeKeys(InternalEntry dependent)
    {
        bool taken = false;
        foreach (RuntimeForeignKey foreignKey in dependent.EntityType.ForeignKeys)
        {
            if (!principalOf.TryGetValue((dependent, foreignKey), out InternalEntry? principal))
                continue;
            CompositeKey? now = KnownKey(principal);
            if (
                index.Filed(dependent, foreignKey) == now
                || (now is { } key && IsTaken(principal, key, AskedKeys(manager.Entries)))
            )
                continue;
            Follow(dependent, foreignKey, principal);
            taken = true;
        }
        return taken;
    }

    private void Follow(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        if (KeyPending(principal))
        {
            SetFiled(dependent, foreignKey, null, null);
            Wait(dependent, foreignKey, principal);
        }
        else
        {
            CopyKey(dependent, foreignKey, principal);
        }
        StateManager.MarkForeignKey(dependent, foreignKey);
    }

    // The entry's dependents filed under another key than now. A deleted one keeps its value, and so does one whose
    // navigation names another entity.
    private List<(InternalEntry Dependent, RuntimeForeignKey Key)> Behind(InternalEntry entry, CompositeKey? now)
    {
        List<(InternalEntry Dependent, RuntimeForeignKey Key)> behind = [];
        foreach ((InternalEntry dependent, RuntimeForeignKey foreignKey) in dependentsOf.GetValueOrDefault(entry) ?? [])
        {
            if (index.Filed(dependent, foreignKey) != now && Follows(dependent, foreignKey, entry))
                behind.Add((dependent, foreignKey));
        }
        return behind;
    }

    private static bool Follows(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal) =>
        dependent.State != EntityState.Deleted
        && (
            foreignKey.DependentToPrincipal?.Accessor.Get(dependent.Entity) is not { } named
            || ReferenceEquals(named, principal.Entity)
        );

    // The key an entry's dependents are to hold: null while an Added one's is pending. A settled entry's cannot change.
    private CompositeKey? KnownKey(InternalEntry entry) =>
        entry.State != EntityState.Added && entry.InKeyIndex ? IndexedKeyOf(entry)
        : KeyPending(entry) ? null
        : KeyOf(entry);

    private static CompositeKey IndexedKeyOf(InternalEntry entry) =>
        entry.EntityType.RequiredKey.Properties.Count > 1 ? entry.IndexedCompositeKey : new CompositeKey([entry.IndexedKey]);

    // How many Added principals have each key now.
    private Dictionary<(RuntimeEntityType, CompositeKey), int> AskedKeys(IReadOnlyCollection<InternalEntry> entries)
    {
        Dictionary<(RuntimeEntityType, CompositeKey), int> asked = [];
        foreach (InternalEntry entry in entries)
        {
            if (
                entry.State == EntityState.Added
                && entry.EntityType.ReferencingForeignKeys.Count > 0
                && KnownKey(entry) is { } key
            )
                asked[(entry.EntityType, key)] = asked.GetValueOrDefault((entry.EntityType, key)) + 1;
        }
        return asked;
    }

    // Whether an entry other than this one has the key: an Added one now, a settled one for good.
    private bool IsTaken(InternalEntry entry, CompositeKey key, Dictionary<(RuntimeEntityType, CompositeKey), int> asked) =>
        asked.GetValueOrDefault((entry.EntityType, key)) > (entry.State == EntityState.Added ? 1 : 0)
        || (
            manager.TryGetIndexed(entry.EntityType, key, out InternalEntry? other)
            && other != entry
            && other.State != EntityState.Added
        );

    /// <summary>Whether a key property of <paramref name="dependent"/> waits for a principal's unassigned key.</summary>
    public bool HasPendingKey(InternalEntry dependent) => PendingKey(dependent) is not null;

    /// <summary>The foreign key, part of <paramref name="dependent"/>'s key, that waits for a principal's unassigned key.</summary>
    public RuntimeForeignKey? PendingKey(InternalEntry dependent)
    {
        if (!waitingOn.TryGetValue(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on))
            return null;
        foreach ((RuntimeForeignKey foreignKey, _) in on)
        {
            if (TouchesKey(dependent.EntityType, foreignKey))
                return foreignKey;
        }
        return null;
    }

    /// <summary>
    /// Whether a tracked row of <paramref name="skip"/>'s join type joins <paramref name="from"/> (its declaring side) to
    /// <paramref name="to"/>, by key or, for an end whose key is pending, through the waiting lists.
    /// </summary>
    public bool HasJoinRow(RuntimeSkipNavigation skip, InternalEntry from, InternalEntry to) =>
        FindJoinRow(skip, from, to) is not null;

    /// <summary>The tracked row of <paramref name="skip"/>'s join type that joins <paramref name="from"/> to <paramref name="to"/>.</summary>
    public InternalEntry? FindJoinRow(RuntimeSkipNavigation skip, InternalEntry from, InternalEntry to)
    {
        foreach (InternalEntry row in DependentsOf(from, skip.ForeignKey))
        {
            if (
                row.EntityType == skip.JoinType
                && Reaches(row, skip.InverseForeignKey, ForeignKeyOf(row, skip.InverseForeignKey), to)
            )
                return row;
        }
        return null;
    }

    /// <summary>
    /// The tracked dependents of <paramref name="principal"/> through <paramref name="foreignKey"/>: those waiting for its
    /// key, those linked to it, whatever key they are filed under, and those filed under its key that belong to no other.
    /// </summary>
    public List<InternalEntry> DependentsOf(InternalEntry principal, RuntimeForeignKey foreignKey)
    {
        List<InternalEntry> dependents = [];
        HashSet<InternalEntry> seen = [];
        foreach ((InternalEntry dependent, RuntimeForeignKey key) in waitingFor.GetValueOrDefault(principal) ?? [])
        {
            if (key == foreignKey && seen.Add(dependent))
                dependents.Add(dependent);
        }
        if (KnownKey(principal) is { } held)
        {
            bool holds = PrincipalAt(foreignKey, held) is not { } at || at == principal;
            foreach (InternalEntry dependent in index.Dependents(foreignKey, held))
            {
                bool belongs = principalOf.TryGetValue((dependent, foreignKey), out InternalEntry? linked)
                    ? linked == principal
                    : holds;
                if (belongs && seen.Add(dependent))
                    dependents.Add(dependent);
            }
        }
        foreach ((InternalEntry dependent, RuntimeForeignKey key) in dependentsOf.GetValueOrDefault(principal) ?? [])
        {
            if (key == foreignKey && seen.Add(dependent))
                dependents.Add(dependent);
        }
        return dependents;
    }

    /// <summary>
    /// Whether <paramref name="principal"/> is Added with a key that is not known yet, or that holds null, which the save
    /// refuses.
    /// </summary>
    public bool KeyPending(InternalEntry principal) =>
        principal.State == EntityState.Added
        && (manager.TrackerOf(principal.EntityType).IsUnassigned(principal) || HasPendingKey(principal) || HasNullKey(principal));

    private bool HasNullKey(InternalEntry principal)
    {
        EntityTracker tracker = manager.TrackerOf(principal.EntityType);
        foreach (RuntimeProperty property in principal.EntityType.RequiredKey.Properties)
        {
            if (tracker.Get(principal, property.Index).IsNull)
                return true;
        }
        return false;
    }

    /// <summary>Whether a property of <paramref name="foreignKey"/> is a key property of <paramref name="type"/>.</summary>
    public static bool TouchesKey(RuntimeEntityType type, RuntimeForeignKey foreignKey)
    {
        int keys = type.RequiredKey.Properties.Count;
        foreach (RuntimeProperty property in foreignKey.Properties)
        {
            if (property.Index < keys)
                return true;
        }
        return false;
    }

    /// <summary>The values of <paramref name="principal"/>'s key properties.</summary>
    public CompositeKey KeyOf(InternalEntry principal)
    {
        EntityTracker tracker = manager.TrackerOf(principal.EntityType);
        IReadOnlyList<RuntimeProperty> properties = principal.EntityType.RequiredKey.Properties;
        var values = new ScalarValue[properties.Count];
        for (int i = 0; i < values.Length; i++)
            values[i] = tracker.Get(principal, properties[i].Index);
        return new CompositeKey(values);
    }

    /// <summary>The entry stopped being tracked: it leaves the index, the waiting lists and the scan.</summary>
    public void Untracked(InternalEntry entry)
    {
        if (dependentsOf.Remove(entry, out HashSet<(InternalEntry Dependent, RuntimeForeignKey Key)>? linked))
        {
            foreach ((InternalEntry Dependent, RuntimeForeignKey Key) link in linked)
                principalOf.Remove(link);
        }
        ForgetDependent(entry);
        if (waitingFor.Remove(entry, out List<(InternalEntry Dependent, RuntimeForeignKey Key)>? waiting))
        {
            foreach ((InternalEntry dependent, RuntimeForeignKey foreignKey) in waiting)
            {
                List<(RuntimeForeignKey Key, InternalEntry Principal)> on = waitingOn[dependent];
                on.Remove((foreignKey, entry));
                if (on.Count == 0)
                    waitingOn.Remove(dependent);
            }
        }
        if (holders.TryGetValue(entry.EntityType, out HashSet<InternalEntry>? set))
            set.Remove(entry);
    }

    private void ForgetDependent(InternalEntry dependent)
    {
        index.Remove(dependent);
        foreach (RuntimeForeignKey foreignKey in dependent.EntityType.ForeignKeys)
            Unlink(dependent, foreignKey);
        if (!waitingOn.Remove(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on))
            return;
        foreach ((RuntimeForeignKey foreignKey, InternalEntry principal) in on)
        {
            List<(InternalEntry Dependent, RuntimeForeignKey Key)> waiting = waitingFor[principal];
            waiting.Remove((dependent, foreignKey));
            if (waiting.Count == 0)
                waitingFor.Remove(principal);
        }
    }

    private void Wait(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        AddWaiting(dependent, foreignKey, principal);
        undo?.Add(() => DropWaiting(dependent, foreignKey, principal));
    }

    private void RemoveWaiting(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        DropWaiting(dependent, foreignKey, principal);
        undo?.Add(() => AddWaiting(dependent, foreignKey, principal));
    }

    private void DropWaiting(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        if (
            !waitingOn.TryGetValue(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on)
            || !on.Remove((foreignKey, principal))
        )
            return;
        if (on.Count == 0)
            waitingOn.Remove(dependent);
        List<(InternalEntry Dependent, RuntimeForeignKey Key)> waiting = waitingFor[principal];
        waiting.Remove((dependent, foreignKey));
        if (waiting.Count == 0)
            waitingFor.Remove(principal);
    }

    private void AddWaiting(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        if (!waitingFor.TryGetValue(principal, out List<(InternalEntry Dependent, RuntimeForeignKey Key)>? waiting))
        {
            waiting = [];
            waitingFor.Add(principal, waiting);
        }
        waiting.Add((dependent, foreignKey));
        if (!waitingOn.TryGetValue(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on))
        {
            on = [];
            waitingOn.Add(dependent, on);
        }
        on.Add((foreignKey, principal));
    }

    private void CopyKey(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        EntityTracker tracker = manager.TrackerOf(dependent.EntityType);
        CompositeKey key = KeyOf(principal);
        for (int i = 0; i < key.Count; i++)
        {
            int property = foreignKey.Properties[i].Index;
            ScalarValue old = tracker.Get(dependent, property);
            if (old != key[i])
            {
                tracker.Set(dependent, property, key[i]);
                undo?.Add(() => tracker.Set(dependent, property, old));
            }
        }
        SetFiled(dependent, foreignKey, key, principal);
    }

    // Files the dependent under the value its foreign key holds, linked to the principal when that is Added and has the
    // value as its key; a null value only takes it out.
    private void SetFiled(InternalEntry dependent, RuntimeForeignKey foreignKey, CompositeKey? value, InternalEntry? principal)
    {
        if (undo is not null)
        {
            CompositeKey? filed = index.Filed(dependent, foreignKey);
            InternalEntry? linked = principalOf.GetValueOrDefault((dependent, foreignKey));
            undo.Add(() =>
            {
                index.Set(foreignKey, dependent, filed);
                Unlink(dependent, foreignKey);
                if (linked is not null)
                    Link(dependent, foreignKey, linked);
            });
        }
        index.Set(foreignKey, dependent, value);
        Unlink(dependent, foreignKey);
        if (value is { } held && principal is { State: EntityState.Added } && KeyOf(principal) == held)
            Link(dependent, foreignKey, principal);
    }

    private void Link(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        principalOf.Add((dependent, foreignKey), principal);
        if (!dependentsOf.TryGetValue(principal, out HashSet<(InternalEntry Dependent, RuntimeForeignKey Key)>? linked))
        {
            linked = [];
            dependentsOf.Add(principal, linked);
        }
        linked.Add((dependent, foreignKey));
    }

    private void Unlink(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        if (!principalOf.Remove((dependent, foreignKey), out InternalEntry? principal))
            return;
        HashSet<(InternalEntry Dependent, RuntimeForeignKey Key)> linked = dependentsOf[principal];
        linked.Remove((dependent, foreignKey));
        if (linked.Count == 0)
            dependentsOf.Remove(principal);
    }

    private void ConnectDependents(InternalEntry principal)
    {
        IReadOnlyList<RuntimeForeignKey> referencing = principal.EntityType.ReferencingForeignKeys;
        if (referencing.Count == 0)
            return;
        CompositeKey key = KeyOf(principal);
        foreach (RuntimeForeignKey foreignKey in referencing)
        {
            foreach (InternalEntry dependent in index.Dependents(foreignKey, key))
            {
                // A deleted dependent does not come back, nor does one severed from this principal, and one whose navigation
                // names another entity keeps it: the navigation wins.
                if (dependent.State == EntityState.Deleted || manager.Deletes.IsSevered(dependent, foreignKey))
                    continue;
                if (
                    foreignKey.DependentToPrincipal?.Accessor.Get(dependent.Entity) is { } named
                    && !ReferenceEquals(named, principal.Entity)
                )
                {
                    continue;
                }
                if (principalOf.TryGetValue((dependent, foreignKey), out InternalEntry? linked))
                {
                    if (linked != principal)
                        continue;
                }
                else if (principal.State == EntityState.Added)
                {
                    Link(dependent, foreignKey, principal);
                    undo?.Add(() => Unlink(dependent, foreignKey));
                }
                Connect(dependent, foreignKey, principal);
                if (JoinsOf(dependent.EntityType).Length > 0)
                    ConnectJoinRow(dependent);
            }
        }
    }

    private void Connect(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        if (foreignKey.DependentToPrincipal is { } toPrincipal)
            SetReference(toPrincipal.Accessor, dependent.Entity, principal.Entity);
        if (foreignKey.PrincipalToDependent is not { } toDependent)
            return;
        if (toDependent.Accessor is CollectionAccessor collection)
            AddMember(collection, principal.Entity, dependent.Entity);
        else
            SetReference(toDependent.Accessor, principal.Entity, dependent.Entity);
    }

    // Each navigation change the fixer makes is recorded in the entity's navigation snapshot too, so change detection does
    // not see it as the application's; an undo takes both back.
    private void SetReference(NavigationAccessor accessor, object entity, object? target)
    {
        object? old = accessor.Get(entity);
        if (ReferenceEquals(old, target))
        {
            // A one-to-one principal's old value is what still names the dependent it displaces.
            if (applied is not null && !NamesDependent(entity, accessor))
                Note(entity, accessor, null);
            return;
        }
        accessor.Set(entity, target);
        (NavigationSnapshot? snapshot, int slot) = SnapshotOf(entity, accessor);
        object? recorded = snapshot?.SetReference(slot, target);
        undo?.Add(() =>
        {
            accessor.Set(entity, old);
            snapshot?.SetReference(slot, recorded);
        });
    }

    private bool NamesDependent(object entity, NavigationAccessor accessor) =>
        manager.Find(entity) is { } entry
        && entry.EntityType.Navigations.FirstOrDefault(n => n.Accessor == accessor) is { ForeignKey: { } key } navigation
        && key.DependentToPrincipal != navigation;

    private void AddMember(CollectionAccessor collection, object entity, object member)
    {
        if (!collection.Add(entity, member))
        {
            Note(entity, collection, member);
            return;
        }
        (NavigationSnapshot? snapshot, int slot) = SnapshotOf(entity, collection);
        bool noted = snapshot?.Add(slot, member) ?? false;
        undo?.Add(() =>
        {
            collection.Remove(entity, member);
            if (noted)
                snapshot!.Remove(slot, member);
        });
    }

    private void RemoveMember(CollectionAccessor collection, object entity, object member)
    {
        if (!collection.Remove(entity, member))
        {
            Note(entity, collection, member);
            return;
        }
        (NavigationSnapshot? snapshot, int slot) = SnapshotOf(entity, collection);
        bool noted = snapshot?.Remove(slot, member) ?? false;
        undo?.Add(() =>
        {
            collection.Add(entity, member);
            if (noted)
                snapshot!.Add(slot, member);
        });
    }

    private (NavigationSnapshot? Snapshot, int Slot) SnapshotOf(object entity, NavigationAccessor accessor) =>
        manager.Find(entity) is { Navigations: { } snapshot } entry
            ? (snapshot, NavigationSnapshot.SlotOf(entry.EntityType, accessor.Name))
            : (null, -1);

    // A join row whose two ends are tracked puts each end in the other's skip collection (spec §3.3, R14).
    private void ConnectJoinRow(InternalEntry row)
    {
        foreach (RuntimeSkipNavigation skip in JoinsOf(row.EntityType))
        {
            if (
                PrincipalByValue(row, skip.ForeignKey, ForeignKeyOf(row, skip.ForeignKey)) is { } from
                && PrincipalByValue(row, skip.InverseForeignKey, ForeignKeyOf(row, skip.InverseForeignKey)) is { } to
            )
            {
                AddMember(skip.Accessor, from.Entity, to.Entity);
            }
        }
    }

    // The skip navigations that cross a join type, read from the principals of its foreign keys.
    private RuntimeSkipNavigation[] JoinsOf(RuntimeEntityType type)
    {
        if (joins.TryGetValue(type, out RuntimeSkipNavigation[]? skips))
            return skips;
        List<RuntimeSkipNavigation> found = [];
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
        {
            foreach (RuntimeSkipNavigation skip in foreignKey.Principal.SkipNavigations)
            {
                if (skip.JoinType == type && skip.ForeignKey == foreignKey)
                    found.Add(skip);
            }
        }
        skips = [.. found];
        joins.Add(type, skips);
        return skips;
    }

    private CompositeKey? ForeignKeyOf(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        EntityTracker tracker = manager.TrackerOf(dependent.EntityType);
        var values = new ScalarValue[foreignKey.Properties.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = tracker.Get(dependent, foreignKey.Properties[i].Index);
            if (values[i].IsNull)
                return null;
        }
        return new CompositeKey(values);
    }

    private static bool HoldsDependents(RuntimeEntityType type)
    {
        foreach (RuntimeForeignKey foreignKey in type.ReferencingForeignKeys)
        {
            if (foreignKey.PrincipalToDependent is not null)
                return true;
        }
        return false;
    }
}
