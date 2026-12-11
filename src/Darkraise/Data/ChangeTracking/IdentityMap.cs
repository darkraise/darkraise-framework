using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>The tracked entries of one entity type by key: one instance per key.</summary>
[Experimental("DRDATA001")]
internal sealed class IdentityMap
{
    private readonly Dictionary<ScalarValue, InternalEntry> single = [];
    private readonly Dictionary<CompositeKey, InternalEntry> composite = [];

    public bool TryGet(in ScalarValue key, [NotNullWhen(true)] out InternalEntry? entry) => single.TryGetValue(key, out entry);

    public bool TryGet(in CompositeKey key, [NotNullWhen(true)] out InternalEntry? entry) =>
        composite.TryGetValue(key, out entry);

    public void Add(InternalEntry entry, in ScalarValue key)
    {
        single.Add(key, entry);
        entry.IndexedKey = key;
        entry.InKeyIndex = true;
    }

    public void Add(InternalEntry entry, in CompositeKey key)
    {
        composite.Add(key, entry);
        entry.IndexedCompositeKey = key;
        entry.InKeyIndex = true;
    }

    public void Remove(InternalEntry entry)
    {
        if (!entry.InKeyIndex)
            return;
        if (entry.EntityType.RequiredKey.Properties.Count > 1)
            composite.Remove(entry.IndexedCompositeKey);
        else
            single.Remove(entry.IndexedKey);
        entry.InKeyIndex = false;
    }
}
