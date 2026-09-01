namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;

/// <summary>
/// The annotations owned by a <see cref="NodeGraph"/>. Ids are unique. Unlike
/// <see cref="GraphNodeCollection"/> there is no cascade to run on removal: nothing references an
/// annotation.
/// </summary>
public sealed class GraphAnnotationCollection(NodeGraph owner) : Collection<GraphAnnotation>
{
    private readonly Dictionary<string, GraphAnnotation> _byId = [];

    public GraphAnnotation? this[string id] => _byId.GetValueOrDefault(id);

    public bool TryGet(string id, out GraphAnnotation annotation) => _byId.TryGetValue(id, out annotation!);

    protected override void InsertItem(int index, GraphAnnotation item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Owner is not null)
            throw new ArgumentException(
                $"Annotation '{item.Id}' already belongs to a graph; remove it there first.",
                nameof(item)
            );
        if (!_byId.TryAdd(item.Id, item))
            throw new ArgumentException($"An annotation with id '{item.Id}' is already in the graph.", nameof(item));

        base.InsertItem(index, item);
        item.Owner = owner;
        owner.OnAnnotationAdded(item);
    }

    protected override void RemoveItem(int index)
    {
        var item = this[index];
        _byId.Remove(item.Id);
        base.RemoveItem(index);
        item.Owner = null;
        owner.OnAnnotationRemoved(item);
    }

    protected override void SetItem(int index, GraphAnnotation item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var existing = this[index];
        if (ReferenceEquals(existing, item))
            return;
        if (item.Owner is not null)
            throw new ArgumentException(
                $"Annotation '{item.Id}' already belongs to a graph; remove it there first.",
                nameof(item)
            );

        if (!string.Equals(existing.Id, item.Id, StringComparison.Ordinal) && _byId.ContainsKey(item.Id))
            throw new ArgumentException($"An annotation with id '{item.Id}' is already in the graph.", nameof(item));

        _byId.Remove(existing.Id);
        base.SetItem(index, item);
        existing.Owner = null;
        _byId[item.Id] = item;
        item.Owner = owner;

        // Reported as a removal and an addition rather than as a replacement: nothing references an
        // annotation by id, so there is no relationship for a same-id swap to preserve, and the
        // distinction GraphNodeReplacedEventArgs exists to draw does not arise here.
        owner.OnAnnotationRemoved(existing);
        owner.OnAnnotationAdded(item);
    }

    protected override void ClearItems()
    {
        var removed = this.ToArray();
        _byId.Clear();
        base.ClearItems();
        foreach (var annotation in removed)
        {
            annotation.Owner = null;
            owner.OnAnnotationRemoved(annotation);
        }
    }
}
