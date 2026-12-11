using System.Collections.ObjectModel;

namespace Darkraise.Imaging.Metadata;

// The model's collections are shared between immutable instances (XmpPacket.Empty among them), so a caller must not be
// able to cast one back to a List or Dictionary and change it.
internal static class ReadOnlyViews
{
    public static IReadOnlyList<T> Of<T>(IReadOnlyList<T> items) =>
        items as ReadOnlyCollection<T> ?? new ReadOnlyCollection<T>([.. items]);

    public static IReadOnlyDictionary<TKey, TValue> Of<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> items)
        where TKey : notnull =>
        items as ReadOnlyDictionary<TKey, TValue> ?? new ReadOnlyDictionary<TKey, TValue>(items.ToDictionary());
}
