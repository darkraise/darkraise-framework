using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>Per foreign key, the tracked dependents filed under the value their foreign-key properties hold.</summary>
[Experimental("DRDATA001")]
internal sealed class RelationshipIndex
{
    private readonly Dictionary<RuntimeForeignKey, Dictionary<CompositeKey, List<InternalEntry>>> dependents = [];
    private readonly Dictionary<InternalEntry, Dictionary<RuntimeForeignKey, CompositeKey>> filed = [];

    /// <summary>Files <paramref name="dependent"/> under <paramref name="value"/>, or only removes it when that is null.</summary>
    public void Set(RuntimeForeignKey foreignKey, InternalEntry dependent, CompositeKey? value)
    {
        Remove(foreignKey, dependent);
        if (value is not { } key)
            return;
        if (!dependents.TryGetValue(foreignKey, out Dictionary<CompositeKey, List<InternalEntry>>? byValue))
        {
            byValue = [];
            dependents.Add(foreignKey, byValue);
        }
        if (!byValue.TryGetValue(key, out List<InternalEntry>? list))
        {
            list = [];
            byValue.Add(key, list);
        }
        list.Add(dependent);
        if (!filed.TryGetValue(dependent, out Dictionary<RuntimeForeignKey, CompositeKey>? keys))
        {
            keys = [];
            filed.Add(dependent, keys);
        }
        keys[foreignKey] = key;
    }

    /// <summary>The value <paramref name="dependent"/> is filed under for <paramref name="foreignKey"/>; null when it is not filed.</summary>
    public CompositeKey? Filed(InternalEntry dependent, RuntimeForeignKey foreignKey) =>
        filed.TryGetValue(dependent, out Dictionary<RuntimeForeignKey, CompositeKey>? keys)
        && keys.TryGetValue(foreignKey, out CompositeKey key)
            ? key
            : null;

    /// <summary>The tracked dependents whose foreign key holds <paramref name="value"/>, as a copy.</summary>
    public InternalEntry[] Dependents(RuntimeForeignKey foreignKey, in CompositeKey value) =>
        dependents.TryGetValue(foreignKey, out Dictionary<CompositeKey, List<InternalEntry>>? byValue)
        && byValue.TryGetValue(value, out List<InternalEntry>? list)
            ? [.. list]
            : [];

    /// <summary>Removes <paramref name="dependent"/> from every foreign key it is filed under.</summary>
    public void Remove(InternalEntry dependent)
    {
        if (!filed.Remove(dependent, out Dictionary<RuntimeForeignKey, CompositeKey>? keys))
            return;
        foreach ((RuntimeForeignKey foreignKey, CompositeKey key) in keys)
            Unfile(foreignKey, dependent, key);
    }

    private void Remove(RuntimeForeignKey foreignKey, InternalEntry dependent)
    {
        if (
            filed.TryGetValue(dependent, out Dictionary<RuntimeForeignKey, CompositeKey>? keys)
            && keys.Remove(foreignKey, out CompositeKey key)
        )
            Unfile(foreignKey, dependent, key);
    }

    private void Unfile(RuntimeForeignKey foreignKey, InternalEntry dependent, in CompositeKey key)
    {
        Dictionary<CompositeKey, List<InternalEntry>> byValue = dependents[foreignKey];
        List<InternalEntry> list = byValue[key];
        list.Remove(dependent);
        if (list.Count == 0)
            byValue.Remove(key);
    }
}
