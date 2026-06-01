namespace Darkraise.Win32UI.Controls.Tabs;

using System.Collections;
using System.Collections.Generic;

internal sealed class TabCollection : IReadOnlyList<TabItem>
{
    private readonly List<TabItem> _items = [];

    public int Count => _items.Count;
    public TabItem this[int index] => _items[index];

    public event Action<TabItem>? ItemAdded;
    public event Action<TabItem, int>? ItemRemoved;
    public event Action<TabItem, int, int>? ItemMoved;

    public void Add(TabItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
        ItemAdded?.Invoke(item);
    }

    public void Insert(int index, TabItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Insert(index, item);
        ItemAdded?.Invoke(item);
    }

    public bool Remove(TabItem item)
    {
        var index = _items.IndexOf(item);
        if (index < 0)
            return false;
        RemoveAt(index);
        return true;
    }

    public void RemoveAt(int index)
    {
        var item = _items[index];
        _items.RemoveAt(index);
        ItemRemoved?.Invoke(item, index);
    }

    public void Move(int fromIndex, int toIndex)
    {
        if (fromIndex == toIndex)
            return;
        if (fromIndex < 0 || fromIndex >= _items.Count)
            throw new ArgumentOutOfRangeException(nameof(fromIndex));
        if (toIndex < 0 || toIndex >= _items.Count)
            throw new ArgumentOutOfRangeException(nameof(toIndex));

        var item = _items[fromIndex];
        _items.RemoveAt(fromIndex);
        _items.Insert(toIndex, item);
        ItemMoved?.Invoke(item, fromIndex, toIndex);
    }

    public IEnumerator<TabItem> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
}
