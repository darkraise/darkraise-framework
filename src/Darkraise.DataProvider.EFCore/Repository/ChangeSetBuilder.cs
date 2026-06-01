using System.Reflection;
using Darkraise.DataProvider.Interceptor.Arguments;
using Darkraise.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Darkraise.DataProvider.EFCore.Repository;

/// <summary>
/// Builds a ChangeSet from entity tracking information.
/// </summary>
public class ChangeSetBuilder
{
    private class PropertyTrack
    {
        public object Entity = null!;
        public PropertyInfo Property = null!;
        public object? OldValue;
        public object? NewValue;
    }

    private readonly HashSet<object> _allAddingEntities;
    private readonly HashSet<object> _addingEntries = [];
    private readonly HashSet<object> _updatingEntries = [];
    private readonly HashSet<object> _deletingEntries = [];
    private readonly List<PropertyTrack> _propertyEntries = [];
    private ChangeSet? _cache;
    private bool _processing;

    public ChangeSetBuilder()
    {
        _allAddingEntities = [];
    }

    private ChangeSetBuilder(HashSet<object> allAddingEntities)
    {
        _allAddingEntities = allAddingEntities;
    }

    public ChangeSetBuilder NewScope()
    {
        return new ChangeSetBuilder(_allAddingEntities);
    }

    public bool HasChange =>
        _addingEntries.Count > 0 || _updatingEntries.Count > 0 || _deletingEntries.Count > 0 || _propertyEntries.Count > 0;

    public void Push(EntityEntry entry)
    {
        if (_processing)
            return;
        _processing = true;
        try
        {
            PushCore(entry);
        }
        finally
        {
            _processing = false;
        }
    }

    void PushCore(EntityEntry entry)
    {
        _cache = null;
        List<PropertyEntry>? propertyChanges = null;

        if (entry.State == EntityState.Added)
        {
            _addingEntries.Add(entry.Entity);
            _allAddingEntities.Add(entry.Entity);
        }
        else if (
            entry.State == EntityState.Modified
            && !_allAddingEntities.Contains(entry.Entity)
            && (
                propertyChanges = entry
                    .Properties.Where(x =>
                        x.IsModified && x.Metadata.PropertyInfo != null && !object.Equals(x.CurrentValue, x.OriginalValue)
                    )
                    .ToList()
            ).Count > 0
        )
        {
            _updatingEntries.Add(entry.Entity);
            _propertyEntries.AddRange(
                propertyChanges.Select(e => new PropertyTrack
                {
                    Entity = entry.Entity,
                    Property = e.Metadata.PropertyInfo!,
                    OldValue = e.OriginalValue,
                    NewValue = e.CurrentValue,
                })
            );
        }
        else if (entry.State == EntityState.Deleted)
        {
            _deletingEntries.Add(entry.Entity);

            if (entry.Entity is ISoftDelete softDelete)
            {
                softDelete.DeletedOn = DateTime.UtcNow;
                entry.State = EntityState.Modified;
            }
        }
    }

    public ChangeSet Build()
    {
        return _cache ??= new ChangeSet(
            ToEntityGroups(_addingEntries),
            ToEntityGroups(_updatingEntries),
            ToEntityGroups(_deletingEntries),
            ToPropertyGroups(_propertyEntries)
        );
    }

    public void Merge(ChangeSetBuilder changeSet)
    {
        if (changeSet.HasChange)
        {
            _cache = null;

            _addingEntries.UnionWith(changeSet._addingEntries);
            _updatingEntries.UnionWith(changeSet._updatingEntries);
            _deletingEntries.UnionWith(changeSet._deletingEntries);
            _propertyEntries.AddRange(changeSet._propertyEntries);
        }
    }

    private static List<EntityGroupEntry> ToEntityGroups(HashSet<object> entities)
    {
        return entities
            .GroupBy(e => e.GetType())
            .Select(e => new EntityGroupEntry(entityType: e.Key, entities: e.ToList()))
            .ToList();
    }

    private static List<PropertyEntityGroupEntry> ToPropertyGroups(List<PropertyTrack> propertyEntries)
    {
        return propertyEntries
            .GroupBy(e => e.Entity.GetType())
            .Select(e => new PropertyEntityGroupEntry(
                entityType: e.Key,
                properties: e.GroupBy(x => x.Property)
                    .Select(x => new PropertyGroupEntry(
                        property: x.Key,
                        entries: x.Select(p => new PropertyValueEntry<object, object>(
                                entity: p.Entity,
                                oldValue: p.OldValue!,
                                newValue: p.NewValue!
                            ))
                            .ToList()
                    ))
                    .ToList()
            ))
            .ToList();
    }
}
