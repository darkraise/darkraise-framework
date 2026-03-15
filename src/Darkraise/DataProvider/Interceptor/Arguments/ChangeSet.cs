namespace Darkraise.DataProvider.Interceptor.Arguments;

/// <summary>
/// Contains all entity and property changes in a transaction.
/// </summary>
public class ChangeSet(
    IReadOnlyCollection<EntityGroupEntry> addingEntryGroups,
    IReadOnlyCollection<EntityGroupEntry> updatingEntryGroups,
    IReadOnlyCollection<EntityGroupEntry> deletingEntryGroups,
    IReadOnlyCollection<PropertyEntityGroupEntry> propertyEntryGroups
)
{
    public IReadOnlyCollection<EntityGroupEntry> AddingEntryGroups { get; } = addingEntryGroups;

    public IReadOnlyCollection<EntityGroupEntry> UpdatingEntryGroups { get; } = updatingEntryGroups;

    public IReadOnlyCollection<EntityGroupEntry> DeletingEntryGroups { get; } = deletingEntryGroups;

    public IReadOnlyCollection<PropertyEntityGroupEntry> PropertyEntryGroups { get; } = propertyEntryGroups;
}
