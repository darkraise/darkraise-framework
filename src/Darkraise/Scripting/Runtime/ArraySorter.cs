namespace Darkraise.Scripting.Runtime;

/// <summary>
/// The sort of <c>Array.prototype.sort</c> and <c>toSorted</c>: stable, <c>undefined</c> last. Up to 63 elements it
/// asks the comparison the same questions in the same order as V8's TimSort does, so a function that is no real
/// comparison, such as <c>(a, b) => a &gt; b</c>, leaves a short list as Chrome does.
/// </summary>
internal sealed class ArraySorter(Realm realm, JsFunction? compare)
{
    private const int MinMerge = 64;

    // An item, twice for the list's growth and once more for the merges.
    private const int ItemBytes = 3 * (Heap.ValueBytes + 8);

    // The text is what the default comparison compares, made once per value.
    private readonly record struct Item(JsValue Value, string? Text);

    private readonly List<Item> _items = [];
    private int _undefined;

    public void Add(JsValue value)
    {
        if (value.IsUndefined)
        {
            _undefined++;
            return;
        }
        Heap.Allocate(ItemBytes);
        string? text = null;
        if (compare is null)
        {
            text = Operations.ToString(realm, value);
            if (!value.IsString)
                Heap.Allocate(Heap.StringBytes(text.Length));
        }
        _items.Add(new Item(value, text));
    }

    public IEnumerable<JsValue> Sorted()
    {
        Item[] items = [.. _items];
        Sort(items);
        foreach (Item item in items)
            yield return item.Value;
        for (int i = 0; i < _undefined; i++)
            yield return JsValue.Undefined;
    }

    private void Sort(Item[] items)
    {
        if (items.Length < 2)
            return;
        int minRun = MinRunLength(items.Length);
        var runs = new List<int> { 0 };
        for (int low = 0; low < items.Length; )
        {
            int sorted = FindRun(items, low);
            int end = Math.Max(sorted, Math.Min(low + minRun, items.Length));
            InsertSorted(items, low, sorted, end);
            low = end;
            runs.Add(end);
        }
        Item[] source = items;
        Item[] target = runs.Count > 2 ? new Item[items.Length] : [];
        while (runs.Count > 2)
        {
            var merged = new List<int> { 0 };
            for (int i = 0; i + 1 < runs.Count; i += 2)
            {
                int middle = runs[i + 1];
                int end = i + 2 < runs.Count ? runs[i + 2] : middle;
                Merge(source, target, runs[i], middle, end);
                merged.Add(end);
            }
            (source, target, runs) = (target, source, merged);
        }
        if (!ReferenceEquals(source, items))
            source.CopyTo(items, 0);
    }

    private static int MinRunLength(int count)
    {
        int odd = 0;
        while (count >= MinMerge)
        {
            odd |= count & 1;
            count >>= 1;
        }
        return count + odd;
    }

    // The end of the ascending run from `low`; a strictly descending one is turned round.
    private int FindRun(Item[] items, int low)
    {
        int next = low + 1;
        if (next == items.Length)
            return next;
        bool descending = Compare(items[next], items[low]) < 0;
        for (next++; next < items.Length; next++)
        {
            if (Compare(items[next], items[next - 1]) < 0 != descending)
                break;
        }
        if (descending)
            Array.Reverse(items, low, next - low);
        return next;
    }

    // Inserts the items from `start` to `end` into the sorted ones from `low` to `start`.
    private void InsertSorted(Item[] items, int low, int start, int end)
    {
        for (; start < end; start++)
        {
            Item pivot = items[start];
            int left = low;
            int right = start;
            while (left < right)
            {
                int middle = left + ((right - left) >> 1);
                if (Compare(pivot, items[middle]) < 0)
                    right = middle;
                else
                    left = middle + 1;
            }
            Array.Copy(items, left, items, left + 1, start - left);
            items[left] = pivot;
        }
    }

    private void Merge(Item[] source, Item[] target, int low, int middle, int end)
    {
        int left = low;
        int right = middle;
        for (int i = low; i < end; i++)
        {
            bool takeRight = left == middle || (right < end && Compare(source[right], source[left]) < 0);
            target[i] = takeRight ? source[right++] : source[left++];
        }
    }

    private double Compare(in Item a, in Item b)
    {
        Heap.Step();
        if (compare is null)
        {
            Heap.StepText(Math.Min(a.Text!.Length, b.Text!.Length));
            return string.CompareOrdinal(a.Text, b.Text);
        }
        JsValue result = compare.Call(JsValue.Undefined, [a.Value, b.Value]);
        double order = result.Tag == JsTag.Number ? result.Number : Operations.ToNumber(realm, result);
        return double.IsNaN(order) ? 0 : order;
    }
}
